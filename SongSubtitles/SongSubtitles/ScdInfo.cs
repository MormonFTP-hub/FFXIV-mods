using System;
using System.Buffers.Binary;

namespace SongSubtitles;

/// <summary>
/// Length and loop points of a game music file (.scd). The game does not tell plugins how far into a song it is, so
/// the plugin times the song itself and needs to know where the song jumps back to when it loops.
/// No Dalamud types here, so the tools project can test it against the game files.
/// </summary>
public sealed class ScdInfo
{
    public int Codec { get; private init; }
    public int SampleRate { get; private init; }
    public int Channels { get; private init; }
    public int OggVersion { get; private init; }

    // Where the Ogg stream sits in the file (its header pages, then the audio), for tools that decode the audio.
    internal int OggStart { get; private init; }
    internal int OggHeaderSize { get; private init; }
    internal int OggAudioSize { get; private init; }
    internal byte OggHeaderXor { get; private init; }
    internal int OggKeySize { get; private init; }

    /// <summary>Length of the audio in seconds, or 0 when it could not be read.</summary>
    public double Duration { get; private init; }

    /// <summary>True when the file loops; <see cref="LoopStart"/> and <see cref="LoopEnd"/> are in seconds.</summary>
    public bool Loops { get; private init; }
    public double LoopStart { get; private init; }
    public double LoopEnd { get; private init; }

    /// <summary>Raw loop points as the file stores them (bytes into the audio for Ogg).</summary>
    public int RawLoopStart { get; private init; }
    public int RawLoopEnd { get; private init; }

    /// <summary>True when the loop points landed exactly on an Ogg page (a check that they were read the right way).</summary>
    public bool LoopOnPage { get; private init; }

    private const int CodecOgg = 0x06;

    // Music from Heavensward on ("version 3") is scrambled with this table, which sits in the game's own program.
    // Table and method as documented by the vgmstream project (sqex_scd.c, original finding by Ioncannon).
    private static ReadOnlySpan<byte> V3Key =>
    [
        0x3A, 0x32, 0x32, 0x32, 0x03, 0x7E, 0x12, 0xF7, 0xB2, 0xE2, 0xA2, 0x67, 0x32, 0x32, 0x22, 0x32,
        0x32, 0x52, 0x16, 0x1B, 0x3C, 0xA1, 0x54, 0x7B, 0x1B, 0x97, 0xA6, 0x93, 0x1A, 0x4B, 0xAA, 0xA6,
        0x7A, 0x7B, 0x1B, 0x97, 0xA6, 0xF7, 0x02, 0xBB, 0xAA, 0xA6, 0xBB, 0xF7, 0x2A, 0x51, 0xBE, 0x03,
        0xF4, 0x2A, 0x51, 0xBE, 0x03, 0xF4, 0x2A, 0x51, 0xBE, 0x12, 0x06, 0x56, 0x27, 0x32, 0x32, 0x36,
        0x32, 0xB2, 0x1A, 0x3B, 0xBC, 0x91, 0xD4, 0x7B, 0x58, 0xFC, 0x0B, 0x55, 0x2A, 0x15, 0xBC, 0x40,
        0x92, 0x0B, 0x5B, 0x7C, 0x0A, 0x95, 0x12, 0x35, 0xB8, 0x63, 0xD2, 0x0B, 0x3B, 0xF0, 0xC7, 0x14,
        0x51, 0x5C, 0x94, 0x86, 0x94, 0x59, 0x5C, 0xFC, 0x1B, 0x17, 0x3A, 0x3F, 0x6B, 0x37, 0x32, 0x32,
        0x30, 0x32, 0x72, 0x7A, 0x13, 0xB7, 0x26, 0x60, 0x7A, 0x13, 0xB7, 0x26, 0x50, 0xBA, 0x13, 0xB4,
        0x2A, 0x50, 0xBA, 0x13, 0xB5, 0x2E, 0x40, 0xFA, 0x13, 0x95, 0xAE, 0x40, 0x38, 0x18, 0x9A, 0x92,
        0xB0, 0x38, 0x00, 0xFA, 0x12, 0xB1, 0x7E, 0x00, 0xDB, 0x96, 0xA1, 0x7C, 0x08, 0xDB, 0x9A, 0x91,
        0xBC, 0x08, 0xD8, 0x1A, 0x86, 0xE2, 0x70, 0x39, 0x1F, 0x86, 0xE0, 0x78, 0x7E, 0x03, 0xE7, 0x64,
        0x51, 0x9C, 0x8F, 0x34, 0x6F, 0x4E, 0x41, 0xFC, 0x0B, 0xD5, 0xAE, 0x41, 0xFC, 0x0B, 0xD5, 0xAE,
        0x41, 0xFC, 0x3B, 0x70, 0x71, 0x64, 0x33, 0x32, 0x12, 0x32, 0x32, 0x36, 0x70, 0x34, 0x2B, 0x56,
        0x22, 0x70, 0x3A, 0x13, 0xB7, 0x26, 0x60, 0xBA, 0x1B, 0x94, 0xAA, 0x40, 0x38, 0x00, 0xFA, 0xB2,
        0xE2, 0xA2, 0x67, 0x32, 0x32, 0x12, 0x32, 0xB2, 0x32, 0x32, 0x32, 0x32, 0x75, 0xA3, 0x26, 0x7B,
        0x83, 0x26, 0xF9, 0x83, 0x2E, 0xFF, 0xE3, 0x16, 0x7D, 0xC0, 0x1E, 0x63, 0x21, 0x07, 0xE3, 0x01,
    ];

