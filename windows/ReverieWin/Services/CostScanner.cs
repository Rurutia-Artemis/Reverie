using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Text;
using System.Text.Json;

namespace ReverieWin.Services;

public enum CostProvider { Claude, Codex, Antigravity }

public sealed class TokenUsage
{
    public int Input;
    public int CacheWrite;
    public int CacheRead;
    public int Output;
    public long Total => (long)Input + CacheWrite + CacheRead + Output;
}

public sealed class PriceTier
{
    public int Threshold { get; set; }
    public double? Input { get; set; }
    public double? Output { get; set; }
    public double? CacheRead { get; set; }
    public double? CacheWrite { get; set; }
}

/// <summary>USD per million tokens (mirrors Reverie/app/Sources/Cost/CostModel.swift).</summary>
public sealed class Price
{
    public double Input { get; set; }
    public double Output { get; set; }
    public double CacheRead { get; set; }
    public double CacheWrite { get; set; }
    public int? LongThreshold { get; set; }
    public double? LongInput { get; set; }
    public double? LongOutput { get; set; }
    public double? LongCacheRead { get; set; }
    public double? LongCacheWrite { get; set; }
    public List<PriceTier>? ContextTiers { get; set; }
}

public static class Pricing
{
    public const string Version = "models.dev-2026-12-12";
    internal static readonly JsonSerializerOptions JsonOpt = new() { WriteIndented = false, PropertyNameCaseInsensitive = true };
    private const string Endpoint = "https://models.dev/api.json";
    private const int ByteLimit = 16 << 20;

    public static readonly Dictionary<string, Price> BuiltIn = BuildBuiltIn();

    private static readonly object Gate = new();
    private static Dictionary<string, Price> _dynamic = new();
    private static DateTime _catalogFetchedAt = DateTime.MinValue;
    private static DateTime _catalogAttemptAt = DateTime.MinValue;
    private static bool _catalogInFlight;
    private static bool _catalogLoaded;

    public static event Action? CatalogUpdated;

    public static void LoadCatalog()
    {
        if (_catalogLoaded) return;
        _catalogLoaded = true;
        try
        {
            foreach (var path in CatalogPaths())
            {
                if (!File.Exists(path)) continue;
                using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
                var root = doc.RootElement;
                if (!root.TryGetProperty("formatVersion", out var fv) || fv.GetInt32() != 1) continue;
                var prices = new Dictionary<string, Price>();
                if (root.TryGetProperty("prices", out var pe) && pe.ValueKind == JsonValueKind.Object)
                {
                    foreach (var p in pe.EnumerateObject())
                    {
                        try { prices[p.Name] = JsonSerializer.Deserialize<Price>(p.Value.GetRawText(), JsonOpt)!; }
                        catch { }
                    }
                }
                if (prices.Count < 10) continue;
                lock (Gate) _dynamic = prices;
                if (root.TryGetProperty("fetchedAt", out var fa) && fa.ValueKind == JsonValueKind.String &&
                    DateTime.TryParse(fa.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at))
                    _catalogFetchedAt = at.ToUniversalTime();
                break;
            }
        }
        catch { }
    }

    private static IEnumerable<string> CatalogPaths()
    {
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReverieWin", "pricing-catalog.json");
        yield return Path.Combine(AppContext.BaseDirectory, "pricing-catalog.json");
    }

    public static void SetDynamic(Dictionary<string, Price> table)
    {
        lock (Gate) _dynamic = table;
    }

    public static Dictionary<string, Price> DynamicSnapshot()
    {
        lock (Gate) return new Dictionary<string, Price>(_dynamic);
    }

    public static Price? PriceFor(string model)
    {
        if (BuiltIn.TryGetValue(model, out var p)) return p;
        lock (Gate) return _dynamic.TryGetValue(model, out var d) ? d : null;
    }

    public static bool IsBuiltIn(string model) => BuiltIn.ContainsKey(model);

