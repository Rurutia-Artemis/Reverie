using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ReverieWin.Services;

public sealed class ExtraErr : Exception
{
    public QuotaProblem Problem { get; }
    public ExtraErr(QuotaProblem problem) : base(problem.Message) { Problem = problem; }

    public static ExtraErr Cred(ExtraCredentialProblem e) => new(QuotaProblem.ExtraFail(e));
    public static ExtraErr Http(int status) => new(QuotaProblem.Failed("HTTP " + status));
    public static ExtraErr Malformed => new(QuotaProblem.Failed(ProblemTr("服务返回的额度格式无法识别", "Unrecognized usage response")));
    public static ExtraErr TimedOut => new(QuotaProblem.Failed(ProblemTr("读取超时", "Request timed out")));
    public static ExtraErr Network => new(QuotaProblem.Failed(ProblemTr("无法连接服务", "Could not connect to provider")));
    public static ExtraErr NoPlan => new(QuotaProblem.Failed(ProblemTr("没有可读取的套餐额度", "No readable plan quota")));
    public static ExtraErr Kakou(int status) => new(QuotaProblem.Failed(ProblemTr("服务返回的额度格式无法识别", "Unrecognized usage response")));

    private static string ProblemTr(string zh, string en) => AppSettings.Language == "en" ? en : zh;
}

public sealed record ExtraEntry(string Id, string Zh, string En, string Input, bool AcceptsWeb);

public static class ExtraCatalog
{
    public static readonly ExtraEntry[] All =
    {
        new("deepseek", "DeepSeek", "DeepSeek", "key", false),
        new("zai", "智谱 GLM", "Z.ai GLM", "regionalKey", false),
        new("moonshot", "Moonshot", "Moonshot", "regionalKey", false),
        new("kimi", "Kimi Code", "Kimi Code", "regionalKey", true),
        new("minimax", "MiniMax", "MiniMax", "regionalKey", true),
        new("alibaba", "阿里云百炼", "Alibaba Model Studio", "regionalKey", true),
        new("doubao", "火山方舟", "Volcano Ark", "accessKeyPair", false),
        new("mimo", "小米 MiMo", "Xiaomi MiMo", "regionalKey", false),
        new("sub2api", "Sub2API", "Sub2API", "urlAndKey", false),
        new("siliconflow", "硅基流动", "SiliconFlow", "regionalKey", true),
        new("openrouter", "OpenRouter", "OpenRouter", "key", false),
        new("chatbox", "Chatbox AI", "Chatbox AI", "key", false),
        new("tripo", "Tripo 3D", "Tripo 3D", "key", false),
        new("zenmux", "ZenMux", "ZenMux", "key", false),
        new("stepfun", "阶跃星辰", "StepFun", "web", false),
        new("longcat", "美团 LongCat", "LongCat", "web", false),
        new("qwencloud", "Qwen Cloud", "Qwen Cloud", "web", false),
        new("traecn", "Trae 中国版", "Trae CN", "web", false),
        new("qoder", "Qoder", "Qoder", "regionalWeb", false),
        new("workbuddy", "腾讯 WorkBuddy", "WorkBuddy", "web", false),
        new("manus", "Manus", "Manus", "web", false),
    };

    public static string Name(string id) => ExtraCatalog.All.FirstOrDefault(e => e.Id == id) is { } e
        ? (AppSettings.Language == "en" ? e.En : e.Zh)
        : id;

    public static ExtraEntry? Entry(string id) => ExtraCatalog.All.FirstOrDefault(e => e.Id == id);
}

public static class ExtraParse
{
    private const string Credits = "Credits";
    private static string Tr(string zh, string en) => AppSettings.Language == "en" ? en : zh;

    public static void Check(int status)
    {
        if (status == 401 || status == 403) throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
        if (status < 200 || status >= 300) throw ExtraErr.Http(status);
    }

    public static JsonElement Obj(JsonElement? root)
    {
        if (root is not { ValueKind: JsonValueKind.Object } o) throw ExtraErr.Malformed;
        return o;
    }

    public static JsonElement? ObjOrNull(JsonElement? e) => e is { ValueKind: JsonValueKind.Object } o ? o : null;
    private static string? S(JsonElement? e, string key) => J.Str(J.Get(e, key));
    private static double? N(JsonElement? e, string key) => J.Num(J.Get(e, key));
    private static JsonElement? F(JsonElement? e, params string[] keys)
    {
        foreach (var k in keys) { var v = J.Get(e, k); if (v is not null) return v; }
        return null;
    }

    public static string? HeaderValue(string? value)
    {
        var trimmed = value?.Trim() ?? "";
        if (trimmed.Length == 0) return null;
        foreach (var ch in trimmed)
            if (char.IsControl(ch)) return null;
        return trimmed;
    }

    public static string Token(string? value)
    {
        var t = HeaderValue(value);
        if (t is null) throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
        return t;
    }

    public static string Token(JsonElement? value) => Token(J.Str(value));

