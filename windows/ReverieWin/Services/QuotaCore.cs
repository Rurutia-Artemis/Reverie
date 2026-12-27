using System.Globalization;
using System.Text.Json;

namespace ReverieWin.Services;

public enum ExtraCredentialProblem
{
    Missing, Rejected, Keychain, InvalidUrl, SiliconFlowRetired, DoubaoAccessKeys,
}

public sealed class QuotaProblem
{
    public string Kind = "failed"; // cliMissing | notLoggedIn | extra | failed
    public ExtraCredentialProblem Extra;
    public string Message = "";

    public bool NeedsUser => Kind is "cliMissing" or "notLoggedIn" or "extra";

    public static QuotaProblem CliMissing() => new() { Kind = "cliMissing" };
    public static QuotaProblem RegionUnavailable() => new() { Kind = "regionUnavailable" };
    public static QuotaProblem NotLoggedIn() => new() { Kind = "notLoggedIn" };
    public static QuotaProblem ExtraFail(ExtraCredentialProblem e) => new() { Kind = "extra", Extra = e };
    public static QuotaProblem Failed(string message) => new() { Kind = "failed", Message = message };

    public static string ExtraMessage(ExtraCredentialProblem e) => e switch
    {
        ExtraCredentialProblem.Missing => Tr("请在设置的账号页填写凭证", "Enter credentials in Accounts settings"),
        ExtraCredentialProblem.Rejected => Tr("凭证已失效或无权查账，请在设置中检查", "Credentials expired or lack billing access; check Settings"),
        ExtraCredentialProblem.Keychain => Tr("读不到 Reverie 钥匙串凭证", "Could not read credentials"),
        ExtraCredentialProblem.InvalidUrl => Tr("请填 HTTPS 网址，或本机回环 HTTP 网址", "Enter an HTTPS URL or a local loopback HTTP URL"),
        ExtraCredentialProblem.SiliconFlowRetired => Tr("硅基流动国内站已停用密钥查账，请改填网页 Cookie", "SiliconFlow China no longer supports API-key balance queries. Enter a web Cookie instead."),
        ExtraCredentialProblem.DoubaoAccessKeys => Tr("方舟推理密钥不能查套餐，请填火山引擎 AccessKey ID 和 Secret Access Key", "Ark inference keys cannot read plan limits. Enter a Volcengine AccessKey ID and Secret Access Key."),
        _ => "",
    };

    public string ShortText() => Kind switch
    {
        "regionUnavailable" => Tr("当前地区不可查", "Quota unavailable in this region"),
        "cliMissing" => Tr("没找到命令行", "CLI not found"),
        "notLoggedIn" => Tr("命令行未登录", "Not signed in"),
        "extra" => ExtraMessage(Extra),
        _ => Tr("最近没取到数据", "No recent data"),
    };

    public string FullText(string provider)
    {
        var name = QuotaProviders.DisplayName(provider);
        var cli = QuotaProviders.CliExe(provider);
        switch (Kind)
        {
            case "regionUnavailable": return Tr("Google 返回 403，当前地区无法查询该账号的额度。本地用量仍可显示。", "Google returned 403 for quota in this region. Local usage remains available.");
            case "cliMissing":
                return Tr($"没有找到 {name} 命令行（{cli}）", $"{name} command line not found ({cli})");
            case "notLoggedIn":
                var login = cli + (QuotaProviders.LoginArgs(provider) is { Length: > 0 } a ? " " + a : "");
                return Tr($"{name} 命令行没有登录，在终端运行 ", $"{name} is not signed in. Run in Terminal: ") + login;
            case "extra":
                return $"{name} · {ExtraMessage(Extra)}";
            default:
                return Tr($"{name} 额度暂时没取到，稍后自动重试", $"Couldn't read {name} limits; retrying soon");
        }
    }

    public bool Same(QuotaProblem? other) => other is not null && Kind == other.Kind && Extra == other.Extra && Message == other.Message;

    internal QuotaProblem Copy() => (QuotaProblem)MemberwiseClone();

    public static string Tr(string zh, string en) => AppSettings.Language == "en" ? en : zh;
}

public sealed class QuotaItem
{
    public string Id = "", Provider = "", Title = "";
    public bool IsBalance;
    public double UsedPercent;
    public double? WindowMinutes;
    public DateTime? ResetsAt;
    public double Amount;
    public string Unit = "";

    internal QuotaItem Copy() => (QuotaItem)MemberwiseClone();