    /// <summary>Triggers a throttled background models.dev catalog refresh when due.</summary>
    public static void MaybeRefreshCatalog(bool hasUnpriced)
    {
        LoadCatalog();
        var now = DateTime.UtcNow;
        bool stale = _catalogFetchedAt == DateTime.MinValue || (now - _catalogFetchedAt).TotalHours >= 6;
        bool retry = (now - _catalogAttemptAt).TotalMinutes >= 10;
        if (!hasUnpriced && !stale) return;
        if (!retry) return;
        lock (Gate)
        {
            if (_catalogInFlight) return;
            _catalogInFlight = true;
            _catalogAttemptAt = now;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                using var resp = await http.GetAsync(Endpoint, HttpCompletionOption.ResponseHeadersRead);
                if (!resp.IsSuccessStatusCode) return;
                var bytes = await resp.Content.ReadAsByteArrayAsync();
                if (bytes.Length > ByteLimit) return;
                var prices = ParseModelsDevCatalog(bytes);
                if (prices is null || prices.Count < 10) return;
                var previous = DynamicSnapshot();
                bool changed = previous.Count != prices.Count || previous.Any(kv => !prices.TryGetValue(kv.Key, out var np) || !PriceEquals(kv.Value, np));
                lock (Gate) _dynamic = prices;
                _catalogFetchedAt = DateTime.UtcNow;
                try
                {
                    using var stream = File.Create(CatalogPaths().First());
                    using var writer = new Utf8JsonWriter(stream);
                    writer.WriteStartObject();
                    writer.WriteNumber("formatVersion", 1);
                    writer.WriteString("fetchedAt", _catalogFetchedAt.ToString("o"));
                    writer.WriteStartObject("prices");
                    foreach (var (key, value) in prices)
                    {
                        writer.WritePropertyName(key);
                        JsonSerializer.Serialize(writer, value, JsonOpt);
                    }
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }
                catch { }
                if (changed) CatalogUpdated?.Invoke();
            }
            catch { }
            finally
            {
                lock (Gate) _catalogInFlight = false;
            }
        });
    }

    private static bool PriceEquals(Price a, Price b) =>
        a.Input == b.Input && a.Output == b.Output && a.CacheRead == b.CacheRead && a.CacheWrite == b.CacheWrite &&
        a.LongThreshold == b.LongThreshold && a.LongInput == b.LongInput && a.LongOutput == b.LongOutput &&
        a.LongCacheRead == b.LongCacheRead && a.LongCacheWrite == b.LongCacheWrite &&
        (a.ContextTiers?.Count ?? 0) == (b.ContextTiers?.Count ?? 0);

    public static Dictionary<string, Price>? ParseModelsDevCatalog(byte[] data)
    {
        try
        {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            var prices = new Dictionary<string, Price>();
            var providers = new (string Id, CostProvider Provider)[]
            {
                ("openai", CostProvider.Codex), ("anthropic", CostProvider.Claude), ("google", CostProvider.Antigravity),
            };
            foreach (var (id, provider) in providers)
            {
                if (!root.TryGetProperty(id, out var vendor) || vendor.ValueKind != JsonValueKind.Object) continue;
                if (!vendor.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Object) continue;
                var names = new List<string>();
                foreach (var m in models.EnumerateObject()) names.Add(m.Name);
                names.Sort(StringComparer.Ordinal);
                foreach (var raw in names)
                {
                    var model = Normalize(raw, provider);
                    if (model.Length == 0 || (prices.ContainsKey(model) && model != raw)) continue;
                    if (!models.TryGetProperty(raw, out var entry) || entry.ValueKind != JsonValueKind.Object) continue;
                    if (!entry.TryGetProperty("cost", out var cost) || cost.ValueKind != JsonValueKind.Object) continue;
                    var price = CatalogPrice(cost);
                    if (price is null) continue;
                    prices[model] = price;
                }
            }
            return prices.Count >= 10 ? prices : null;
        }
        catch
        {
            return null;
        }
    }

    private static double? Num(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Number) return null;
        if (!e.TryGetDouble(out var v)) return null;
        return v is >= 0 and <= 10000 ? v : null;
    }

    private static double? CostNum(JsonElement cost, string key)
    {
        if (!cost.TryGetProperty(key, out var e) || e.ValueKind == JsonValueKind.Null) return null;
        return Num(e);
    }

    private static Price? CatalogPrice(JsonElement cost)
    {
        var input = CostNum(cost, "input");
        var output = CostNum(cost, "output");
        var read = CostNum(cost, "cache_read") ?? 0;
        var write = CostNum(cost, "cache_write") ?? 0;
        if (input is null || output is null) return null;

        bool ValidRates(JsonElement ctx)
        {
            foreach (var key in new[] { "input", "output", "cache_read", "cache_write" })
            {
                if (!ctx.TryGetProperty(key, out var e) || e.ValueKind == JsonValueKind.Null) continue;
                if (Num(e) is null) return false;
            }
            return true;
        }

        PriceTier Tier(JsonElement ctx, int threshold) => new()
        {
            Threshold = threshold,
            Input = CostNum(ctx, "input"),
            Output = CostNum(ctx, "output"),
            CacheRead = CostNum(ctx, "cache_read"),
            CacheWrite = CostNum(ctx, "cache_write"),
        };

        PriceTier? legacy = null;
        if (cost.TryGetProperty("context_over_200k", out var legacyEl) && legacyEl.ValueKind != JsonValueKind.Null)
        {
            if (legacyEl.ValueKind != JsonValueKind.Object || !ValidRates(legacyEl)) return null;
            legacy = Tier(legacyEl, 200_000);
        }

        var tiers = new List<PriceTier>();
        if (cost.TryGetProperty("tiers", out var tiersEl) && tiersEl.ValueKind != JsonValueKind.Null)
        {
            if (tiersEl.ValueKind != JsonValueKind.Array) return null;
            var thresholds = new HashSet<int>();
            foreach (var entry in tiersEl.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) return null;
                if (!entry.TryGetProperty("tier", out var tier) || tier.ValueKind != JsonValueKind.Object) return null;
                if (!tier.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String) return null;
                var type = typeEl.GetString() ?? "";
                if (type.Length == 0 || !ValidRates(entry)) return null;
                if (type != "context") continue;
                if (!tier.TryGetProperty("size", out var sizeEl) || Num(sizeEl) is not { } size) return null;
                if (size < 1000 || size > 10_000_000 || Math.Round(size) != size) return null;
                int th = (int)size;
                if (!thresholds.Add(th)) return null;
                tiers.Add(Tier(entry, th));
            }
            tiers.Sort((a, b) => a.Threshold.CompareTo(b.Threshold));
        }
        else if (legacy is not null)
        {
            tiers.Add(legacy);
        }

        var first = tiers.Count > 0 ? tiers[0] : null;
        return new Price
        {
            Input = input.Value,
            Output = output.Value,
            CacheRead = read,
            CacheWrite = write,
            LongThreshold = first?.Threshold,
            LongInput = first?.Input,
            LongOutput = first?.Output,
            LongCacheRead = first?.CacheRead,
            LongCacheWrite = first?.CacheWrite,
            ContextTiers = tiers.Count > 1 ? tiers : null,
        };
    }

    public static string Normalize(string raw, CostProvider provider)
    {
        var m = raw.Trim().ToLowerInvariant();
        switch (provider)
        {
            case CostProvider.Claude:
                if (m.StartsWith("anthropic.", StringComparison.Ordinal)) m = m["anthropic.".Length..];
                m = System.Text.RegularExpressions.Regex.Replace(m, @"-v\d+:\d+$", "");
                m = System.Text.RegularExpressions.Regex.Replace(m, @"-\d{8}$", "");
                break;
            case CostProvider.Codex:
                if (m.StartsWith("openai/", StringComparison.Ordinal)) m = m["openai/".Length..];
                if (m == "gpt-5.6") m = "gpt-5.6-sol";
                if (m == "gpt-reserve") m = "gpt-5.6-luna";
                break;
            case CostProvider.Antigravity:
                if (m.StartsWith("google/", StringComparison.Ordinal)) m = m["google/".Length..];
                m = System.Text.RegularExpressions.Regex.Replace(
                    m, @"-((tiered-(xhigh|high|medium|low))|tiered|xhigh|high|medium|low|trial)$", "");
                switch (m)
                {
                    case "gemini-pro-orchestrator-neon": return "gemini-4-neon";
                    case "gemini-pro-orchestrator": return "gemini-4-carbon";
                    case "gemini-pro-orchestrator-argon": return "gemini-4-argon";
                }
                break;
        }
        return m;
    }

    public static double Usd(TokenUsage usage, Price p)
    {
        long inputTokens = usage.Input + usage.CacheWrite + usage.CacheRead;
        double i = p.Input, o = p.Output, cr = p.CacheRead, cw = p.CacheWrite;
        if (p.ContextTiers is { Count: > 0 } tiers)
        {
            PriceTier? tier = null;
            foreach (var t in tiers) if (inputTokens > t.Threshold) tier = t;
            if (tier is not null)
            {
                i = tier.Input ?? i;
                o = tier.Output ?? o;
                cr = tier.CacheRead ?? cr;
                cw = tier.CacheWrite ?? cw;
            }
        }
        else if (p.LongThreshold is int threshold && inputTokens > threshold)
        {
            i = p.LongInput ?? i;
            o = p.LongOutput ?? o;
            cr = p.LongCacheRead ?? cr;
            cw = p.LongCacheWrite ?? cw;
        }
        return ((double)usage.Input * i + usage.Output * o + usage.CacheRead * cr + usage.CacheWrite * cw) / 1_000_000;
    }

    public static string DisplayName(string model)
    {
        if (string.Equals(model, "codex-auto-review", StringComparison.OrdinalIgnoreCase))
            return AppSettings.Language == "en" ? "Auto review" : "自动审核";
        var parts = model.Split('-', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count == 0) return model;
        if (parts[0] == "claude")
        {
            parts.RemoveAt(0);
            if (parts.Count == 0) return model;
            var family = parts[0];
            var version = string.Join(".", parts.Skip(1).Where(p => int.TryParse(p, out _)));
            return char.ToUpperInvariant(family[0]) + family[1..] + (version.Length == 0 ? "" : " " + version);
        }
        if (parts[0] == "gemini" && parts.Count >= 2)
            return "Gemini " + string.Join(" ", parts.Skip(1).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
        if (parts[0] == "gpt" && parts.Count >= 2)
        {
            var rest = string.Join(" ", parts.Skip(2).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
            return "GPT-" + parts[1] + (rest.Length == 0 ? "" : " " + rest);
        }
        return model;
    }

    private static Dictionary<string, Price> BuildBuiltIn()
    {
        static Price P(double i, double o, double cr, double cw, int? lt = null, double? li = null,
            double? lo = null, double? lcr = null, double? lcw = null) => new()
        {
            Input = i, Output = o, CacheRead = cr, CacheWrite = cw,
            LongThreshold = lt, LongInput = li, LongOutput = lo, LongCacheRead = lcr, LongCacheWrite = lcw,
        };
        var t = new Dictionary<string, Price>
        {
            ["claude-opus-5-5"] = P(4, 20, 0.2, 5),
            ["claude-sonnet-5-5"] = P(2, 10, 0.1, 2.5),
            ["claude-fable-5-2"] = P(8, 40, 0.2, 10),
            ["claude-haiku-5-5"] = P(0.1, 0.5, 0.01, 0.125, 100_000, 0.5, 2.5, 0.05, 0.625),
            ["gpt-6.2-astra"] = P(8, 40, 0.4, 10, 272_000, 16, 60, 0.8, 20),
            ["gpt-6.2-sol"] = P(2, 10, 0.1, 2.5, 272_000, 4, 15, 0.2, 5),
            ["gpt-6.1-terra"] = P(1, 5, 0.05, 1.25, 272_000, 2, 7.5, 0.1, 2.5),
            ["claude-opus-5"] = P(5, 25, 0.5, 6.25),
            ["claude-opus-4-8"] = P(5, 25, 0.5, 6.25),
            ["claude-sonnet-5"] = P(2, 10, 0.2, 2.5),
            ["claude-fable-5-1"] = P(10, 50, 0.25, 12.5),
            ["claude-fable-5"] = P(10, 50, 1, 12.5),
            ["claude-haiku-4-5"] = P(1, 5, 0.1, 1.25),
            ["gpt-6-astra"] = P(10, 50, 1, 12.5, 272_000, 20, 75, 2, 25),
            ["gpt-6-sol"] = P(2, 10, 0.2, 2.5, 272_000, 4, 15, 0.4, 5),
            ["gpt-6-luna"] = P(0.1, 0.5, 0.01, 0.125, 272_000, 0.2, 0.75, 0.02, 0.25),
            ["gpt-5.6-sol"] = P(4, 20, 0.4, 5, 272_000, 8, 30, 0.8, 10),
            ["gpt-5.6-terra"] = P(2, 12, 0.2, 2.5, 272_000, 4, 18, 0.4, 5),
            ["gpt-5.6-luna"] = P(0.2, 1.2, 0.02, 0.25, 272_000, 0.4, 1.8, 0.04, 0.5),
            ["gpt-5.5"] = P(5, 30, 0.5, 6.25, 272_000, 10, 45, 1, 12.5),
            ["gemini-4-neon"] = P(3, 15, 0.15, 0),
            ["gemini-4-argon"] = P(4, 20, 0.2, 0),
            ["gemini-4-carbon"] = P(4, 20, 0.2, 0),
            ["gemini-4-hydrogen"] = P(1.5, 7.5, 0.075, 0),
            ["gemini-3.5-flash-lite"] = P(0.3, 2.5, 0.03, 0),
            ["gpt-6.3-astra"] = P(8, 40, 0.4, 10, 272_000, 16, 60, 0.8, 20),
            ["gpt-6.1-sol"] = P(2, 10, 0.1, 2.5, 272_000, 4, 15, 0.2, 5),
            ["gpt-5.5-pro"] = P(30, 180, 0, 0, 272_000, 60, 270),
            ["gpt-5.4"] = P(2.5, 15, 0.25, 0, 272_000, 5, 22.5, 0.5),
            ["gpt-5.4-pro"] = P(30, 180, 0, 0, 272_000, 60, 270),
            ["gpt-5.4-mini"] = P(0.75, 4.5, 0.075, 0),
            ["gpt-5.4-nano"] = P(0.2, 1.25, 0.02, 0),
            ["gpt-5.3-codex"] = P(1.75, 14, 0.175, 0),
            ["gpt-5.2"] = P(1.75, 14, 0.175, 0),
            ["gpt-5.2-pro"] = P(21, 168, 0, 0),
            ["gpt-5.1"] = P(1.25, 10, 0.125, 0),
            ["gpt-5"] = P(1.25, 10, 0.125, 0),
            ["gpt-5-pro"] = P(15, 120, 0, 0),
            ["gpt-5-mini"] = P(0.25, 2, 0.025, 0),
            ["gpt-5-nano"] = P(0.05, 0.4, 0.005, 0),
            ["claude-opus-4-7"] = P(5, 25, 0.5, 6.25),
            ["claude-opus-4-6"] = P(5, 25, 0.5, 6.25),
            ["claude-opus-4-5"] = P(5, 25, 0.5, 6.25),
            ["claude-sonnet-4-6"] = P(3, 15, 0.3, 3.75),
            ["gemini-3.8-flash"] = P(0.75, 3.75, 0.075, 0),
            ["gemini-3.7-flash"] = P(0.75, 3.75, 0.075, 0),
            ["gemini-3.6-flash"] = P(0.75, 3.75, 0.075, 0),
            ["gemini-3.5-flash"] = P(1.5, 9, 0.15, 0),
            ["gemini-3.1-pro-preview"] = P(2, 12, 0.2, 0, 200_000, 4, 18, 0.4, 0),
            ["gemini-3.1-pro-preview-customtools"] = P(2, 12, 0.2, 0, 200_000, 4, 18, 0.4, 0),
            ["gemini-3.1-flash-lite"] = P(0.25, 1.5, 0.025, 0),
            ["gemini-3-flash-preview"] = P(0.5, 3, 0.05, 0),
        };
        foreach (var model in new[] { "gpt-6.2-astra", "gpt-6.2-sol", "gpt-6.1-sol", "gpt-6-astra" })
            t[model + "-healthcare"] = t[model];
        return t;
    }
}

public sealed class CostRow
{
    public int Day { get; set; }               // yyyymmdd, local time
    public CostProvider Provider { get; set; }
    public string Model { get; set; } = "";
    public long Input { get; set; }
    public long CacheWrite { get; set; }
    public long CacheRead { get; set; }
    public long Output { get; set; }
    public double Usd { get; set; }
    public int Requests { get; set; }
    public long Tokens => Input + CacheWrite + CacheRead + Output;
    internal CostRow Copy() => (CostRow)MemberwiseClone();
}

public sealed class CostScanResult
{
    public List<CostRow> Rows { get; set; } = new();
    // Local counters also include models with no price. Never export them as zero-dollar bills.
    internal List<CostRow> UnpricedTokens { get; } = [];
    public bool HasAntigravitySource { get; set; }
    public CodexReading? LatestCodex { get; set; }
    public bool HasClaudeOrCodexSource { get; set; }
}

// Persist only the two numeric quota windows, never the full event or account details.
public sealed record QuotaWindow(double Used, DateTime Reset);
public sealed record CodexReading(DateTime At, QuotaWindow? Short, QuotaWindow? Week)
{
    internal static CodexReading? FromEvent(JsonElement payload, DateTime at)
    {
        if (J.Get(payload,"rate_limits") is not { ValueKind: JsonValueKind.Object } limits ||
            J.Str(J.Get(limits,"limit_id")) is not (null or "codex")) return null;
        QuotaWindow? Window(int length)
        {
            foreach (var key in new[] { "primary", "secondary" })
            {
                var raw = J.Get(limits,key);
                if (J.Num(J.Get(raw,"window_minutes")) == length &&
                    J.Num(J.Get(raw,"used_percent")) is double used && used is >= 0 and <= 100 &&
                    J.Num(J.Get(raw,"resets_at")) is double unix && unix is > 946684800 and < 4102444800)
                    return new(used,DateTimeOffset.FromUnixTimeSeconds((long)unix).LocalDateTime);
            }
            return null;
        }
        var a = Window(300);
        var b = Window(10080);
        return a == null && b == null ? null : new(at,a,b);
    }

    internal List<QuotaItem> Active(DateTime now)
    {
        var items = new List<QuotaItem>();
        if (At > now.AddMinutes(1) || At < now.AddHours(-24)) return items;
        if (Short is { } a && a.Reset > now)
            items.Add(QuotaItem.PercentItem("codex.fiveHour","codex",Sk.Tr("5 小时","5 hours"),a.Used,300,a.Reset));
        if (Week is { } b && b.Reset > now)
            items.Add(QuotaItem.PercentItem("codex.weekly","codex",Sk.Tr("每周","Weekly"),b.Used,10080,b.Reset));
        return items;
    }
}

public sealed class CostFileState
{
    public long Size { get; set; }
    public long CreatedTicks { get; set; }
    public long Parsed { get; set; }
    public CodexReading? LatestCodex { get; set; }
    public long? LastCodexTotal { get; set; }
    public int RepeatedUsage { get; set; }
    public List<CostRow> Rows { get; set; } = new();
    public List<string> Seen { get; set; } = new();
    public string? Model { get; set; }
    public List<string> Unpriced { get; set; } = new();
    public string Root { get; set; } = "";
    public long WriteTicks { get; set; }
    public string? PrefixDigest { get; set; }
    [JsonInclude, JsonRequired] internal List<CostCharge> Charges { get; set; } = [];

    // The cache always keeps the complete contribution from each source. Excluding
    // duplicate requests is a publication decision, never a destructive cache edit.
    internal CostFileState Fork()
    {
        var next = (CostFileState)MemberwiseClone();
        next.Rows = Rows.Select(r => r.Copy()).ToList();
        next.Unpriced = [.. Unpriced];
        next.Seen = [.. Seen];
        next.Charges = [.. Charges];
        return next;
    }

    internal void Commit(CostFileState source)
    {
        Root = source.Root;
        Size = source.Size;
        CreatedTicks = source.CreatedTicks;
        Parsed = source.Parsed;
        WriteTicks = source.WriteTicks;
        PrefixDigest = source.PrefixDigest;
        LatestCodex = source.LatestCodex;
        LastCodexTotal = source.LastCodexTotal;
        RepeatedUsage = source.RepeatedUsage;
        Model = source.Model;
        Seen = source.Seen;
        Rows = source.Rows;
        Unpriced = source.Unpriced;
        Charges = source.Charges;
    }
}

public sealed class CostCache
{
    public const int CurrentVersion = 5; // v4 discarded the usage of unpriced models.
    [JsonRequired] public int Version { get; set; } = CurrentVersion;
    [JsonRequired] public string PricingVersion { get; set; } = Pricing.Version;
    [JsonRequired] public string Zone { get; set; } = TimeZoneInfo.Local.Id;
    internal bool Compatible => Version == CurrentVersion && PricingVersion == Pricing.Version && Zone == TimeZoneInfo.Local.Id;
    public string DynamicKey { get; set; } = "";
    public Dictionary<string, CostFileState> Files { get; set; } = new();
}

/// <summary>
/// Local cost ledger: scans Claude Code / Codex JSONL sessions and Antigravity sqlite databases,
/// prices every request with built-in + models.dev prices (port of reverie/app/Sources/Cost/*).
/// </summary>
public sealed partial class CostScanner
{
    private const int LookbackDays = 35;
    private static readonly JsonSerializerOptions CacheJson = new() { WriteIndented = false, PropertyNameCaseInsensitive = true };

    private readonly object _gate = new();
    private CostCache? _cache;
    // Each scan checks DynamicKey, including after an asynchronous catalog
    // refresh. A static event subscription here would retain every closed simulator
    // together with all of its per-request history.
    public CostScanner() => Pricing.LoadCatalog();
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static IEnumerable<(CostProvider Provider, string Root)> Roots()
    {
        yield return (CostProvider.Claude, Path.Combine(Home, ".claude", "projects"));
        yield return (CostProvider.Codex, Path.Combine(Home, ".codex", "sessions"));
        yield return (CostProvider.Codex, Path.Combine(Home, ".codex", "archived_sessions"));
        yield return (CostProvider.Antigravity, Path.Combine(Home, ".gemini", "antigravity-cli", "conversations"));
        yield return (CostProvider.Antigravity, Path.Combine(Home, ".gemini", "antigravity", "conversations"));
    }

    private static string CachePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReverieWin", "cost-cache.json");
    private static string FallbackCachePath => Path.Combine(AppContext.BaseDirectory, "cost-cache.json");

    // Include context tiers and threshold changes, not just the base rates.
    private static string DynamicKey(Dictionary<string, Price> prices) =>
        Convert.ToBase64String(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            prices.OrderBy(k => k.Key, StringComparer.Ordinal))));

    private static void InvalidateDynamic(CostCache? cache)
    {
        if (cache == null) return;
        // Preserve the last good snapshot if a provider is temporarily inaccessible.
        foreach (var state in cache.Files.Values)
            if (state.Unpriced.Count > 0 || state.Rows.Any(r => !Pricing.IsBuiltIn(r.Model)))
                state.WriteTicks = -1;
    }

    private CostCache LoadCache()
    {
        if (_cache is { Compatible: true }) return _cache;
        CostCache? cache = null;
        foreach (var path in new[] { CachePath, FallbackCachePath }.OrderByDescending(File.GetLastWriteTimeUtc))
        {
            try
            {
                if (!File.Exists(path)) continue;
                using var stream = OpenSnapshot(path);
                cache = JsonSerializer.Deserialize<CostCache>(stream, CacheJson);
                if (cache is not null) break;
            }
            catch { }
        }
        if (cache is not { Compatible: true, Files: not null } || cache.Files.Values.Any(f =>
            f is null || f.Root == null || f.Rows is null || f.Seen is null || f.Charges is null || f.Unpriced is null ||
            f.Rows.Any(row => row == null || row.Model == null || row.Requests < 0) ||
            f.Charges.Any(c => (uint)c.Row >= f.Rows.Count) || f.Rows.Sum(r => (long)r.Requests) != f.Charges.Count))
            cache = new CostCache();
        _cache = cache;
        return cache;
    }

    // Enumeration itself can fail after a drive goes offline. Only prune missing
    // files for roots we managed to enumerate completely, including deleted roots.
    private static CostScanResult ScanSources(CostCache cache, IEnumerable<(CostProvider Provider, string Root)> roots,
        DateTime cutoffUtc, ref bool unpricedAny)
    {
        var result = new CostScanResult();
        var observed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (provider, root) in roots)
        {
            bool database = provider == CostProvider.Antigravity;
            try
            {
                var dir = new DirectoryInfo(root);
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = !database,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                    IgnoreInaccessible = false
                };
                foreach (var fi in dir.EnumerateFiles(database ? "*.db" : "*.jsonl", options))
                {
                    if (database && fi.Name.StartsWith("conversation_summaries", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        if ((database ? DbStamp(fi).Ticks : fi.LastWriteTimeUtc.Ticks) < cutoffUtc.Ticks) continue;
                        observed.Add(fi.FullName);
                        if (database) ScanAntigravity(fi, root, cache, ref unpricedAny);
                        else ScanJsonl(fi, provider, root, cache, ref unpricedAny);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        observed.Add(fi.FullName);
                    }
                }
            }
            catch (DirectoryNotFoundException) when (!Directory.Exists(root)) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                foreach (var (path, prior) in cache.Files)
                    if (prior.Root.Equals(root, StringComparison.OrdinalIgnoreCase)) observed.Add(path);
            }
        }
        foreach (var key in cache.Files.Keys.Where(k => !observed.Contains(k)).ToList())
            cache.Files.Remove(key);
        result.HasAntigravitySource = observed.Any(path => path.EndsWith(".db", StringComparison.OrdinalIgnoreCase));
        result.HasClaudeOrCodexSource = observed.Any(path => path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase));
        Publish(cache, result);
        return result;
    }

    private static void SaveCache(CostCache cache)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(cache, CacheJson);
        try
        {
            var dir = Path.GetDirectoryName(CachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            AppSettings.WriteSettings(CachePath, json);
            return;
        }
        catch { }
        try { AppSettings.WriteSettings(FallbackCachePath, json); } catch { }
    }

    public CostScanResult Scan()
    {
        lock (_gate)
        {
            var cache = LoadCache();
            var dynKey = DynamicKey(Pricing.DynamicSnapshot());
            if (cache.DynamicKey != dynKey)
            {
                InvalidateDynamic(cache);
                cache.DynamicKey = dynKey;
            }

            var unpricedAny = false;
            var result = ScanSources(cache, Roots(), DateTime.Now.AddDays(-LookbackDays).ToUniversalTime(), ref unpricedAny);
            if (!AppSettings.Simulation) SaveCache(cache);
            unpricedAny |= cache.Files.Values.Any(f => f.Unpriced.Count != 0);
            if (!AppSettings.Simulation) Pricing.MaybeRefreshCatalog(unpricedAny || (DateTime.UtcNow - LoadingCatalogTime()).TotalHours >= 6);
            return result;
        }
    }

    private static DateTime LoadingCatalogTime()
    {
        // treated as stale until a catalog has actually been saved; the fetcher itself throttles
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReverieWin", "pricing-catalog.json");
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        }
        catch { return DateTime.MinValue; }
    }

    private static void ParseLine(ReadOnlyMemory<byte> line, CostProvider provider, CostFileState state,
        HashSet<string> seenSet, IncrementalHash fingerprint, ref bool unpricedAny)
    {
        var seenList = state.Seen;
        var model = state.Model;
        if (provider == CostProvider.Claude)
        {
            if (line.Span.IndexOf("\"usage\""u8) < 0) return;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var obj = doc.RootElement;
                if (!obj.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object) return;
                if (!msg.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) return;
                if (!msg.TryGetProperty("model", out var mEl) || mEl.ValueKind != JsonValueKind.String) return;
                var rawModel = mEl.GetString() ?? "";
                if (rawModel.StartsWith('<')) return;
                if (!obj.TryGetProperty("timestamp", out var tsEl) || tsEl.ValueKind != JsonValueKind.String) return;
                if (!TryParseLocal(tsEl.GetString(), out var ts)) return;
                var id = msg.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() ?? "" : "";
                var rid = obj.TryGetProperty("requestId", out var ridEl) && ridEl.ValueKind == JsonValueKind.String ? ridEl.GetString() ?? "" : "";
                var key = id + ":" + rid;
                if (key != ":")
                {
                    key = RequestDigest(key);
                    if (seenSet.Contains(key)) return;
                    seenSet.Add(key);
                    seenList.Add(key);
                    if (seenList.Count > 400)
                    {
                        seenSet.Remove(seenList[0]);
                        seenList.RemoveAt(0);
                    }
                }
                var u = new TokenUsage
                {
                    Input = IntField(usage, "input_tokens"),
                    CacheWrite = IntField(usage, "cache_creation_input_tokens"),
                    CacheRead = IntField(usage, "cache_read_input_tokens"),
                    Output = IntField(usage, "output_tokens"),
                };
                if (u.Total <= 0) return;
                AddEvent(state, u,
                    CostProvider.Claude, Pricing.Normalize(rawModel, CostProvider.Claude), ts, ref unpricedAny, Digest(fingerprint));
            }
            catch (JsonException) { }
            catch (InvalidOperationException) { }
        }
        else if (provider == CostProvider.Codex)
        {
            if (line.Span.IndexOf("\"turn_context\""u8) < 0 && line.Span.IndexOf("\"token_count\""u8) < 0)
                return;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var obj = doc.RootElement;
                if (!obj.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String) return;
                var type = typeEl.GetString();
                if (type == "turn_context")
                {
                    if (obj.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object &&
                        payload.TryGetProperty("model", out var mEl) && mEl.ValueKind == JsonValueKind.String)
                    {
                        model = Pricing.Normalize(mEl.GetString() ?? "", CostProvider.Codex);
                        state.Model = model;
                    }
                    return;
                }
                if (type is not ("event_msg" or "token_count")) return;
                if (!obj.TryGetProperty("payload", out var pay) || pay.ValueKind != JsonValueKind.Object) return;
                if (!pay.TryGetProperty("type", out var pType) || pType.GetString() != "token_count") return;
                if (!obj.TryGetProperty("timestamp", out var tsEl) || tsEl.ValueKind != JsonValueKind.String) return;
                if (!TryParseLocal(tsEl.GetString(), out var ts)) return;
                if ((state.LatestCodex == null || ts >= state.LatestCodex.At) && CodexReading.FromEvent(pay,ts) is { } reading)
                    state.LatestCodex = reading;
                if (string.IsNullOrEmpty(model)) return;
                if (!pay.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object) return;
                if (!info.TryGetProperty("last_token_usage", out var last) || last.ValueKind != JsonValueKind.Object) return;
                // Codex can emit the same cumulative usage again for a quota update.
                // Keep the boundary across incremental reads, scoped to this rollout.
                if (info.TryGetProperty("total_token_usage", out var cumulative) &&
                    cumulative.ValueKind == JsonValueKind.Object &&
                    cumulative.TryGetProperty("total_tokens", out var counter) &&
                    counter.ValueKind == JsonValueKind.Number && counter.TryGetInt64(out long total) && total > 0)
                {
                    if (state.LastCodexTotal == total) { state.RepeatedUsage++; return; }
                    state.LastCodexTotal = total;
                }
                int input = IntField(last, "input_tokens");
                int cached = IntField(last, "cached_input_tokens");
                int cw = IntField(last, "cache_write_input_tokens");
                var u = new TokenUsage
                {
                    Input = Math.Max(0, input - cached - cw),
                    CacheWrite = cw,
                    CacheRead = cached,
                    Output = IntField(last, "output_tokens"),
                };
                if (u.Total <= 0) return;
                AddEvent(state, u, CostProvider.Codex, model, ts, ref unpricedAny, Digest(fingerprint));
            }
            catch (JsonException) { }
            catch (InvalidOperationException) { }
        }
    }

    private static void AddEvent(CostFileState state, TokenUsage u, CostProvider provider, string model,
        DateTime localTs, ref bool unpricedAny, string? evidence)
    {
        var price = Pricing.PriceFor(model);
        if (price is null)
        {
            unpricedAny = true;
            if (!state.Unpriced.Contains(model)) state.Unpriced.Add(model);
        }
        int day = localTs.Year * 10000 + localTs.Month * 100 + localTs.Day;
        var index = state.Rows.FindIndex(r => r.Day == day && r.Provider == provider && r.Model == model);
        if (index < 0)
        {
            index = state.Rows.Count;
            state.Rows.Add(new CostRow { Day = day, Provider = provider, Model = model });
        }
        var charge = new CostCharge(index, evidence, u.Input, u.CacheWrite, u.CacheRead, u.Output,
            price is null ? 0 : Pricing.Usd(u, price));
        state.Charges.Add(charge);
        charge.AddTo(state.Rows[index]);
    }

    private static int IntField(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number)
        {
            if (v.TryGetInt32(out var i)) return i;
            if (v.TryGetDouble(out var d)) return (int)d;
        }
        return 0;
    }

    private static bool TryParseLocal(string? s, out DateTime local)
    {
        local = default;
        if (string.IsNullOrWhiteSpace(s)) return false;
        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dto))
        {
            local = dto.LocalDateTime;
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------ antigravity

    private static (long Size, long Ticks, long Created) DbStamp(FileInfo fi)
    {
        fi.Refresh();
        var wal = new FileInfo(fi.FullName + "-wal");
        long bytes = fi.Length;
        long ticks = fi.LastWriteTimeUtc.Ticks;
        if (wal.Exists)
        {
            bytes += wal.Length;
            ticks = Math.Max(ticks, wal.LastWriteTimeUtc.Ticks);
        }
        return (bytes, ticks, fi.CreationTimeUtc.Ticks);
    }

    private static void ScanAntigravity(FileInfo fi, string root, CostCache cache, ref bool unpricedAny)
    {
        var stamp = DbStamp(fi);
        if (cache.Files.TryGetValue(fi.FullName, out var old) &&
            (old.Size, old.WriteTicks, old.CreatedTicks) == stamp) return;

        // Rebuild only changed databases. An equal max(idx) can still have edits.
        // Never replace a good snapshot with a partial query or copy a live WAL
        // database to a temporary directory without its journal.
        var state = new CostFileState { Root = root, Size = stamp.Size, WriteTicks = stamp.Ticks, CreatedTicks = stamp.Created };
        var db = OpenSqlite(fi.FullName);
        if (db == IntPtr.Zero) return;
        try
        {
            if (!ScanAntigravityDb(db, fi, state, ref unpricedAny)) return;
        }
        finally { CloseSqlite(db); }
        if (DbStamp(fi) == stamp) cache.Files[fi.FullName] = state;
    }

    private static bool ScanAntigravityDb(IntPtr db, FileInfo fi, CostFileState state, ref bool unpricedAny)
    {
        Sqlite3.sqlite3_busy_timeout(db, 500);
        // conversation date
        DateTime? convDate = null;
        var traj = Prepare(db, "SELECT data FROM trajectory_metadata_blob WHERE id = 'main' LIMIT 1");
        if (traj != IntPtr.Zero)
        {
            if (Sqlite3.sqlite3_step(traj) == Sqlite3.ROW)
            {
                var d = ReadBlob(traj, 0);
                if (d is not null) convDate = AgyTimestamp(d, 2, 946684800);
            }
            Sqlite3.sqlite3_finalize(traj);
        }
        DateTime birth = DateTime.MinValue;
        try { birth = fi.CreationTime; } catch { }
        if (birth == DateTime.MinValue) birth = fi.LastWriteTime;

        var stepStmt = Prepare(db, "SELECT metadata FROM steps WHERE idx <= ? AND metadata IS NOT NULL ORDER BY idx DESC");
        var genStmt = Prepare(db, "SELECT idx, data FROM gen_metadata ORDER BY idx");
        try
        {
            if (genStmt == IntPtr.Zero) return false;
            var seenSet = new HashSet<string>(StringComparer.Ordinal);
            long lastRead = -1;
            int rc;
            while ((rc = Sqlite3.sqlite3_step(genStmt)) == Sqlite3.ROW)
            {
                long idx = Sqlite3.sqlite3_column_int64(genStmt, 0);
                var data = ReadBlob(genStmt, 1);
                if (data is null || data.Length == 0) continue;
                if (idx >= 0 && idx < long.MaxValue) lastRead = Math.Max(lastRead, idx);
                var body = Proto.Message(data, 1);
                if (body is null) continue;
                var rawModel = Proto.Str(body, 19);
                if (string.IsNullOrEmpty(rawModel)) continue;
                var usage = Proto.Message(body, 4);
                if (usage is null) continue;

                var kvs = Proto.Messages(body, 20);
                string? requestId = null;
                foreach (var kv in kvs)
                {
                    if (Proto.Str(kv, 1) == "request_id") requestId = Proto.Str(kv, 2);
                }
                string? key = string.IsNullOrEmpty(requestId) ? null : RequestDigest(requestId);
                int input = (int)(Proto.Int(usage, 2) ?? 0);
                int output = (int)(Proto.Int(usage, 3) ?? 0);
                int cached = (int)(Proto.Int(usage, 5) ?? 0);
                var u = new TokenUsage { Input = input, Output = output, CacheRead = cached, CacheWrite = 0 };
                if (u.Total <= 0 || (key != null && !seenSet.Add(key))) continue;

                DateTime? date = null;
                int? lastStep = null;
                foreach (var kv in kvs)
                {
                    if (Proto.Str(kv, 1) != "last_step_index") continue;
                    var sv = Proto.Str(kv, 2);
                    if (sv is not null && int.TryParse(sv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) lastStep = n;
                    else if (Proto.Int(kv, 2) is { } iv) lastStep = (int)iv;
                }
                if (lastStep is int lsi && stepStmt != IntPtr.Zero)
                {
                    Sqlite3.sqlite3_reset(stepStmt);
                    Sqlite3.sqlite3_clear_bindings(stepStmt);
                    Sqlite3.sqlite3_bind_int64(stepStmt, 1, lsi);
                    while (Sqlite3.sqlite3_step(stepStmt) == Sqlite3.ROW)
                    {
                        var md = ReadBlob(stepStmt, 0);
                        if (md is null) continue;
                        date = AgyTimestampLocal(md, 1, 0);
                        if (date is not null) break;
                    }
                }
                date ??= convDate?.ToLocalTime();
                if (date is null && birth != DateTime.MinValue) date = birth;
                if (date is null) date = fi.LastWriteTime;

                AddEvent(state, u, CostProvider.Antigravity, Pricing.Normalize(rawModel, CostProvider.Antigravity), date.Value, ref unpricedAny, key);
            }
            if (lastRead >= 0) state.Parsed = lastRead + 1;
            return rc == Sqlite3.DONE;
        }
        finally
        {
            if (genStmt != IntPtr.Zero) Sqlite3.sqlite3_finalize(genStmt);
            if (stepStmt != IntPtr.Zero) Sqlite3.sqlite3_finalize(stepStmt);
        }
    }
    // ------------------------------------------------------------ sqlite interop

    private static IntPtr Prepare(IntPtr db, string sql)
    {
        var bytes = Encoding.UTF8.GetBytes(sql + "\0");
        if (Sqlite3.sqlite3_prepare_v2(db, bytes, bytes.Length - 1, out var stmt, IntPtr.Zero) != 0) return IntPtr.Zero;
        return stmt;
    }

    private static byte[]? ReadBlob(IntPtr stmt, int col)
    {
        if (Sqlite3.sqlite3_column_type(stmt, col) != Sqlite3.BLOB) return null;
        int n = Sqlite3.sqlite3_column_bytes(stmt, col);
        if (n <= 0) return Array.Empty<byte>();
        var ptr = Sqlite3.sqlite3_column_blob(stmt, col);
        if (ptr == IntPtr.Zero) return null;
        var buf = new byte[n];
        Marshal.Copy(ptr, buf, 0, n);
        return buf;
    }

    private static IntPtr OpenSqlite(string path)
    {
        var bytes = Encoding.UTF8.GetBytes(path + "\0");
        int flags = Sqlite3.OPEN_READONLY;
        int rc = Sqlite3.sqlite3_open_v2(bytes, out var db, flags, IntPtr.Zero);
        if (rc != 0)
        {
            if (db != IntPtr.Zero) Sqlite3.sqlite3_close(db);
            return IntPtr.Zero;
        }
        return db;
    }

    private static void CloseSqlite(IntPtr db)
    {
        if (db != IntPtr.Zero) Sqlite3.sqlite3_close(db);
    }

    // ------------------------------------------------------------ proto wire

    private sealed class Proto
    {
        public int Number;
        public int WireType;
        public ulong Varint;
        public byte[]? Bytes;

        public static List<Proto> Parse(byte[] data)
        {
            var list = new List<Proto>();
            int i = 0;
            while (i < data.Length)
            {
                if (!ReadVarint(data, ref i, out var key) || (key >> 3) == 0) break;
                int number = (int)(key >> 3);
                int wt = (int)(key & 7);
                if (wt == 0)
                {
                    if (!ReadVarint(data, ref i, out var v)) break;
                    list.Add(new Proto { Number = number, WireType = 0, Varint = v });
                }
                else if (wt == 2)
                {
                    if (!ReadVarint(data, ref i, out var l) || l > (ulong)(data.Length - i)) break;
                    var buf = new byte[(int)l];
                    Buffer.BlockCopy(data, i, buf, 0, (int)l);
                    i += (int)l;
                    list.Add(new Proto { Number = number, WireType = 2, Bytes = buf });
                }
                else if (wt == 1)
                {
                    if (i + 8 > data.Length) break;
                    i += 8;
                    list.Add(new Proto { Number = number, WireType = 1 });
                }
                else if (wt == 5)
                {
                    if (i + 4 > data.Length) break;
                    i += 4;
                    list.Add(new Proto { Number = number, WireType = 5 });
                }
                else break;
            }
            return list;
        }

        private static bool ReadVarint(byte[] b, ref int i, out ulong value)
        {
            value = 0;
            int shift = 0;
            while (i < b.Length && shift < 64)
            {
                byte c = b[i++];
                value |= (ulong)(c & 0x7F) << shift;
                if (c < 0x80) return true;
                shift += 7;
            }
            return false;
        }

        public static List<Proto>? Message(byte[] data, int n) => Messages(data, n).FirstOrDefault();
        public static List<Proto> Message(List<Proto> fields, int n) => Messages(fields, n).FirstOrDefault() ?? new List<Proto>();
        public static List<List<Proto>> Messages(byte[] data, int n) => Messages(Parse(data), n);
        public static List<List<Proto>> Messages(List<Proto> fields, int n)
        {
            var list = new List<List<Proto>>();
            foreach (var f in fields) if (f.Number == n && f.WireType == 2 && f.Bytes is not null) list.Add(Parse(f.Bytes));
            return list;
        }
        public static string? Str(List<Proto> fields, int n)
        {
            foreach (var f in fields)
                if (f.Number == n && f.WireType == 2 && f.Bytes is not null)
                    return Encoding.UTF8.GetString(f.Bytes);
            return null;
        }
        public static ulong? Int(List<Proto> fields, int n)
        {
            foreach (var f in fields) if (f.Number == n && f.WireType == 0) return f.Varint;
            return null;
        }
    }

    private static DateTime? AgyTimestampLocal(byte[] data, int field, int minimum)
    {
        var d = AgyTimestamp(data, field, minimum);
        return d?.ToLocalTime();
    }

    private static DateTime? AgyTimestamp(byte[] data, int field, int minimum)
    {
        var top = Proto.Parse(data);
        List<Proto>? tsMsg = null;
        foreach (var f in top) if (f.Number == field && f.WireType == 2 && f.Bytes is not null) { tsMsg = Proto.Parse(f.Bytes); break; }
        if (tsMsg is null) return null;
        var sec = Proto.Int(tsMsg, 1);
        var nanos = Proto.Int(tsMsg, 2) ?? 0;
        if (sec is null || sec <= (ulong)minimum || sec > 253_402_300_799UL) return null;
        if (nanos >= 1_000_000_000UL) return null;
        var ms = (long)sec.Value * 1000L + (long)nanos / 1_000_000L;
        return DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
    }
}

internal static class Sqlite3
{
    public const int OPEN_READONLY = 0x00000001;
    public const int ROW = 100;
    public const int DONE = 101;
    public const int BLOB = 4;

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_open_v2")]
    public static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_close")]
    public static extern int sqlite3_close(IntPtr db);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_busy_timeout")]
    public static extern int sqlite3_busy_timeout(IntPtr db, int ms);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_prepare_v2")]
    public static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int nByte, out IntPtr stmt, IntPtr tail);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_step")]
    public static extern int sqlite3_step(IntPtr stmt);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_finalize")]
    public static extern int sqlite3_finalize(IntPtr stmt);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_reset")]
    public static extern int sqlite3_reset(IntPtr stmt);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_clear_bindings")]
    public static extern int sqlite3_clear_bindings(IntPtr stmt);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_bind_int64")]
    public static extern int sqlite3_bind_int64(IntPtr stmt, int index, long value);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_column_int64")]
    public static extern long sqlite3_column_int64(IntPtr stmt, int col);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_column_type")]
    public static extern int sqlite3_column_type(IntPtr stmt, int col);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_column_bytes")]
    public static extern int sqlite3_column_bytes(IntPtr stmt, int col);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_column_blob")]
    public static extern IntPtr sqlite3_column_blob(IntPtr stmt, int col);
}
