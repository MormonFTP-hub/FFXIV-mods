using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using WipeTally;

/// <summary>
/// Reads public pulls through the official FFLogs API, one at a time, with the owner's own key. FFLogs' terms allow no lasting
/// copies: a pull is read, learned from and dropped. Nothing of it is written to disk, and names of players are never asked for.
/// </summary>
public sealed class FflogsApi(GameSheets sheets, string keyFile, string host, Action<string> say)
{
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(90) };
    private readonly FflogsJson reader = new(sheets);
    private DateTime tokenUntil;

    /// <summary>How much of the hourly allowance may be used before waiting for the next hour.</summary>
    private static readonly double Allowance = double.TryParse(Environment.GetEnvironmentVariable("WIPETALLY_ALLOWANCE"), System.Globalization.CultureInfo.InvariantCulture, out var a) ? a : 0.9;

    /// <summary>Everything but what players do to enemies, and what comes twice: that is most of a pull, and nobody's mistake.</summary>
    private const string Needed = "type in (\\\"heal\\\", \\\"cast\\\", \\\"applybuff\\\", \\\"removebuff\\\", \\\"applydebuff\\\", \\\"applydebuffstack\\\", \\\"refreshdebuff\\\", \\\"removedebuff\\\", \\\"tether\\\", \\\"headmarker\\\", \\\"death\\\", \\\"begincast\\\") or ((type = \\\"damage\\\" or type = \\\"calculateddamage\\\") and target.type = \\\"player\\\")";

    /// <summary>At the limit: wait for the next hour, or stop with an <see cref="OperationCanceledException"/>.</summary>
    public bool Waits { get; set; } = true;

    /// <summary>Points that went into looking for reports, and into reading pulls.</summary>
    public double Searching { get; private set; }
    public double Reading { get; private set; }

    /// <summary>Points of the hourly allowance used so far, and how many there are.</summary>
    public (double Spent, double Limit) Points { get; private set; }

    public sealed record Fight(string Code, long Id, long Start, long End, bool Kill, uint Territory, string Zone);

    private void SignIn()
    {
        if (DateTime.UtcNow < tokenUntil)
            return;
        if (!File.Exists(keyFile))
            throw new InvalidOperationException($"No key yet: run tools/fflogs/key.py first ({keyFile} is missing).");
        using var key = JsonDocument.Parse(File.ReadAllText(keyFile));
        var pair = $"{key.RootElement.GetProperty("id").GetString()}:{key.RootElement.GetProperty("secret").GetString()}";
        using var ask = new HttpRequestMessage(HttpMethod.Post, host + "/oauth/token") { Content = new FormUrlEncodedContent([new("grant_type", "client_credentials")]) };
        ask.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(pair)));
        using var answer = http.Send(ask);
        if (!answer.IsSuccessStatusCode)
            throw new InvalidOperationException($"FFLogs did not accept the key ({(int)answer.StatusCode}).");
        using var body = JsonDocument.Parse(answer.Content.ReadAsStream());
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.RootElement.GetProperty("access_token").GetString());
        tokenUntil = DateTime.UtcNow.AddSeconds(Math.Min(86400, body.RootElement.GetProperty("expires_in").GetDouble()) - 60);
    }

    private JsonDocument Ask(string query)
    {
        for (var attempt = 1; ; attempt++)
        {
            SignIn();
            using var ask = new HttpRequestMessage(HttpMethod.Post, host + "/api/v2/client")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { query = "{ rateLimitData { limitPerHour pointsSpentThisHour pointsResetIn } " + query + " }" }), Encoding.UTF8, "application/json"),
            };
            using var answer = http.Send(ask);
            if ((int)answer.StatusCode is 429 or >= 500 && attempt < 5)
            {
                var wait = answer.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(20 * attempt);
                say($"FFLogs asks to wait {wait.TotalSeconds:0} s");
                Thread.Sleep(wait);
                continue;
            }

            if (!answer.IsSuccessStatusCode)
                throw new InvalidOperationException($"FFLogs answered {(int)answer.StatusCode}.");
            var body = JsonDocument.Parse(answer.Content.ReadAsStream());
            if (body.RootElement.TryGetProperty("errors", out var errors) && errors.GetArrayLength() > 0)
                throw new InvalidOperationException("FFLogs: " + errors[0].GetProperty("message").GetString());
            var rate = body.RootElement.GetProperty("data").GetProperty("rateLimitData");
            var (limit, spent, left) = (rate.GetProperty("limitPerHour").GetDouble(), rate.GetProperty("pointsSpentThisHour").GetDouble(), rate.GetProperty("pointsResetIn").GetDouble());
            var cost = spent - Points.Spent;
            if (cost is > 0 and < 500 && Points.Limit > 0)
                (Searching, Reading) = query.Contains("events(") || query.Contains("masterData") ? (Searching, Reading + cost) : (Searching + cost, Reading);
            Points = (spent, limit);
            if (spent > limit * Allowance)
            {
                if (!Waits)
                    throw new OperationCanceledException($"{spent:0} of {limit:0} points used; again in {left / 60:0} minutes");
                say($"{spent:0} of {limit:0} points used this hour: waiting {left / 60:0} minutes");
                Thread.Sleep(TimeSpan.FromSeconds(left + 5));
            }

            return body;
        }
    }

    /// <summary>The raid tiers FFLogs knows, newest first.</summary>
    public List<(long Id, string Name)> Zones()
    {
        using var d = Ask("worldData { zones { id name } }");
        return d.RootElement.GetProperty("data").GetProperty("worldData").GetProperty("zones").EnumerateArray()
            .Select(z => (z.GetProperty("id").GetInt64(), z.GetProperty("name").GetString() ?? "")).OrderByDescending(z => z.Item1).ToList();
    }

    /// <summary>Pulls in one page of public reports of a tier, in the duties asked for.</summary>
    public (List<Fight> Fights, bool More) Reports(long zone, DateTime from, DateTime to, int page, ICollection<uint> territories)
    {
        long Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds();
        using var d = Ask($"reportData {{ reports(zoneID: {zone}, startTime: {Ms(from)}, endTime: {Ms(to)}, limit: 12, page: {page}) {{ has_more_pages data {{ code " +
                          "fights(killType: Encounters) { id startTime endTime kill friendlyPlayers gameZone { id name } } } } }");
        var reports = d.RootElement.GetProperty("data").GetProperty("reportData").GetProperty("reports");
        var found = new List<Fight>();
        foreach (var report in reports.GetProperty("data").EnumerateArray())
        {
            if (!report.TryGetProperty("fights", out var fights) || fights.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var f in fights.EnumerateArray())
            {
                if (!f.TryGetProperty("gameZone", out var place) || place.ValueKind != JsonValueKind.Object || !territories.Contains((uint)place.GetProperty("id").GetDouble()))
                    continue;
                // A light or a full party: alliances are too much to read and are not judged.
                if (f.TryGetProperty("friendlyPlayers", out var there) && there.ValueKind == JsonValueKind.Array && there.GetArrayLength() > 12)
                    continue;
                found.Add(new Fight(report.GetProperty("code").GetString()!, f.GetProperty("id").GetInt64(), (long)f.GetProperty("startTime").GetDouble(), (long)f.GetProperty("endTime").GetDouble(),
                    f.TryGetProperty("kill", out var kill) && kill.ValueKind == JsonValueKind.True, (uint)place.GetProperty("id").GetDouble(), place.GetProperty("name").GetString() ?? ""));
            }
        }

        return (found, reports.GetProperty("has_more_pages").GetBoolean());
    }

    /// <summary>A pull known by its report and number.</summary>
    public ReplayedPull? Again(string code, long id, uint territory)
    {
        using var d = Ask($"reportData {{ report(code: \"{code}\") {{ fights(fightIDs: [{id}]) {{ id startTime endTime kill gameZone {{ id name }} }} }} }}");
        var f = d.RootElement.GetProperty("data").GetProperty("reportData").GetProperty("report").GetProperty("fights")[0];
        return Read(new Fight(code, id, (long)f.GetProperty("startTime").GetDouble(), (long)f.GetProperty("endTime").GetDouble(), false, territory, f.GetProperty("gameZone").GetProperty("name").GetString() ?? ""));
    }

    /// <summary>Reports that cannot be read: archived, or taken back by their owner.</summary>
    private readonly HashSet<string> closed = new();

    /// <summary>One pull, read into memory. Players are known by their number and job only. Null when it cannot be read.</summary>
    public ReplayedPull? Read(Fight fight)
    {
        if (closed.Contains(fight.Code))
            return null;
        try
        {
            return ReadOpen(fight);
        }
        catch (InvalidOperationException e) when (e.Message.StartsWith("FFLogs:", StringComparison.Ordinal))
        {
            closed.Add(fight.Code);
            return null;
        }
    }

    private ReplayedPull? ReadOpen(Fight fight)
    {
        var pages = new List<JsonDocument>();
        try
        {
            var head = Ask($"reportData {{ report(code: \"{fight.Code}\") {{ masterData {{ players: actors(type: \"Player\") {{ id type subType }} enemies: actors(type: \"NPC\") {{ id type subType name }} " +
                           $"pets: actors(type: \"Pet\") {{ id type subType }} }} fights(fightIDs: [{fight.Id}]) {{ id startTime endTime kill friendlyPlayers }} }} }}");
            pages.Add(head);
            var report = head.RootElement.GetProperty("data").GetProperty("reportData").GetProperty("report");
            var master = report.GetProperty("masterData");
            var events = new List<JsonElement>();
            for (long? from = fight.Start; from != null;)
            {
                var page = Ask($"reportData {{ report(code: \"{fight.Code}\") {{ events(fightIDs: [{fight.Id}], startTime: {from}, endTime: {fight.End}, includeResources: true, limit: 10000, filterExpression: \"{Needed}\") {{ data nextPageTimestamp }} }} }}");
                pages.Add(page);
                var some = page.RootElement.GetProperty("data").GetProperty("reportData").GetProperty("report").GetProperty("events");
                events.AddRange(some.GetProperty("data").EnumerateArray());
                var next = some.GetProperty("nextPageTimestamp");
                var then = next.ValueKind == JsonValueKind.Number ? (long)next.GetDouble() : (long?)null;
                from = then > from ? then : null;
            }

            if (Environment.GetEnvironmentVariable("WIPETALLY_TYPES") != null)
            {
                // What was noted in the last seconds of everyone who died: times before the death, no names.
                static long N(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? (long)v.GetDouble() : 0;
                foreach (var death in events.Where(e => e.GetProperty("type").GetString() == "death").Take(16))
                    say($"death {(N(death, "timestamp") - fight.Start) / 1000.0:0.0}: " + string.Join(" | ", events.Where(e => e.GetProperty("type").GetString() is "damage" or "calculateddamage" && N(e, "targetID") == N(death, "targetID")
                        && N(e, "timestamp") <= N(death, "timestamp") && N(e, "timestamp") > N(death, "timestamp") - 5000).Select(e => $"-{(N(death, "timestamp") - N(e, "timestamp")) / 1000.0:0.0}s {(e.GetProperty("type").GetString() == "damage" ? "hit" : "calc")} {N(e, "abilityGameID"):X} {N(e, "amount") + N(e, "absorbed")}{(N(e, "overkill") > 0 ? $"+{N(e, "overkill")} over" : "")}{(e.TryGetProperty("unpaired", out _) ? " UNPAIRED" : "")} hp {(e.TryGetProperty("targetResources", out var r) ? N(r, "hitPoints") : -1)}")));
            }

            var actors = new[] { "players", "enemies", "pets" }.SelectMany(k => master.GetProperty(k).EnumerateArray());
            return reader.Pull(report.GetProperty("fights")[0], actors, events, fight.Territory, fight.Zone);
        }
        finally
        {
            foreach (var page in pages)
                page.Dispose();
        }
    }
}