    public static QuotaItem PercentItem(string id, string provider, string title, double used, double? minutes, DateTime? reset) =>
        new() { Id = id, Provider = provider, Title = title, IsBalance = false, UsedPercent = Math.Clamp(used, 0, 100), WindowMinutes = minutes, ResetsAt = reset };

    public static QuotaItem BalanceItem(string id, string provider, string title, double amount, string unit) =>
        new() { Id = id, Provider = provider, Title = title, IsBalance = true, Amount = amount, Unit = unit };
}

public sealed class QuotaFetchResult
{
    public List<QuotaItem>? Items;
    // An agy response can include a second, shared pool. It is neither Gemini nor Claude Code.
    internal List<QuotaItem>? SharedClaudeItems;
    public string? Plan;
    public bool PlanKnown; // distinguishes "no plan" (itemsWithoutPlan) from "plan not reported"
    public QuotaProblem? Problem;

    public static QuotaFetchResult Ok(List<QuotaItem> items, string? plan) => new() { Items = items, Plan = plan, PlanKnown = true };
    public static QuotaFetchResult OkNoPlan(List<QuotaItem> items) => new() { Items = items, PlanKnown = true };
    public static QuotaFetchResult Fail(QuotaProblem p) => new() { Problem = p };
}

public static class QuotaLimits
{
    private const long FirstReset = 946684800;
    private const long LastReset = 4102444800;
    public const double MaxWindow = 525600;

    public static DateTime? Reset(DateTime? date)
    {
        if (date is not { } d) return null;
        var secs = new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Local)).ToUnixTimeSeconds();
        return secs >= FirstReset && secs <= LastReset ? d : null;
    }

    public static double? Window(double? minutes) => minutes is >= 1 and <= MaxWindow ? minutes : null;

    public static int Minutes(DateTime now, DateTime then) =>
        (int)Math.Clamp((now - then).TotalMinutes, 0, (LastReset - FirstReset) / 60);

    public static DateTime? FromUnix(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < FirstReset || seconds > LastReset) return null;
        return DateTimeOffset.FromUnixTimeSeconds((long)seconds).LocalDateTime;
    }
}

/// <summary>JSON helpers shared by the quota probes and extra-provider parsers.</summary>
public static class J
{
    public static JsonElement? Root(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        }
        catch { return null; }
    }

    public static JsonElement? Root(ReadOnlySpan<byte> utf8)
    {
        try
        {
            using var doc = JsonDocument.Parse(utf8.ToArray());
            return doc.RootElement.Clone();
        }
        catch { return null; }
    }

    public static JsonElement? Get(JsonElement? e, string key) =>
        e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(key, out var v) ? v : null;

    public static JsonElement? Path(JsonElement? e, params string[] keys)
    {
        var cur = e;
        foreach (var k in keys)
        {
            cur = Get(cur, k);
            if (cur is null) return null;
        }
        return cur;
    }

    public static string? Str(JsonElement? e) => e is { ValueKind: JsonValueKind.String } s ? s.GetString() : null;
    public static bool? Bool(JsonElement? e) => e is { } v && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) ? v.GetBoolean() : null;
    public static bool IsObj(JsonElement? e) => e is { ValueKind: JsonValueKind.Object };
    public static bool IsArr(JsonElement? e) => e is { ValueKind: JsonValueKind.Array };

    public static double? Num(JsonElement? e)
    {
        if (e is not { } v) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d)) return d;
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d2) && double.IsFinite(d2)) return d2;
        return null;
    }

    public static double? Num(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;
    }

    public static double? Num(params JsonElement?[] candidates)
    {
        foreach (var c in candidates)
            if (c is not null) return Num(c);
        return null;
    }

    public static List<JsonElement> Arr(JsonElement? e) =>
        e is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray().ToList() : new();

    public static List<JsonElement> ObjArr(JsonElement? e) => Arr(e).Where(x => x.ValueKind == JsonValueKind.Object).ToList();

    public static JsonElement? Nested(string[] keys, JsonElement? e)
    {
        if (e is { } v)
        {
            if (v.ValueKind == JsonValueKind.Object)
            {
                foreach (var key in keys)
                    if (v.TryGetProperty(key, out var found)) return found;
                foreach (var prop in v.EnumerateObject())
                {
                    var hit = Nested(keys, prop.Value);
                    if (hit is not null) return hit;
                }
            }
            else if (v.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in v.EnumerateArray())
                {
                    var hit = Nested(keys, child);
                    if (hit is not null) return hit;
                }
            }
            else if (v.ValueKind == JsonValueKind.String)
            {
                var s = v.GetString() ?? "";
                if (s.Length > 0 && (s[0] == '{' || s[0] == '['))
                {
                    var parsed = Root(s);
                    if (parsed is not null) return Nested(keys, parsed);
                }
            }
        }
        return null;
    }
}