    /// <summary>Reads bytes of the Ogg part of the file, unscrambling version 3 files on the way.</summary>
    private readonly ref struct OggBytes(ReadOnlySpan<byte> data, int oggStart, bool scrambled, int streamSize)
    {
        private readonly ReadOnlySpan<byte> data = data;
        private readonly int keyXor = streamSize & 0x7F;
        private readonly int keyStart = streamSize & 0x3F;

        public byte this[int at] => scrambled
            ? (byte)(data[at] ^ V3Key[(keyStart + at - oggStart) & 0xFF] ^ keyXor)
            : data[at];

        public bool IsPage(int at) => this[at] == 'O' && this[at + 1] == 'g' && this[at + 2] == 'g' && this[at + 3] == 'S';

        public long Granule(int at)
        {
            long v = 0;
            for (var i = 7; i >= 0; i--)
                v = (v << 8) | this[at + 6 + i];
            return v;
        }
    }

    /// <summary>Where in the song the game is after <paramref name="elapsed"/> seconds of playing from the start.</summary>
    public double PositionAt(double elapsed)
    {
        if (elapsed < 0)
            return 0;
        if (Loops && LoopEnd > LoopStart + 1 && elapsed >= LoopEnd)
            return LoopStart + ((elapsed - LoopStart) % (LoopEnd - LoopStart));
        return elapsed;
    }

    /// <summary>True when the song has played to its end and does not loop.</summary>
    public bool EndedAt(double elapsed) => !Loops && Duration > 0 && elapsed > Duration + 0.5;

    /// <summary>
    /// The song's audio as a plain Ogg Vorbis file (the game keeps it scrambled). Not used by the plugin itself;
    /// the tools decode it to compare versions of a song.
    /// </summary>
    internal byte[]? ExtractOgg(ReadOnlySpan<byte> d)
    {
        if (Codec != CodecOgg || OggStart <= 0 || OggStart + OggHeaderSize + OggAudioSize > d.Length)
            return null;
        var ogg = d.Slice(OggStart, OggHeaderSize + OggAudioSize).ToArray();
        if (OggVersion == 3)
        {
            int keyXor = OggKeySize & 0x7F, keyStart = OggKeySize & 0x3F;
            for (var i = 0; i < ogg.Length; i++)
                ogg[i] ^= (byte)(V3Key[(keyStart + i) & 0xFF] ^ keyXor);
        }
        else if (OggVersion == 2 && OggHeaderXor != 0)
        {
            for (var i = 0; i < OggHeaderSize; i++)
                ogg[i] ^= OggHeaderXor;
        }

        return ogg;
    }

    public static ScdInfo? Parse(ReadOnlySpan<byte> d)
    {
        try
        {
            return ParseCore(d);
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            return null;
        }
    }

