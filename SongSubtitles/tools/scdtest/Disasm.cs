using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using Iced.Intel;

/// <summary>
/// "disasm" mode: reads code from the game's program file, to check a signature still matches after a patch and to
/// read what a function does.
///   disasm exe "40 57 48 83 EC ?? ..." [bytes]   find a byte signature and print the code there
///   disasm exe @85B300 [bytes]                    print the code at an address (hex, relative to the image base)
///   disasm exe refs 85B300                        list the calls and jumps that go to an address
///   disasm exe uses 38 85A000 860000 [base reg]   list instructions in a range that touch [reg+38h]
/// </summary>
public static class Disasm
{
    public static void Run(string[] args)
    {
        var data = File.ReadAllBytes(args[0]);
        using var pe = new PEReader(new MemoryStream(data));
        var imageBase = pe.PEHeaders.PEHeader!.ImageBase;
        var sections = pe.PEHeaders.SectionHeaders;

        int FileOffset(ulong rva)
        {
            var s = sections.First(x => rva >= (ulong)x.VirtualAddress && rva < (ulong)(x.VirtualAddress + x.VirtualSize));
            return (int)(rva - (ulong)s.VirtualAddress) + s.PointerToRawData;
        }

        ulong Rva(int offset)
        {
            var s = sections.First(x => offset >= x.PointerToRawData && offset < x.PointerToRawData + x.SizeOfRawData);
            return (ulong)(offset - s.PointerToRawData + s.VirtualAddress);
        }

        if (args[1] == "refs")
        {
            var target = Convert.ToUInt64(args[2], 16);
            var text = sections.First(x => x.Name == ".text");
            for (var i = text.PointerToRawData; i < text.PointerToRawData + text.SizeOfRawData - 5; i++)
            {
                if (data[i] != 0xE8 && data[i] != 0xE9)
                    continue;
                var from = Rva(i);
                var to = from + 5 + (ulong)(long)BitConverter.ToInt32(data, i + 1);
                if (to == target)
                    Console.WriteLine($"{from:X8}  {(data[i] == 0xE8 ? "call" : "jmp")}");
            }

            return;
        }

        if (args[1] == "uses")
        {
            var displacement = Convert.ToUInt64(args[2], 16);
            var from = Convert.ToUInt64(args[3], 16);
            var to = Convert.ToUInt64(args[4], 16);
            var d = Decoder.Create(64, new ByteArrayCodeReader(data, FileOffset(from), (int)(to - from)), imageBase + from);
            var f = new NasmFormatter();
            var o = new StringOutput();
            while (d.IP < imageBase + to)
            {
                var ins = d.Decode();
                if (ins.IsInvalid || ins.MemoryBase == Register.None || ins.MemoryBase == Register.RSP || ins.MemoryBase == Register.RBP ||
                    ins.MemoryBase == Register.RIP || ins.MemoryDisplacement64 != displacement || ins.MemoryIndex != Register.None)
                    continue;
                f.Format(ins, o);
                Console.WriteLine($"{ins.IP - imageBase:X8}  {o.ToStringAndReset()}");
            }

            return;
        }

        int offset;
        if (args[1].StartsWith('@'))
        {
            offset = FileOffset(Convert.ToUInt64(args[1][1..], 16));
        }
        else
        {
            var pattern = string.Concat(args[1].Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p == "??" ? "." : Regex.Escape(((char)Convert.ToByte(p, 16)).ToString())));
            var matches = Regex.Matches(System.Text.Encoding.Latin1.GetString(data), pattern, RegexOptions.Singleline);
            Console.WriteLine($"{matches.Count} match(es)");
            if (matches.Count == 0)
                return;
            offset = matches[0].Index;
        }

        var length = args.Length > 2 ? int.Parse(args[2]) : 256;
        var rip = imageBase + Rva(offset);
        var decoder = Decoder.Create(64, new ByteArrayCodeReader(data, offset, length), rip);
        var formatter = new NasmFormatter();
        var output = new StringOutput();
        while (decoder.IP < rip + (ulong)length)
        {
            var instruction = decoder.Decode();
            formatter.Format(instruction, output);
            Console.WriteLine($"{instruction.IP - imageBase:X8}  {output.ToStringAndReset()}");
        }
    }
}