public static class QuotaProviders
{
    public static readonly string[] Cli = { "claude", "codex", "antigravity" };

    public static string CliExe(string p) => p switch { "claude" => "claude", "codex" => "codex", "antigravity" => "agy", _ => "" };
    public static string LoginArgs(string p) => p switch { "claude" => "auth login", "codex" or "antigravity" => "login", _ => "" };

    public static string DisplayName(string p) => p switch
    {
        "dshThird" => DisplayName(AppSettings.DshThird),
        "dsh" => "DeepSeek",
        "coo" => "Coopanion",
        "claude" => "Claude",
        "codex" => "GPT",
        "antigravity" or "gemini" => "Gemini",
        _ => ExtraCatalog.Name(p),
    };
}

/// <summary>Pure parsers for claude / codex / agy responses (ported from QuotaSnapshot.swift).</summary>
public static class QuotaParse
{
    public static QuotaFetchResult Claude(JsonElement? response)
    {
        if (J.Bool(J.Get(response, "rate_limits_available")) != true || J.Get(response, "rate_limits") is not { ValueKind: JsonValueKind.Object } limits)
            return QuotaFetchResult.Fail(QuotaProblem.NotLoggedIn());

        var outList = new List<QuotaItem>();
        void Add(string id, string title, double minutes, JsonElement? window)
        {
            if (!J.IsObj(window)) return;
            var used = Percentage(J.Get(window!, "utilization"));
            if (used is null || outList.Any(x => x.Id == id)) return;
            outList.Add(QuotaItem.PercentItem(id, "claude", title, used.Value, minutes, Date(J.Get(window!, "resets_at"))));
        }

        Add("claude.fiveHour", QuotaProblem.Tr("5 小时", "5 hours"), 300, J.Get(limits, "five_hour"));
        Add("claude.weekly", QuotaProblem.Tr("每周", "Weekly"), 10080, J.Get(limits, "seven_day"));
        foreach (var m in J.ObjArr(J.Get(limits, "model_scoped")))
        {
            var name = (J.Str(J.Get(m, "display_name")) ?? "").Trim();
            if (name.Length == 0) continue;
            Add("claude.row.claude-weekly-scoped-" + Slug(name), name + QuotaProblem.Tr(" 每周", " weekly"), 10080, m);
        }
        Add("claude.row.claude-weekly-scoped-opus", QuotaProblem.Tr("Opus 每周", "Opus weekly"), 10080, J.Get(limits, "seven_day_opus"));
        Add("claude.row.claude-weekly-scoped-sonnet", QuotaProblem.Tr("Sonnet 每周", "Sonnet weekly"), 10080, J.Get(limits, "seven_day_sonnet"));

        return QuotaFetchResult.Ok(outList, PlanName(J.Str(J.Get(response, "subscription_type")), J.Str(J.Get(response, "rate_limit_tier"))));
    }

    public static QuotaFetchResult Codex(JsonElement? result)
    {
        var buckets = new List<(string Id, JsonElement Body)>();
        if (J.Get(result, "rateLimits") is { ValueKind: JsonValueKind.Object } main)
            buckets.Add((J.Str(J.Get(main, "limitId")) ?? "codex", main));
        if (J.Get(result, "rateLimitsByLimitId") is { ValueKind: JsonValueKind.Object } byId)
        {
            foreach (var prop in byId.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                if (buckets.Any(b => b.Id == prop.Name)) continue;
                buckets.Add((prop.Name, prop.Value));
            }
        }
        if (buckets.Count == 0) return QuotaFetchResult.Fail(QuotaProblem.Failed("rateLimits 缺失"));

        var outList = new List<QuotaItem>();
        foreach (var bucket in buckets)
        {
            bool isMain = bucket.Id == "codex";
            foreach (var key in new[] { "primary", "secondary" })
            {
                var w = J.Get(bucket.Body, key);
                var minutes = QuotaLimits.Window(J.Num(J.Get(w, "windowDurationMins")));
                var used = Percentage(J.Get(w, "usedPercent"));
                if (minutes is null || used is null) continue;
                var kind = WindowKind("codex", minutes.Value);
                if (kind is null) continue;
                string id, title;
                if (isMain) { id = kind.Value.Id; title = kind.Value.Title; }
                else
                {
                    var limitName = J.Str(J.Get(bucket.Body, "limitName"));
                    var name = string.IsNullOrEmpty(limitName) ? bucket.Id : limitName;
                    id = $"codex.row.{Slug(bucket.Id)}-{(int)Math.Round(minutes.Value)}";
                    title = $"{name} {kind.Value.Title}";
                }
                if (outList.Any(x => x.Id == id)) continue;
                outList.Add(QuotaItem.PercentItem(id, "codex", title, used.Value, minutes, Date(J.Get(w, "resetsAt"))));
            }
        }

        var credits = J.Get(J.Get(result, "rateLimits"), "credits");
        if (J.Bool(J.Get(credits, "hasCredits")) == true)
        {
            var balance = J.Num(J.Get(credits, "balance"));
            if (balance is not null)
                outList.Add(QuotaItem.BalanceItem("codex.credits", "codex", "Credits", balance.Value, QuotaProblem.Tr("余额", "Balance")));
        }
        var resets = J.Get(result, "rateLimitResetCredits");
        var count = J.Num(J.Get(resets, "availableCount"));
        if (count is > 0)
            outList.Add(QuotaItem.BalanceItem("codex.resets", "codex", QuotaProblem.Tr("重置", "Resets"), count.Value, QuotaProblem.Tr("可用次数", "Available")));

        return QuotaFetchResult.Ok(outList, PlanName(J.Str(J.Get(J.Get(result, "rateLimits"), "planType"))));
    }