    private static ScdInfo? ParseCore(ReadOnlySpan<byte> d)
    {
        if (d.Length < 0x40 || !d[..8].SequenceEqual("SEDBSSCF"u8))
            return null;

        int tables = U16(d, 0x0E);
        int entries = U16(d, tables + 0x04);
        int headers = I32(d, tables + 0x0C);
        if (entries <= 0 || headers <= 0)
            return null;

        // The first entry that holds audio. Music files with several entries (layers) are all the same length.
        for (var i = 0; i < entries; i++)
        {
            int meta = I32(d, headers + i * 4);
            if (meta <= 0 || meta + 0x20 > d.Length)
                continue;
            int streamSize = I32(d, meta + 0x00);
            int codec = I32(d, meta + 0x0C);
            if (streamSize <= 0 || codec < 0)
                continue;
            return ParseEntry(d, meta);
        }

        return null;
    }

    private static ScdInfo? ParseEntry(ReadOnlySpan<byte> d, int meta)
    {
        int streamSize = I32(d, meta + 0x00);
        int channels = I32(d, meta + 0x04);
        int rate = I32(d, meta + 0x08);
        int codec = I32(d, meta + 0x0C);
        int loopStart = I32(d, meta + 0x10);
        int loopEnd = I32(d, meta + 0x14);
        int extra = I32(d, meta + 0x18);
        int aux = I32(d, meta + 0x1C);
        if (rate <= 0 || channels <= 0)
            return null;

        int post = meta + 0x20;
        for (var a = 0; a < aux && a < 8; a++)
        {
            int size = I32(d, post + 0x04);
            if (size <= 0 || post + size > d.Length)
                break;
            post += size;
        }

        if (codec != CodecOgg)
        {
            // Not used by music as far as the game files show; report what is known.
            return new ScdInfo
            {
                Codec = codec, SampleRate = rate, Channels = channels, RawLoopStart = loopStart, RawLoopEnd = loopEnd,
            };
        }

        int oggVersion = d[post];
        int seekTable = I32(d, post + 0x10);
        int vorbisHeader = I32(d, post + 0x14);
        int oggStart = post + 0x20 + seekTable; // the Vorbis header pages, then the audio pages
        int dataStart = oggStart + vorbisHeader;
        int dataEnd = (int)Math.Min(d.Length, (long)dataStart + streamSize);
        if (seekTable < 0 || vorbisHeader < 0 || dataStart >= d.Length)
            return null;

        // Walk the audio pages. Each page says which sample it ends on, which turns a byte position into a time.
        var ogg = new OggBytes(d, oggStart, oggVersion == 3, streamSize);
        long samplesBefore = 0, lastSample = 0;
        long startSample = -1, endSample = -1;
        var exact = true;
        var pos = dataStart;
        while (pos + 27 <= dataEnd && ogg.IsPage(pos))
        {
            long granule = ogg.Granule(pos);
            int segments = ogg[pos + 26];
            if (pos + 27 + segments > dataEnd)
                break;
            var body = 0;
            for (var s = 0; s < segments; s++)
                body += ogg[pos + 27 + s];

            int rel = pos - dataStart; // loop points count bytes from the first audio page
            if (startSample < 0 && rel >= loopStart)
            {
                startSample = samplesBefore;
                exact &= rel == loopStart;
            }

            if (endSample < 0 && rel >= loopEnd)
            {
                endSample = samplesBefore;
                exact &= rel == loopEnd;
            }

            if (granule >= 0)
            {
                samplesBefore = granule;
                lastSample = granule;
            }

            pos += 27 + segments + body;
        }

        var onPage = startSample >= 0 && exact;
        if (endSample < 0)
            endSample = lastSample; // loop end at (or past) the end of the file
        var loops = loopEnd > 0 && lastSample > 0 && startSample >= 0 && endSample > startSample;

        return new ScdInfo
        {
            Codec = codec,
            SampleRate = rate,
            Channels = channels,
            OggVersion = oggVersion,
            Duration = lastSample / (double)rate,
            Loops = loops,
            LoopStart = loops ? startSample / (double)rate : 0,
            LoopEnd = loops ? endSample / (double)rate : 0,
            RawLoopStart = loopStart,
            RawLoopEnd = loopEnd,
            LoopOnPage = onPage,
            OggStart = oggStart,
            OggHeaderSize = vorbisHeader,
            OggAudioSize = dataEnd - dataStart,
            OggHeaderXor = d[post + 2],
            OggKeySize = streamSize,
        };
    }

    private static int U16(ReadOnlySpan<byte> d, int at) => BinaryPrimitives.ReadUInt16LittleEndian(d.Slice(at, 2));

    private static int I32(ReadOnlySpan<byte> d, int at) => BinaryPrimitives.ReadInt32LittleEndian(d.Slice(at, 4));
}