    public static JsonElement Claims(string token)
    {
        var segs = token.Split('.');
        if (segs.Length < 3) return default;
        var payload = segs[1].Replace('-', '+').Replace('_', '/');
        payload += new string('=', (4 - payload.Length % 4) % 4);
        try
        {
            var bytes = Convert.FromBase64String(payload);
            var root = J.Root(bytes);
            return root is { ValueKind: JsonValueKind.Object } o ? o : default;
        }
        catch { return default; }
    }

    private static DateTime? Date(JsonElement? value)
    {
        if (value is null) return null;
        var secs = J.Num(value);
        if (secs is > 0 and < 10_000_000_000_000)
        {
            var s = secs >= 10_000_000_000 ? secs.Value / 1000 : secs.Value;
            return QuotaLimits.FromUnix(s);
        }
        if (value.Value.ValueKind == JsonValueKind.String)
        {
            var str = value.Value.GetString() ?? "";
            if (DateTimeOffset.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
                return QuotaLimits.Reset(dto.LocalDateTime);
            if (str.Length == 19 && str[10] == ' ' && DateTimeOffset.TryParse(str.Replace(' ', 'T') + "Z", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto2))
                return QuotaLimits.Reset(dto2.LocalDateTime);
        }
        return null;
    }

    private static DateTime? MappedReset(double? minutesSinceNow, DateTime now)
    {
        if (minutesSinceNow is null || minutesSinceNow <= 0) return null;
        var seconds = minutesSinceNow.Value > 1_000_000 ? minutesSinceNow.Value / 1000 : minutesSinceNow.Value;
        var date = now.AddSeconds(seconds);
        return QuotaLimits.Reset(date);
    }

    private static QuotaItem Balance(string provider, double amount, string unit, string id = "balance") =>
        QuotaItem.BalanceItem($"{provider}.{id}", provider, Tr("余额", "Balance"), amount, unit);

    private static QuotaItem Window(string provider, string id, double used, double? minutes = null, DateTime? reset = null, string? title = null)
    {
        var w = QuotaLimits.Window(minutes);
        var kind = w is null ? null : QuotaParse.WindowKind(provider, w.Value);
        return QuotaItem.PercentItem(kind?.Id ?? $"{provider}.{id}", provider,
            title ?? kind?.Title ?? Tr("额度", "Quota"), Math.Min(100, Math.Max(0, used)), w, QuotaLimits.Reset(reset));
    }

    private static double Ratio(double used, double total) => total > 0 ? Math.Min(total, Math.Max(0, used)) / total * 100 : 0;

    public static QuotaFetchResult Result(List<QuotaItem> items)
    {
        if (items.Count == 0) throw ExtraErr.NoPlan;
        foreach (var item in items)
        {
            if (item.IsBalance)
            {
                if (!double.IsFinite(item.Amount) || Math.Abs(item.Amount) > 9e15)
                    throw ExtraErr.Malformed;
            }
            else
            {
                if (!double.IsFinite(item.UsedPercent) || (item.WindowMinutes is { } w && !double.IsFinite(w))) throw ExtraErr.Malformed;
            }
        }
        var seen = new HashSet<string>();
        return QuotaFetchResult.OkNoPlan(items.Where(x => seen.Add(x.Id)).ToList());
    }

    // ------------------------------------------------------------------ parsers (ported from ExtraProviders.swift)

    public static List<QuotaItem> Deepseek(JsonElement root)
    {
        var entries = J.ObjArr(J.Get(root, "balance_infos"));
        if (!J.IsArr(J.Get(root, "balance_infos"))) throw ExtraErr.Malformed;
        var balances = new List<QuotaItem>();
        foreach (var entry in entries)
        {
            var amount = N(entry, "total_balance");
            var unit = S(entry, "currency");
            if (amount is null || unit is not ("CNY" or "USD")) continue;
            balances.Add(Balance("deepseek", amount.Value, unit, unit == "CNY" ? "balance" : "balanceUSD"));
        }
        return balances.OrderBy(b => b.Id, StringComparer.Ordinal).ToList();
    }

    public static List<QuotaItem> Zai(JsonElement root, bool domestic)
    {
        if (domestic && J.Bool(J.Get(root, "success")) == false && N(root, "code") == 500 && S(root, "msg") == "当前用户不存在coding plan") return new();
        if (J.Bool(J.Get(root, "success")) != true || N(root, "code") != 200 || J.Get(root, "data") is not { ValueKind: JsonValueKind.Object } data || J.Get(data, "limits") is not { ValueKind: JsonValueKind.Array })
            throw ExtraErr.Malformed;
        var limits = J.ObjArr(J.Get(data, "limits"));
        var multipliers = new Dictionary<double, double> { [1] = 1440, [3] = 60, [5] = 1, [6] = 10080 };
        var outList = new List<QuotaItem>();
        for (int index = 0; index < limits.Count; index++)
        {
            var limit = limits[index];
            var type = S(limit, "type");
            if (type is not ("CREDIT_LIMIT" or "TOKENS_LIMIT" or "TIME_LIMIT")) continue;
            var percent = N(limit, "percentage");
            if (percent is null) continue;
            double used;
            var total = N(limit, "usage");
            if (total is > 0)
            {
                var current = N(limit, "currentValue");
                double? byRemaining = N(limit, "remaining") is { } rem ? total - rem : null;
                var baseVal = current ?? byRemaining;
                used = baseVal is not null ? Ratio(Math.Max(baseVal.Value, byRemaining ?? baseVal.Value), total.Value) : percent.Value;
            }
            else used = percent.Value;
            double? minutes = null;
            var unit = N(limit, "unit");
            var number = N(limit, "number");
            if (unit is not null && multipliers.TryGetValue(unit.Value, out var mult) && number is not null) minutes = number * mult;
            if (type == "TIME_LIMIT")
                outList.Add(Window("zai", "timeLimit", used, reset: Date(J.Get(limit, "nextResetTime")), title: Tr("额外额度", "Additional quota")));
            else
                outList.Add(Window("zai", $"quota{index}", used, minutes, Date(J.Get(limit, "nextResetTime"))));
        }
        return outList;
    }

    public static QuotaItem ZaiBalance(JsonElement root)
    {
        if (J.Bool(J.Get(root, "success")) != true || J.Get(root, "data") is not { ValueKind: JsonValueKind.Object } data) throw ExtraErr.Malformed;
        var amount = N(data, "availableBalance") ?? N(data, "balance");
        if (amount is null) throw ExtraErr.Malformed;
        return Balance("zai", amount.Value, "CNY");
    }

    public static List<QuotaItem> Moonshot(JsonElement root, bool domestic)
    {
        if (J.Get(root, "data") is not { ValueKind: JsonValueKind.Object } data || N(data, "available_balance") is not { } amount
            || N(root, "code") != 0 || J.Bool(J.Get(root, "status")) != true) throw ExtraErr.Malformed;
        return new() { Balance("moonshot", amount, domestic ? "CNY" : "USD") };
    }

    public static List<QuotaItem> Kimi(JsonElement root)
    {
        if (J.Get(root, "usages") is { ValueKind: JsonValueKind.Object } pools)
        {
            var list = new List<QuotaItem>();
            foreach (var (key, minutes) in new[] { ("limit_5h", 300.0), ("limit_7d", 10080.0), ("limit_month_total", 43200.0) })
            {
                var pool = J.Get(pools, key);
                if (!J.IsObj(pool)) continue;
                var used = N(pool, "used_ratio");
                if (used is null || used < 0) continue;
                list.Add(Window("kimi", key, used.Value * 100, minutes, Date(J.Get(pool, "reset_time"))));
            }
            return list;
        }
        var usagesArr = J.ObjArr(J.Get(root, "usages"));
        JsonElement? scope = usagesArr.FirstOrDefault(u => S(u, "scope") == "FEATURE_CODING");
        if (scope is null || scope.Value.ValueKind != JsonValueKind.Object) scope = root;
        var windows = new List<QuotaItem>();
        foreach (var limit in J.ObjArr(J.Get(scope, "limits")))
        {
            var period = J.Get(limit, "window");
            var detail = J.Get(limit, "detail");
            if (!J.IsObj(period) || detail is null || !J.IsObj(detail)) continue;
            var duration = N(period, "duration");
            var unit = S(period, "timeUnit");
            if (duration is null || unit is null) continue;
            double mult;
            switch (unit)
            {
                case "TIME_UNIT_MINUTE": mult = 1; break;
                case "TIME_UNIT_HOUR": mult = 60; break;
                case "TIME_UNIT_DAY": mult = 1440; break;
                default: continue;
            }
            var item = KimiCounter(detail.Value, duration.Value * mult);
            if (item is not null) windows.Add(item);
        }
        var weekly = ObjOrNull(F(scope, "detail", "usage"));
        if (weekly is not null)
        {
            var item = KimiCounter(weekly.Value, 10080);
            if (item is not null) windows.Add(item);
        }
        return windows;
    }

    private static QuotaItem? KimiCounter(JsonElement detail, double minutes)
    {
        var total = N(detail, "limit");
        if (total is not > 0) return null;
        var used = N(detail, "used") ?? (N(detail, "remaining") is { } rem ? total - rem : null);
        if (used is null) return null;
        var reset = F(detail, "resetTime", "resetAt", "reset_time", "reset_at");
        return Window("kimi", "quota", Ratio(used.Value, total.Value), minutes, Date(reset));
    }

    private static void CheckMiniMax(JsonElement root)
    {
        var envelope = ObjOrNull(F(root, "base_resp", "baseResp"));
        var status = N(envelope, "status_code");
        if (status is null || status == 0) return;
        if (status is 1004 or 2049 or 401 or 403) throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
        if (status is 1002 or 1013) throw ExtraErr.Http(429);
        throw ExtraErr.Malformed;
    }

    private static double? PercentField(JsonElement model, string field)
    {
        var value = J.Get(model, field);
        if (value is { ValueKind: JsonValueKind.String } s && s.GetString()!.EndsWith('%'))
            return J.Num(s.GetString()!.TrimEnd('%'));
        return J.Num(value);
    }

    public static List<QuotaItem> Minimax(JsonElement root, DateTime now)
    {
        CheckMiniMax(root);
        var payload = ObjOrNull(J.Get(root, "data")) ?? root;
        var models = J.ObjArr(F(payload, "model_remains", "modelRemains"));
        var textModels = models.Where(m =>
        {
            var name = (S(m, "model_name") ?? "").ToLowerInvariant();
            return name.StartsWith("minimax-m") || name.Contains("text") || name.Contains("abab");
        }).ToList();
        var pick = textModels.Count == 0 ? models.Take(1).ToList() : textModels;
        var items = new List<QuotaItem>();
        foreach (var model in pick)
        {
            foreach (var (prefix, minutes, end, remains) in new[]
                     {
                         ("current_interval_", 300.0, "end_time", "remains_time"),
                         ("current_weekly_", 10080.0, "weekly_end_time", "weekly_remains_time"),
                     })
            {
                var total = N(model, prefix + "total_count");
                double? reported = PercentField(model, prefix + "remaining_percent") is { } rp ? 100 - rp : null;
                double? percent;
                if (reported is not null) percent = reported;
                else if (PercentField(model, prefix + "used_percent") is { } usedP)
                {
                    var scale = PercentField(model, prefix + "total_percent") ?? 100;
                    percent = scale >= 0 ? Ratio(usedP, scale == 0 ? 100 : scale) : null;
                }
                else if (total is > 0 && N(model, prefix + "usage_count") is { } remaining)
                    percent = Ratio(total.Value - remaining, total.Value);
                else percent = null;
                if (percent is null) continue;
                var reset = Date(J.Get(model, end)) ?? MappedReset(N(model, remains), now);
                items.Add(Window("minimax", "prompts", percent.Value, reset: reset));
            }
        }
        foreach (var key in new[] { "points_balance", "pointsBalance", "point_balance", "credits_balance", "creditsBalance", "credit_balance", "balance" })
        {
            if (N(payload, key) is { } amount) { items.Add(Balance("minimax", amount, Credits)); break; }
        }
        return items;
    }

    public static List<QuotaItem> MiniMaxWallet(JsonElement root, bool domestic)
    {
        CheckMiniMax(root);
        if (N(root, "available_amount") is not { } amount) throw ExtraErr.Malformed;
        return new() { Balance("minimax", amount, domestic ? "CNY" : "USD") };
    }

    public static List<QuotaItem> Alibaba(JsonElement root)
    {
        var code = J.Str(J.Nested(new[] { "code", "Code" }, root));
        if (code is "InvalidLogin" or "NotLogin" or "InvalidApiKey" or "InvalidAccessKeyId" or "Unauthorized")
            throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
        var quota = ObjOrNull(J.Nested(new[] { "codingPlanQuotaInfo", "coding_plan_quota_info" }, root)) ?? root;
        var outList = new List<QuotaItem>();
        foreach (var (prefixes, minutes) in new[]
                 {
                     (new[] { "per5Hour", "perFiveHour" }, 300.0),
                     (new[] { "perWeek" }, 10080.0),
                     (new[] { "perBillMonth", "perMonth" }, 43200.0),
                 })
        {
            JsonElement? Search(string suffix) => J.Nested(prefixes.Select(p => p + suffix).ToArray(), quota);
            var used = J.Num(Search("UsedQuota"));
            var total = J.Num(Search("TotalQuota"));
            if (used is null || total is null || total <= 0) continue;
            outList.Add(Window("alibaba", "quota", Ratio(used.Value, total.Value), minutes, Date(Search("QuotaNextRefreshTime"))));
        }
        return outList;
    }

    public static List<QuotaItem> Doubao(JsonElement root)
    {
        var response = ObjOrNull(J.Get(root, "ResponseMetadata"));
        var error = ObjOrNull(J.Get(response, "Error"));
        if (J.IsObj(error))
        {
            var code = (S(error, "Code") ?? "").ToLowerInvariant();
            if (new[] { "accessdenied", "invalidaccesskey", "signaturedoesnotmatch", "unauthorized" }.Any(code.StartsWith))
                throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
            throw ExtraErr.Malformed;
        }
        var result = ObjOrNull(J.Get(root, "Result"));
        if (result is null) throw ExtraErr.Malformed;
        var windows = J.Get(result, "QuotaUsage");
        if (!J.IsArr(windows)) throw ExtraErr.Malformed;
        var minutesMap = new Dictionary<string, double>
        {
            ["session"] = 300, ["5-hour"] = 300, ["five_hour"] = 300, ["5h"] = 300,
            ["week"] = 10080, ["weekly"] = 10080, ["monthly"] = 43200, ["month"] = 43200,
        };
        var outList = new List<QuotaItem>();
        foreach (var quota in J.ObjArr(windows))
        {
            var level = (S(quota, "Level") ?? "").ToLowerInvariant();
            var used = N(quota, "Percent");
            if (used is null || !minutesMap.TryGetValue(level, out var minutes)) continue;
            outList.Add(Window("doubao", "quota", used.Value, minutes, Date(J.Get(quota, "ResetTimestamp"))));
        }
        return outList;
    }

    public static List<QuotaItem> Mimo(JsonElement root)
    {
        if (S(root, "object") != "token_plan" || J.Get(root, "quota") is not { ValueKind: JsonValueKind.Object } quota) throw ExtraErr.Malformed;
        var total = N(quota, "total_credits");
        var used = N(quota, "used_credits");
        if (total is null or < 0 || used is null or < 0) throw ExtraErr.Malformed;
        var remaining = Math.Max(0, total.Value - used.Value);
        var reported = N(quota, "remaining_credits");
        if (reported is not null && reported != remaining) throw ExtraErr.Malformed;
        var items = new List<QuotaItem> { Balance("mimo", remaining, Credits) };
        if (total > 0)
        {
            var period = ObjOrNull(J.Get(root, "period"));
            var end = Date(J.Get(period, "end_at"));
            var start = Date(J.Get(period, "start_at"));
            double? minutes = start is not null && end is not null ? (end.Value - start.Value).TotalMinutes : null;
            items.Insert(0, Window("mimo", "quota", Ratio(used.Value, total.Value), minutes, end));
        }
        return items;
    }

    public static List<QuotaItem> Sub2Api(JsonElement root)
    {
        if (J.Bool(J.Get(root, "isValid")) == false) throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
        var quota = ObjOrNull(J.Get(root, "quota"));
        var unit = (J.Str(J.Get(root, "unit")) ?? (quota is null ? null : J.Str(J.Get(quota, "unit"))) ?? "USD").ToUpperInvariant();
        var currency = unit is "USD" or "CNY" or "EUR" or "JPY" ? unit : Tr("额度", "Quota");
        var items = new List<QuotaItem>();
        var amount = J.Num(J.Get(root, "balance"), J.Get(root, "remaining"), quota is null ? null : J.Get(quota, "remaining"));
        if (amount is not null) items.Add(Balance("sub2api", amount.Value, currency));
        if (J.Get(root, "subscription") is { ValueKind: JsonValueKind.Object } sub)
        {
            foreach (var (key, minutes) in new[] { ("daily", 1440.0), ("weekly", 10080.0), ("monthly", 43200.0) })
            {
                var limit = J.Num(J.Get(sub, key + "_limit_usd"));
                if (limit is not > 0) continue;
                var used = J.Num(J.Get(sub, key + "_usage_usd")) ?? 0;
                items.Add(Window("sub2api", key, Ratio(used, limit.Value), minutes));
            }
        }
        else if (quota is not null)
        {
            var used = J.Num(J.Get(quota, "used"));
            var limit = J.Num(J.Get(quota, "limit"));
            if (used is not null && limit is > 0) items.Add(Window("sub2api", "quota", Ratio(used.Value, limit.Value)));
        }
        foreach (var limit in J.ObjArr(J.Get(root, "rate_limits")))
        {
            var period = J.Str(J.Get(limit, "window"));
            double? minutes = period switch { "5h" => 300, "1d" => 1440, "7d" => 10080, _ => null };
            var used = J.Num(J.Get(limit, "used"));
            var total = J.Num(J.Get(limit, "limit"));
            if (minutes is null || used is null || total is not > 0) continue;
            items.Add(Window("sub2api", "rateLimit", Ratio(used.Value, total.Value), minutes, Date(J.Get(limit, "reset_at"))));
        }
        return items;
    }

    public static List<QuotaItem> OneApi(JsonElement subscription, JsonElement usage)
    {
        var limit = N(subscription, "hard_limit_usd");
        var cents = N(usage, "total_usage");
        if (limit is null or < 0 || cents is null or < 0) throw ExtraErr.Malformed;
        if (limit >= 100_000_000) throw ExtraErr.NoPlan;
        return new() { Balance("sub2api", Math.Max(0, limit.Value - cents.Value / 100), Tr("额度", "Quota")) };
    }

    public static List<QuotaItem> SiliconFlow(JsonElement root, int status, bool domestic, bool web = false)
    {
        var code = N(root, "code");
        if (domestic && !web && (status == 410 || code == 20092)) throw ExtraErr.Cred(ExtraCredentialProblem.SiliconFlowRetired);
        Check(status);
        if (code == 30014) throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
        if (code != 20000 || J.Get(root, "data") is not { ValueKind: JsonValueKind.Object } data) throw ExtraErr.Malformed;
        if (web)
        {
            var financial = ObjOrNull(J.Get(data, "financialInfo"));
            var digits = S(financial, "balance");
            if (digits is null || digits.Length > 30 || !System.Text.RegularExpressions.Regex.IsMatch(digits, "^-?\\d{1,30}$"))
                throw ExtraErr.Malformed;
            var amount = J.Num(digits) ?? throw ExtraErr.Malformed;
            return new() { Balance("siliconflow", amount / 1e12, "CNY") };
        }
        if (J.Bool(J.Get(root, "status")) != true || N(data, "totalBalance") is not { } balance) throw ExtraErr.Malformed;
        return new() { Balance("siliconflow", balance, domestic ? "CNY" : "USD") };
    }

    public static List<QuotaItem> OpenRouter(JsonElement root)
    {
        if (J.Get(root, "data") is not { ValueKind: JsonValueKind.Object } data) throw ExtraErr.Malformed;
        var total = N(data, "total_credits");
        var used = N(data, "total_usage");
        if (total is null || used is null) throw ExtraErr.Malformed;
        return new() { Balance("openrouter", Math.Max(0, total.Value - used.Value), "USD") };
    }

    public static List<QuotaItem> Chatbox(JsonElement root, DateTime now)
    {
        if (J.Get(root, "data") is not { ValueKind: JsonValueKind.Object } data) throw ExtraErr.Malformed;
        var plan = J.ObjArr(J.Get(data, "unified_token_usage_details")).FirstOrDefault(p => S(p, "type") == "plan");
        var expiry = Date(F(data, "token_expire_time", "expires_at"));
        var status = S(data, "status") ?? "active";
        var active = status == "active" && (expiry is null || expiry > now);
        var used = J.Num(plan.ValueKind == JsonValueKind.Object ? J.Get(plan, "token_usage") : null, J.Get(data, "unified_token_usage"));
        var total = J.Num(plan.ValueKind == JsonValueKind.Object ? J.Get(plan, "token_limit") : null, J.Get(data, "unified_token_limit"));
        var items = new List<QuotaItem>();
        if (active && total is not null && used is not null && total > 0)
            items.Add(Window("chatbox", "quota", Ratio(used.Value, total.Value), reset: Date(J.Get(data, "token_next_refresh_time"))));
        var rewards = ObjOrNull(J.Get(data, "aggregated_reward_details"));
        var rLimit = N(rewards, "token_limit");
        var rUsed = N(rewards, "token_usage");
        if (rLimit is not null && rUsed is not null) items.Add(Balance("chatbox", Math.Max(0, rLimit.Value - rUsed.Value), Credits, "rewards"));
        var eLimit = N(data, "expansion_pack_limit");
        var eUsed = N(data, "expansion_pack_usage");
        if (eLimit is > 0 && eUsed is not null) items.Add(Window("chatbox", "topUp", Ratio(eUsed.Value, eLimit.Value), title: Tr("加购额度", "Top-up credits")));
        return items;
    }

    public static List<QuotaItem> Tripo(JsonElement root)
    {
        if (N(root, "code") != 0 || J.Get(root, "data") is not { ValueKind: JsonValueKind.Object } data || N(data, "balance") is not { } amount || amount < 0)
            throw ExtraErr.Malformed;
        return new() { Balance("tripo", amount, Credits) };
    }

    private static JsonElement ZenmuxPayload(JsonElement root)
    {
        if (J.Bool(J.Get(root, "success")) != true || J.Get(root, "data") is not { ValueKind: JsonValueKind.Object } data) throw ExtraErr.Malformed;
        return data;
    }

    public static List<QuotaItem> Zenmux(JsonElement root)
    {
        var data = ZenmuxPayload(root);
        var items = new List<QuotaItem>();
        foreach (var (key, minutes) in new[] { ("quota_5_hour", 300.0), ("quota_7_day", 10080.0) })
        {
            var quota = ObjOrNull(J.Get(data, key));
            var used = N(quota, "usage_percentage");
            if (used is null) continue;
            items.Add(Window("zenmux", key, used.Value * 100, minutes, Date(J.Get(quota, "resets_at"))));
        }
        return items;
    }

    public static QuotaItem ZenmuxBalance(JsonElement root)
    {
        var data = ZenmuxPayload(root);
        if (N(data, "total_credits") is not { } amount) throw ExtraErr.Malformed;
        return Balance("zenmux", amount, "USD");
    }

    public static List<QuotaItem> Stepfun(JsonElement root)
    {
        if (N(root, "status") != 1)
        {
            var msg = (S(root, "message") ?? S(root, "desc") ?? "").ToLowerInvariant();
            if (N(root, "code") is 401 or 403 || msg.Contains("auth failed")) throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
            throw ExtraErr.Malformed;
        }
        var rows = new List<QuotaItem>();
        foreach (var (key, minutes) in new[] { ("five_hour", 300.0), ("weekly", 10080.0) })
        {
            var left = N(root, key + "_usage_left_rate");
            if (left is null) continue;
            rows.Add(Window("stepfun", key, (1 - left.Value) * 100, minutes, Date(J.Get(root, key + "_usage_reset_time"))));
        }
        var hasLiveWindow = Date(J.Get(root, "five_hour_usage_reset_time")) is not null || Date(J.Get(root, "weekly_usage_reset_time")) is not null;
        if (!hasLiveWindow && J.Get(root, "plan_credit_rate_limit") is { ValueKind: JsonValueKind.Object } credit)
        {
            var totals = new List<(double Total, double Remain)>();
            foreach (var row in J.ObjArr(J.Get(credit, "credit_buckets")))
            {
                var total = N(row, "credit_total");
                var remain = N(row, "credit_residual");
                if (total is > 0 && remain is not null) totals.Add((total.Value, remain.Value));
            }
            var totalSum = totals.Sum(t => t.Total);
            var remainSum = totals.Sum(t => t.Remain);
            double? used = totalSum > 0
                ? Ratio(totalSum - remainSum, totalSum)
                : J.Num(J.Get(credit, "subscription_credit_left_rate"), J.Get(credit, "topup_credit_left_rate")) is { } r ? (1 - r) * 100 : null;
            if (used is null) return new();
            return new() { Window("stepfun", "credits", used.Value, reset: Date(J.Get(credit, "subscription_credit_reset_time"))) };
        }
        return rows;
    }

    public static List<QuotaItem> Longcat(JsonElement root)
    {
        var code = N(root, "code");
        if (code is not null)
        {
            if (code is 401 or 403) throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
            if (code is not 0 and not 200) throw ExtraErr.Malformed;
        }
        var data = ObjOrNull(J.Get(root, "data")) ?? root;
        var usage = ObjOrNull(J.Get(data, "usage")) ?? data;
        if (J.Get(data, "currentLot") is { ValueKind: JsonValueKind.Object } lot && (S(lot, "status") ?? "").ToUpperInvariant() == "ACTIVE"
            && N(lot, "totalToken") is { } lotTotal && lotTotal > 0)
            return new() { Window("longcat", "quota", Ratio(N(lot, "consumedToken") ?? 0, lotTotal)) };
        var total = N(usage, "totalToken");
        var used = N(usage, "usedToken") ?? (N(usage, "availableToken") is { } avail && total is not null ? total - avail : null);
        if (total is null or < 0 || used is null) throw ExtraErr.Malformed;
        return new() { Window("longcat", "quota", Ratio(used.Value, total.Value)) };
    }

    public static string QwenSession(JsonElement root)
    {
        return Token(J.Get(ObjOrNull(J.Get(root, "data")), "secToken"));
    }

    public static JsonElement QwenRpc(JsonElement root)
    {
        if (J.Bool(J.Get(root, "isLogin")) == false) throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
        if (!(J.Bool(J.Get(root, "successResponse")) == true || N(root, "code") == 200)) throw ExtraErr.Malformed;
        if (J.Get(root, "data") is not { ValueKind: JsonValueKind.Object } result || J.Bool(J.Get(result, "Success")) == false) throw ExtraErr.Malformed;
        return result;
    }

    public static string? QwenBillingSelector(JsonElement response)
    {
        var data = ObjOrNull(J.Get(response, "Data"));
        var seller = ObjOrNull(J.Get(data, "SellerInfoDto"));
        return HeaderValue(S(seller, "Nbid"));
    }

    public static List<QuotaItem> Qwencloud(JsonElement envelope, DateTime now)
    {
        var noPlan = true;
        if (J.Get(envelope, "Data") is { ValueKind: JsonValueKind.Object } response && S(response, "ProductCode") == "sfm_tokenplanteams_dp_intl")
        {
            var start = Date(J.Get(response, "StartTime"));
            var end = Date(J.Get(response, "EndTime"));
            var groups = J.ObjArr(J.Get(response, "SubscriptionGroupList"));
            if (start is not null && end is not null && now >= start && now < end && groups.Count == 1)
            {
                var equities = J.ObjArr(J.Get(groups[0], "EquityList"));
                var credits = equities.Where(e => S(e, "EquityCode") == "credit_value").ToList();
                if (credits.Count == 1 && N(credits[0], "TotalValue") is { } total && N(credits[0], "SurplusValue") is { } remaining
                    && total > 0 && remaining >= 0 && remaining <= total)
                {
                    noPlan = false;
                    return new()
                    {
                        Window("qwencloud", "quota", Ratio(total - remaining, total), reset: end),
                        Balance("qwencloud", remaining, Credits),
                    };
                }
                throw ExtraErr.Malformed;
            }
        }
        if (noPlan) throw ExtraErr.NoPlan;
        throw ExtraErr.Malformed;
    }

    public static string TraeToken(JsonElement root)
    {
        return Token(J.Get(ObjOrNull(J.Get(root, "Result")), "Token"));
    }

    public static List<QuotaItem> Trae(JsonElement root)
    {
        if (N(root, "code") == 1001) throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
        if (J.Bool(J.Get(root, "is_credits_billing")) != true || J.Get(root, "usage_summary") is not { ValueKind: JsonValueKind.Object } usage
            || N(usage, "total_amount") is not { } total || N(usage, "consumed_amount") is not { } used || total < 0 || used < 0)
            throw ExtraErr.Malformed;
        return new()
        {
            Window("traecn", "quota", Ratio(used, total)),
            Balance("traecn", Math.Max(0, total - used), Credits),
        };
    }

    public static List<QuotaItem> Qoder(JsonElement root)
    {
        var total = ObjOrNull(F(root, "totalQuota", "total_quota")) ?? throw ExtraErr.Malformed;
        var baseSummary = ObjOrNull(F(total, "quotaSummary", "quota_summary")) ?? throw ExtraErr.Malformed;
        var shared = ObjOrNull(F(root, "sharedQuota", "shared_quota"));
        var pools = new List<JsonElement> { baseSummary };
        var sharedSummary = ObjOrNull(F(shared, "quotaSummary", "quota_summary"));
        if (sharedSummary is not null) pools.Add(sharedSummary.Value);
        double used = 0, limit = 0, remaining = 0;
        foreach (var pool in pools)
        {
            var u = J.Num(F(pool, "usedValue", "used_value"));
            var l = J.Num(F(pool, "limitValue", "limit_value"));
            if (u is null || l is null) throw ExtraErr.Malformed;
            used += u.Value;
            limit += l.Value;
            remaining += J.Num(F(pool, "remainingValue", "remaining_value")) ?? Math.Max(0, l.Value - u.Value);
        }
        var provided = J.Num(F(baseSummary, "usagePercentage", "usage_percentage"));
        var percent = pools.Count == 1 ? (provided ?? Ratio(used, limit)) : Ratio(used, limit);
        return new()
        {
            Window("qoder", "quota", percent, reset: Date(F(root, "nextResetAt", "next_reset_at"))),
            Balance("qoder", remaining, Credits),
        };
    }

    public static List<QuotaItem> Workbuddy(JsonElement root)
    {
        if (N(root, "code") != 0 || J.Get(root, "data") is not { ValueKind: JsonValueKind.Object } data) throw ExtraErr.Malformed;
        var packages = J.ObjArr(J.Get(data, "Packages"));
        if (!J.IsArr(J.Get(data, "Packages"))) throw ExtraErr.Malformed;
        var creditPackages = packages.Where(p => S(p, "CapacityUnit") == "credits").ToList();
        var totals = new List<(double Total, double Remain)>();
        foreach (var row in creditPackages)
        {
            var total = N(row, "CycleTotalCapacity");
            var remain = N(row, "CycleRemainCapacity");
            if (total is null or < 0 || remain is null or < 0) continue;
            totals.Add((total.Value, remain.Value));
        }
        if (totals.Count != creditPackages.Count || totals.Count == 0) throw ExtraErr.NoPlan;
        var totalSum = totals.Sum(t => t.Total);
        var remainSum = totals.Sum(t => t.Remain);
        return new()
        {
            Window("workbuddy", "quota", Ratio(totalSum - remainSum, totalSum)),
            Balance("workbuddy", remainSum, Credits),
        };
    }

    public static List<QuotaItem> Manus(JsonElement root)
    {
        var inner = ObjOrNull(F(root, "data", "result", "response", "availableCredits"));
        var data = inner is not null ? inner.Value : root;
        var fields = new[] { "totalCredits", "freeCredits", "periodicCredits", "addonCredits", "refreshCredits", "maxRefreshCredits", "proMonthlyCredits", "eventCredits" };
        if (!fields.Any(f => N(data, f) is not null)) throw ExtraErr.Malformed;
        var items = new List<QuotaItem>();
        if (N(data, "totalCredits") is { } total) items.Add(Balance("manus", total, Credits));
        if (N(data, "proMonthlyCredits") is { } monthly && monthly > 0 && N(data, "periodicCredits") is { } periodic)
            items.Add(Window("manus", "monthly", Ratio(monthly - periodic, monthly), 43200));
        if (N(data, "maxRefreshCredits") is { } max && max > 0 && N(data, "refreshCredits") is { } refresh)
        {
            DateTime? reset = null;
            if (N(data, "nextRefreshTime") is { } refSecs)
                reset = QuotaLimits.Reset(new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(refSecs).ToLocalTime());
            if (reset is null) reset = Date(J.Get(data, "nextRefreshTime"));
            items.Add(Window("manus", "daily", Ratio(max - refresh, max), 1440, reset));
        }
        return items;
    }

    // ------------------------------------------------------------------ signature helpers

    public static (string AccessKeyId, string Secret) HeaderParts(ExtraCredential c)
    {
        var key = HeaderValue(c.ApiKey);
        var id = HeaderValue(c.AccessKeyId);
        return (id ?? "", key ?? "");
    }
}