    public static QuotaFetchResult Antigravity(JsonElement? response)
    {
        var status = J.Str(J.Get(response, "status")) ?? "";
        if (!status.Equals("SUCCESS", StringComparison.OrdinalIgnoreCase))
            return QuotaFetchResult.Fail(QuotaProblem.Failed($"agy usage 返回 {(status.Length == 0 ? "空" : status)}"));
        var data = J.Get(J.Get(response, "command"), "data") ?? J.Get(response, "data");
        if (J.Get(data, "groups") is not { ValueKind: JsonValueKind.Array } groups)
            return QuotaFetchResult.Fail(QuotaProblem.Failed("agy usage 缺少额度分组"));
        var gemini = new List<QuotaItem>();
        var shared = new List<QuotaItem>();
        foreach (var group in J.ObjArr(groups))
        {
            var name = (J.Str(J.Get(group, "name")) ?? "").ToLowerInvariant();
            // Require the shared model names. A generic third-party bucket alone is ambiguous.
            bool isShared = name.Contains("claude") && name.Contains("gpt");
            bool isGemini = name.Contains("gemini");
            if (isShared && isGemini) continue;
            var provider = isShared ? "claude" : "antigravity";
            var target = isShared ? shared : gemini;
            foreach (var b in J.ObjArr(J.Get(group, "buckets")))
            {
                var id = (J.Str(J.Get(b, "id")) ?? "").ToLowerInvariant();
                bool geminiId = id.StartsWith("gemini", StringComparison.Ordinal);
                if (isShared && geminiId) continue;
                if (!isShared && (!isGemini && !geminiId || id.StartsWith("3p-", StringComparison.Ordinal))) continue;
                var fraction = J.Num(J.Get(b, "remaining_fraction"));
                if (fraction is not (>= 0 and <= 1)) continue;
                var minutes = J.Str(J.Get(b, "window"))?.ToLowerInvariant() switch
                {
                    "5h" => 300, "weekly" => 10080, _ => 0
                };
                if (WindowKind(provider, minutes) is not { } kind || target.Any(x => x.Id == kind.Id)) continue;
                target.Add(QuotaItem.PercentItem(kind.Id, provider, kind.Title, (1 - fraction.Value) * 100,
                    minutes, Date(J.Get(b, "reset_time"))));
            }
        }
        static int ByWindow(QuotaItem a, QuotaItem b) => Nullable.Compare(a.WindowMinutes, b.WindowMinutes);
        if (gemini.Count == 0 && shared.Count == 0)
            return QuotaFetchResult.Fail(QuotaProblem.Failed("agy usage 未返回可识别的额度"));
        gemini.Sort(ByWindow);
        shared.Sort(ByWindow);
        var result = QuotaFetchResult.OkNoPlan(gemini);
        result.SharedClaudeItems = shared;

        var candidates = new List<JsonElement?> { J.Get(response, "plan_tier") };
        foreach (var key in new[] { "plan_tier", "plan", "tier", "user_tier" }) candidates.Add(J.Get(data, key));
        foreach (var candidate in candidates)
        {
            if (candidate is null) continue;
            if (candidate.Value.ValueKind == JsonValueKind.String)
            {
                var plan = AntigravityPlan(candidate.Value.GetString());
                if (plan is not null) { result.Plan = plan; break; }
            }
            if (candidate.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var key in new[] { "name", "tier_display_name", "id" })
                {
                    var plan = AntigravityPlan(J.Str(J.Get(candidate, key)));
                    if (plan is not null) { result.Plan = plan; break; }
                }
                if (result.Plan is not null) break;
            }
        }
        return result;
    }

    public static string? AntigravityPlan(string? raw)
    {
        raw = raw?.Trim();
        if (string.IsNullOrEmpty(raw)) return null;
        var words = raw.ToLowerInvariant().Split(new[] { ' ', '_', '-', '.', '/', ':', ',', ';', '(', ')', '[', ']' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var k in new[] { "ultra", "enterprise", "business", "team", "max", "pro", "plus", "edu", "free" })
            if (words.Contains(k)) return PlanName(k);
        return raw.Length <= 24 ? PlanName(raw) : null;
    }

    public static string? PlanName(string? raw, string? tier = null)
    {
        raw = raw?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(raw)) return null;
        var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["max"] = "Max", ["pro"] = "Pro", ["plus"] = "Plus", ["team"] = "Team", ["enterprise"] = "Enterprise",
            ["business"] = "Business", ["free"] = "Free", ["edu"] = "Edu", ["ultra"] = "Ultra",
        };
        var name = known.TryGetValue(raw, out var k) ? k : char.ToUpperInvariant(raw[0]) + raw[1..];
        var x = TierSuffix(tier);
        if (x is not null)
            return name == "Max" && x == "20x" ? "Ultra" : name + " " + x;
        return name;
    }

    public static string? TierSuffix(string? tier)
    {
        if (string.IsNullOrEmpty(tier)) return null;
        var t = tier.Trim().ToLowerInvariant();
        int i = t.Length;
        while (i > 0 && (char.IsDigit(t[i - 1]) || t[i - 1] == 'x')) i--;
        var tail = t[i..];
        if (tail.Length >= 2 && tail.EndsWith('x') && tail[..^1].All(char.IsDigit) && tail[..^1].Length > 0) return tail;
        return null;
    }

    public static (string Id, string Title)? WindowKind(string provider, double minutes)
    {
        if (QuotaLimits.Window(minutes) is null) return null;
        if (minutes >= 240 && minutes <= 360) return ($"{provider}.fiveHour", QuotaProblem.Tr("5 小时", "5 hours"));
        if (minutes >= 9000 && minutes <= 12000) return ($"{provider}.weekly", QuotaProblem.Tr("每周", "Weekly"));
        var rounded = (int)Math.Round(minutes);
        if (rounded <= 0) return null;
        string title;
        if (rounded % 1440 == 0) title = QuotaProblem.Tr($"{rounded / 1440} 天", $"{rounded / 1440} days");
        else if (rounded % 60 == 0) title = QuotaProblem.Tr($"{rounded / 60} 小时", $"{rounded / 60} hours");
        else title = QuotaProblem.Tr($"{rounded} 分钟", $"{rounded} min");
        return ($"{provider}.window.{rounded}", title);
    }

    public static string Slug(string value)
    {
        var sb = new System.Text.StringBuilder();
        bool lastDash = false;
        foreach (var ch in value.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) { sb.Append(ch); lastDash = false; }
            else if (!lastDash) { sb.Append('-'); lastDash = true; }
        }
        return sb.ToString().Trim('-');
    }

    public static double? Finite(JsonElement? value) => J.Num(value);

    public static double? Percentage(JsonElement? value)
    {
        var v = Finite(value);
        return v is null ? null : Math.Min(100, Math.Max(0, v.Value));
    }

    public static DateTime? Date(JsonElement? value)
    {
        if (value is null) return null;
        if (value.Value.ValueKind == JsonValueKind.Number || value.Value.ValueKind == JsonValueKind.String)
        {
            var num = J.Num(value);
            if (num is not null)
            {
                if (num > 0 && num < 10_000_000_000_000)
                {
                    var secs = num >= 10_000_000_000 ? num / 1000.0 : num;
                    return QuotaLimits.FromUnix(secs.Value);
                }
            }
        }
        if (value.Value.ValueKind == JsonValueKind.String)
        {
            var s = value.Value.GetString() ?? "";
            if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
                return QuotaLimits.Reset(dto.LocalDateTime);
            if (s.Length == 19 && s[10] == ' ' && DateTimeOffset.TryParse(s.Replace(' ', 'T') + "Z", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto2))
                return QuotaLimits.Reset(dto2.LocalDateTime);
        }
        return null;
    }
}
