using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WipeTally;

/// <summary>
/// The last step: how much each fact about a person counts, learned from wipes with a known answer (tools/ranking).
/// Gives every person a chance; all of them add up to 1.
/// </summary>
public sealed class Ranking
{
    /// <summary>By the names in <see cref="FaultFinder.FactNames"/>.</summary>
    [JsonPropertyName("weights")] public Dictionary<string, double> Weights { get; set; } = new();

    /// <summary>The first pick is only called certain from this chance on (see FaultFinder.IsCertain for the rest).</summary>
    [JsonPropertyName("sure")] public double Sure { get; set; } = 0.55;

    public static Ranking Load(Stream json) => JsonSerializer.Deserialize<Ranking>(json) ?? new();

    public Dictionary<string, double> Chances(Dictionary<string, double[]> facts)
    {
        var weights = FaultFinder.FactNames.Select(n => Weights.GetValueOrDefault(n)).ToArray();
        var score = facts.ToDictionary(f => f.Key, f => f.Value.Zip(weights, (x, w) => x * w).Sum());
        var top = score.Values.Max();
        var sum = score.Values.Sum(s => Math.Exp(s - top));
        return score.ToDictionary(s => s.Key, s => Math.Exp(s.Value - top) / sum);
    }
}
