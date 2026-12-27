using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ReverieWin.Services;

public sealed class HttpResp
{
    public int Status;
    public byte[] Body = Array.Empty<byte>();
    public Dictionary<string, string> Headers = new(StringComparer.OrdinalIgnoreCase);
    public string? Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;
    public JsonElement Json()
    {
        ExtraParse.Check(Status);
        return ExtraParse.Obj(J.Root(Body));
    }
    public JsonElement WebJson()
    {
        if (Status >= 300 && Status < 400) throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
        return Json();
    }
}

public static class ExtraHttp
{
    private static readonly HttpClient Client;

    static ExtraHttp()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        };
        Client = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        Client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
    }

    public static async Task<HttpResp> SendAsync(string url, Dictionary<string, string>? headers, byte[]? body, CancellationToken ct)
    {
        const int limit = 2 << 20;
        using var req = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, url);
        if (body is not null) req.Content = new ByteArrayContent(body);
        if (headers is not null)
            foreach (var kv in headers)
                if (!req.Headers.TryAddWithoutValidation(kv.Key, kv.Value))
                    req.Content?.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
        HttpResponseMessage resp;
        try { resp = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw ExtraErr.TimedOut; }
        catch (HttpRequestException) { throw ExtraErr.Network; }
        catch (IOException) { throw ExtraErr.Network; }
        using (resp)
        {
            var ms = new MemoryStream();
            if (resp.Content.Headers.ContentLength is { } len && len > limit) throw ExtraErr.Malformed;
            try
            {
                using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                var buf = new byte[16384];
                int n;
                while ((n = await stream.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    if (ms.Length + n > limit) throw ExtraErr.Malformed;
                    ms.Write(buf, 0, n);
                }
            }
            catch (OperationCanceledException) { throw ExtraErr.TimedOut; }
            catch (HttpRequestException) { throw ExtraErr.Network; }
            catch (IOException) { throw ExtraErr.Network; }
            var result = new HttpResp { Status = (int)resp.StatusCode, Body = ms.ToArray() };
            foreach (var h in resp.Headers) result.Headers[h.Key.ToLowerInvariant()] = string.Join(",", h.Value);
            foreach (var h in resp.Content.Headers) result.Headers[h.Key.ToLowerInvariant()] = string.Join(",", h.Value);
            return result;
        }
    }
}

public static class ExtraFetcher
{
    public const double TimeoutSeconds = 15;
    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/147.0.0.0 Safari/537.36";

    private static string Tr(string zh, string en) => AppSettings.Language == "en" ? en : zh;

    public static async Task<QuotaFetchResult> FetchAsync(string provider, ExtraCredential? credential, CancellationToken ct = default)
    {
        if (credential is null) return QuotaFetchResult.Fail(QuotaProblem.ExtraFail(ExtraCredentialProblem.Missing));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        var now = DateTime.Now;
        try
        {
            var requested = (credential.Region ?? "").Trim().ToLowerInvariant();
            if (requested is "global" or "intl" or "international" or "sgp" or "ap-southeast-1")
                return await FetchInner(provider, credential, false, now, deadline.Token).ConfigureAwait(false);
            try
            {
                return await FetchInner(provider, credential, true, now, deadline.Token).ConfigureAwait(false);
            }
            catch (ExtraErr e) when (e.Problem.Kind == "extra" && e.Problem.Extra == ExtraCredentialProblem.Rejected && MayRetryWithKey(provider, credential))
            {
                var keyOnly = Clone(credential);
                keyOnly.WebCookie = "";
                return await FetchInner(provider, keyOnly, false, now, deadline.Token).ConfigureAwait(false);
            }
        }
        catch (ExtraErr e) { return QuotaFetchResult.Fail(e.Problem); }
        catch (OperationCanceledException) { return QuotaFetchResult.Fail(ExtraErr.TimedOut.Problem); }
        catch (Exception) { return QuotaFetchResult.Fail(ExtraErr.Network.Problem); }
    }

    private static ExtraCredential Clone(ExtraCredential c) => new()
    {
        ApiKey = c.ApiKey, WebCookie = c.WebCookie, Region = c.Region, BaseUrl = c.BaseUrl,
        AccessKeyId = c.AccessKeyId, SecretAccessKey = c.SecretAccessKey,
    };

    private static bool MayRetryWithKey(string provider, ExtraCredential credential)
    {
        var entry = ExtraCatalog.Entry(provider);
        var region = (credential.Region ?? "").Trim().ToLowerInvariant();
        return entry is { Input: "regionalKey" } && ExtraParse.HeaderValue(credential.ApiKey) is not null && (region == "" || region == "auto");
    }

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

    private static string PctEncode(string s)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(s))
        {
            var ch = (char)b;
            if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch is '-' or '.' or '_' or '~') sb.Append(ch);
            else sb.Append('%').Append(b.ToString("X2"));
        }
        return sb.ToString();
    }

    private static byte[] FormBody(Dictionary<string, string> form) =>
        Utf8(string.Join("&", form.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + PctEncode(k.Value))));

    private static string CookieValue(string raw, string name)
    {
        foreach (var pair in raw.Split(';'))
        {
            var idx = pair.IndexOf('=');
            if (idx <= 0) continue;
            if (pair[..idx].Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
                return ExtraParse.HeaderValue(pair[(idx + 1)..]) ?? "";
        }
        return "";
    }

    private static string? CookieToken(string raw, string name)
    {
        var v = CookieValue(raw, name);
        if (v.Length > 0) return v;
        return !raw.Contains(';') && !raw.Contains('=') ? ExtraParse.HeaderValue(raw) : null;
    }

    private static Dictionary<string, string> JsonDictHeader(string name, string value)
    {
        var d = new Dictionary<string, string>();
        d[name] = value;
        return d;
    }

    private static Dictionary<string, string> Merge(Dictionary<string, string> a, Dictionary<string, string> b)
    {
        var d = new Dictionary<string, string>(a);
        foreach (var kv in b) d[kv.Key] = kv.Value;
        return d;
    }

    private sealed class Ctx
    {
        public string Provider = "";
        public CancellationToken Token;
        public DateTime Now;
        public string? Key;
        public string? Cookie;
        public Dictionary<string, string>? Bearer;
        public Dictionary<string, string>? Web;
        public ExtraCredential Cred = new();
    }

    private static Task<HttpResp> Request(Ctx c, string url, Dictionary<string, string>? headers = null, byte[]? body = null, double seconds = TimeoutSeconds)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(c.Token);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(0.1, seconds)));
        return ExtraHttp.SendAsync(url, headers, body, cts.Token);
    }

    private static async Task<JsonElement> Json(Ctx c, string url, Dictionary<string, string>? headers = null, byte[]? body = null, double seconds = TimeoutSeconds)
    {
        var resp = await Request(c, url, headers, body, seconds).ConfigureAwait(false);
        return resp.Json();
    }

    private static Dictionary<string, string> Required(Dictionary<string, string>? headers) =>
        headers ?? throw ExtraErr.Cred(ExtraCredentialProblem.Missing);

    private static Dictionary<string, string> BearerHeaders(string token) => new() { ["Authorization"] = "Bearer " + token };

    private static async Task<QuotaFetchResult> FetchInner(string provider, ExtraCredential credential, bool domestic, DateTime now, CancellationToken token)
    {
        var key = ExtraParse.HeaderValue(credential.ApiKey);
        var rawCookie = ExtraParse.HeaderValue(credential.WebCookie);
        string? cookie = null;
        if (rawCookie is not null)
        {
            cookie = rawCookie.StartsWith("cookie:", StringComparison.OrdinalIgnoreCase)
                ? rawCookie[7..].Trim()
                : rawCookie;
            cookie = ExtraParse.HeaderValue(cookie);
        }
        var bearer = key is null ? null : BearerHeaders(key);
        var web = cookie is null ? null : new Dictionary<string, string> { ["Cookie"] = cookie, ["User-Agent"] = UserAgent };
        var c = new Ctx { Provider = provider, Token = token, Now = now, Key = key, Cookie = cookie, Bearer = bearer, Web = web, Cred = credential };

        List<QuotaItem> items;
        switch (provider)
        {
            case "deepseek":
                items = ExtraParse.Deepseek(await Json(c, "https://api.deepseek.com/user/balance", Required(bearer)).ConfigureAwait(false));
                break;
            case "zai":
            {
                var origin = domestic ? "https://open.bigmodel.cn" : "https://api.z.ai";
                var headers = Required(bearer);
                var quota = ExtraParse.Zai(await Json(c, origin + "/api/monitor/usage/quota/limit", headers).ConfigureAwait(false), domestic);
                if (domestic && BearerHeaders(key!).TryGetValue("Authorization", out var authHeader))
                {
                    var balHeaders = new Dictionary<string, string> { ["Authorization"] = authHeader };
                    try { quota.Add(ExtraParse.ZaiBalance(await Json(c, "https://www.bigmodel.cn/api/biz/account/query-customer-account-report", balHeaders, null, 4).ConfigureAwait(false))); }
                    catch (ExtraErr) { }
                }
                items = quota;
                break;
            }
            case "moonshot":
            {
                var origin = domestic ? "https://api.moonshot.cn" : "https://api.moonshot.ai";
                items = ExtraParse.Moonshot(await Json(c, origin + "/v1/users/me/balance", Required(bearer)).ConfigureAwait(false), domestic);
                break;
            }
            case "kimi":
            {
                var domain = domestic ? "kimi.com" : "kimi.ai";
                if (bearer is not null)
                {
                    try
                    {
                        items = ExtraParse.Result(ExtraParse.Kimi(await Json(c, $"https://api.{domain}/coding/v1/usages", bearer).ConfigureAwait(false))).Items ?? new();
                        return QuotaFetchResult.Ok(items, null);
                    }
                    catch (ExtraErr e) when (e.Problem.Kind == "extra" && e.Problem.Extra == ExtraCredentialProblem.Rejected && cookie is not null) { }
                }
                if (cookie is null || CookieToken(cookie, "kimi-auth") is not { } tokenVal)
                    throw ExtraErr.Cred(ExtraCredentialProblem.Missing);
                var origin = "https://www." + domain;
                var headers = new Dictionary<string, string>
                {
                    ["Cookie"] = "kimi-auth=" + tokenVal,
                    ["Authorization"] = "Bearer " + tokenVal,
                    ["Origin"] = origin,
                    ["Referer"] = origin + "/code/console",
                    ["User-Agent"] = UserAgent,
                    ["Connect-Protocol-Version"] = "1",
                    ["x-language"] = domestic ? "zh-CN" : "en-US",
                    ["x-msh-platform"] = "web",
                    ["r-timezone"] = TimeZoneInfo.Local.Id,
                };
                var claims = ExtraParse.Claims(tokenVal);
                foreach (var (header, claim) in new[] { ("x-msh-device-id", "device_id"), ("x-msh-session-id", "ssid"), ("x-traffic-id", "sub") })
                {
                    var v = ExtraParse.HeaderValue(J.Str(J.Get(claims, claim)));
                    if (v is not null) headers[header] = v;
                }
                var body = Utf8("{\"scope\":[\"FEATURE_CODING\"]}");
                items = ExtraParse.Result(ExtraParse.Kimi(await Json(c, origin + "/apiv2/kimi.gateway.billing.v1.BillingService/GetUsages", headers, body).ConfigureAwait(false))).Items ?? new();
                return QuotaFetchResult.Ok(items, null);
            }
            case "minimax":
                items = await MiniMax(c, key, cookie, domestic).ConfigureAwait(false);
                break;
            case "alibaba":
                items = await Alibaba(c, key, web, domestic).ConfigureAwait(false);
                break;
            case "doubao":
            {
                var accessID = ExtraParse.HeaderValue(credential.AccessKeyId);
                if (accessID is null || key is null || accessID.Any(ch => char.IsWhiteSpace(ch) || ch == '/' || ch == ','))
                    throw ExtraErr.Cred(ExtraCredentialProblem.DoubaoAccessKeys);
                var req = DoubaoRequest(accessID, key, now);
                items = ExtraParse.Doubao((await Request(c, req.Url, req.Headers, req.Body).ConfigureAwait(false)).Json());
                break;
            }
            case "mimo":
            {
                var region = domestic ? "cn" : "sgp";
                items = ExtraParse.Mimo(await Json(c, $"https://token-plan-{region}.xiaomimimo.com/v1/platform/token_plan", Required(bearer)).ConfigureAwait(false));
                break;
            }
            case "sub2api":
            {
                var baseUrl = Sub2ApiBase(credential.BaseUrl);
                if (baseUrl is null) throw ExtraErr.Cred(ExtraCredentialProblem.InvalidUrl);
                var headers = Required(bearer);
                var tz = TimeZoneInfo.Local.Id;
                var primary = await Request(c, $"{baseUrl}/usage?days=30&timezone={PctEncode(tz)}", headers).ConfigureAwait(false);
                if (primary.Status == 404)
                {
                    var billing = baseUrl + "/dashboard/billing";
                    var today = now.Date;
                    var end = today.AddDays(1);
                    var start = end.AddMonths(-3);
                    var usageUrl = $"{billing}/usage?start_date={start:yyyy-MM-dd}&end_date={end:yyyy-MM-dd}";
                    var sub = await Json(c, billing + "/subscription", headers).ConfigureAwait(false);
                    var usage = await Json(c, usageUrl, headers).ConfigureAwait(false);
                    items = ExtraParse.OneApi(sub, usage);
                }
                else items = ExtraParse.Sub2Api(primary.Json());
                break;
            }
            case "siliconflow":
                if (web is not null && domestic)
                {
                    var origin = "https://cloud.siliconflow.cn";
                    var billing = origin + "/me/expensebill";
                    var page = await Request(c, billing, Merge(web, new() { ["Accept"] = "text/html" })).ConfigureAwait(false);
                    if (page.Status >= 300 && page.Status < 400 && (page.Header("location") ?? "").StartsWith("https://account.siliconflow.cn/login"))
                        throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
                    ExtraParse.Check(page.Status);
                    var subject = page.Header("x-subject-id");
                    if (subject is null || subject.Length > 128 || !System.Text.RegularExpressions.Regex.IsMatch(subject, "^[A-Za-z0-9_-]{1,128}$"))
                        throw ExtraErr.Malformed;
                    var headers = Merge(web, new() { ["Referer"] = billing, ["x-subject-id"] = subject });
                    var wallet = await Request(c, origin + "/walletd-server/api/v1/subject/profile/peek", headers).ConfigureAwait(false);
                    items = ExtraParse.SiliconFlow(wallet.Json(), wallet.Status, true, true);
                }
                else
                {
                    var tld = domestic ? "cn" : "com";
                    var response = await Request(c, $"https://api.siliconflow.{tld}/v1/user/info", Required(bearer)).ConfigureAwait(false);
                    var root = J.Root(response.Body) ?? default;
                    items = ExtraParse.SiliconFlow(root, response.Status, domestic);
                }
                break;
            case "openrouter":
                items = ExtraParse.OpenRouter(await Json(c, "https://openrouter.ai/api/v1/credits", Required(bearer)).ConfigureAwait(false));
                break;
            case "chatbox":
                if (key is null) throw ExtraErr.Cred(ExtraCredentialProblem.Missing);
                items = ExtraParse.Chatbox(await Json(c, "https://api.chatboxai.app/api/license/detail/realtime",
                    new Dictionary<string, string> { ["Authorization"] = key, ["Cache-Control"] = "no-store" }).ConfigureAwait(false), now);
                break;
            case "tripo":
                items = ExtraParse.Tripo(await Json(c, "https://openapi.tripo3d.ai/v3/account/balance", Required(bearer)).ConfigureAwait(false));
                break;
            case "zenmux":
            {
                var origin = "https://zenmux.ai/api/v1/management";
                var headers = Required(bearer);
                var quotas = ExtraParse.Zenmux(await Json(c, origin + "/subscription/detail", headers).ConfigureAwait(false));
                try
                {
                    quotas.Add(ExtraParse.ZenmuxBalance(await Json(c, origin + "/payg/balance", headers, null, 4).ConfigureAwait(false)));
                    items = quotas;
                }
                catch (ExtraErr) when (quotas.Count > 0) { items = quotas; }
                break;
            }
            case "stepfun":
            {
                if (cookie is null || CookieToken(cookie, "Oasis-Token") is not { } tokenVal) throw ExtraErr.Cred(ExtraCredentialProblem.Missing);
                string webID = CookieValue(cookie, "Oasis-Webid");
                if (webID.Length == 0)
                {
                    var parts = tokenVal.Split("...").Reverse();
                    foreach (var part in parts)
                    {
                        var claims = ExtraParse.Claims(part);
                        var v = ExtraParse.HeaderValue(J.Str(J.Get(claims, "device_id")));
                        if (v is not null) { webID = v; break; }
                    }
                    if (webID.Length == 0) webID = "c8a1002d2c457e758785a9979832217c7c0b884c";
                }
                var headers = new Dictionary<string, string>
                {
                    ["Cookie"] = $"Oasis-Token={tokenVal}; Oasis-Webid={webID}",
                    ["Oasis-Token"] = tokenVal,
                    ["oasis-webid"] = webID,
                    ["oasis-appid"] = "10300",
                    ["oasis-platform"] = "web",
                    ["User-Agent"] = UserAgent,
                };
                items = ExtraParse.Stepfun(await Json(c, "https://platform.stepfun.com/api/step.openapi.devcenter.Dashboard/QueryStepPlanRateLimit", headers, Utf8("{}")).ConfigureAwait(false));
                break;
            }
            case "longcat":
            {
                var origin = "https://longcat.chat";
                var headers = Merge(Required(web), new() { ["Origin"] = origin, ["Referer"] = origin + "/platform/usage" });
                List<QuotaItem>? summaryItems = null;
                try
                {
                    var summary = await Json(c, origin + "/api/pay/quota/metering/token-packs/summary", headers, Utf8("{}"), 4).ConfigureAwait(false);
                    var current = ExtraParse.Longcat(summary);
                    if (current.Count > 0) summaryItems = current;
                }
                catch (ExtraErr) { }
                if (summaryItems is not null) items = summaryItems;
                else items = ExtraParse.Longcat(await Json(c, origin + "/api/lc-platform/v1/tokenUsage", headers).ConfigureAwait(false));
                break;
            }
            case "qwencloud":
                items = await QwenCloud(c, Required(web), now).ConfigureAwait(false);
                break;
            case "traecn":
            {
                var api = "https://api.trae.cn";
                var origin = "https://www.trae.cn";
                var headers = Merge(Required(web), new() { ["Origin"] = origin, ["Referer"] = origin + "/" });
                var exchange = await Request(c, api + "/cloudide/api/v3/common/GetUserToken", headers, Utf8("{}")).ConfigureAwait(false);
                var tokenVal = ExtraParse.TraeToken(exchange.WebJson());
                headers["Authorization"] = "Cloud-IDE-JWT " + tokenVal;
                var usage = await Request(c, api + "/trae/api/v2/pay/user_current_entitlement_list", headers, Utf8("{\"require_usage\":true,\"full_data\":true}")).ConfigureAwait(false);
                items = ExtraParse.Trae(usage.WebJson());
                break;
            }
            case "qoder":
            {
                var origin = domestic ? "https://qoder.com.cn" : "https://qoder.com";
                var headers = Merge(Required(web), new()
                {
                    ["Origin"] = origin, ["Referer"] = origin + "/account/usage", ["Accept"] = "application/json, text/plain, */*",
                    ["Accept-Language"] = "en-US,en;q=0.9", ["X-Requested-With"] = "XMLHttpRequest", ["Bx-V"] = "2.5.35",
                });
                items = ExtraParse.Qoder(await Json(c, origin + "/api/v2/me/usages/big_model_credits", headers).ConfigureAwait(false));
                break;
            }
            case "workbuddy":
            {
                var origin = "https://www.workbuddy.cn";
                var headers = Merge(Required(web), new() { ["Origin"] = origin, ["Referer"] = origin + "/profile/plans-usage" });
                items = ExtraParse.Workbuddy(await Json(c, origin + "/billing/meter/get-user-resource-summary", headers, Utf8("{}")).ConfigureAwait(false));
                break;
            }
            case "manus":
            {
                if (cookie is null || CookieToken(cookie, "session_id") is not { } tokenVal) throw ExtraErr.Cred(ExtraCredentialProblem.Missing);
                var headers = new Dictionary<string, string>
                {
                    ["Authorization"] = "Bearer " + tokenVal, ["Origin"] = "https://manus.im", ["Referer"] = "https://manus.im/",
                    ["Connect-Protocol-Version"] = "1", ["User-Agent"] = UserAgent,
                };
                items = ExtraParse.Manus(await Json(c, "https://api.manus.im/user.v1.UserService/GetAvailableCredits", headers, Utf8("{}")).ConfigureAwait(false));
                break;
            }
            default:
                throw ExtraErr.Malformed;
        }
        try { return ExtraParse.Result(items); }
        catch (ExtraErr) { throw; }
    }

    // ------------------------------------------------------------------ provider helpers

    private static async Task<List<QuotaItem>> MiniMax(Ctx c, string? key, string? cookie, bool domestic)
    {
        var domain = domestic ? "minimaxi.com" : "minimax.io";
        var legacy = "/v1/api/openplatform/coding_plan/remains";
        if (key is not null)
        {
            var headers = new Dictionary<string, string>
            {
                ["Authorization"] = "Bearer " + key, ["Content-Type"] = "application/json", ["MM-API-Source"] = "Reverie",
            };
            var api = "https://api." + domain;
            try
            {
                if (key.StartsWith("sk-api-", StringComparison.Ordinal))
                {
                    var wallet = await Request(c, api + "/account/query_balance", headers).ConfigureAwait(false);
                    return ExtraParse.MiniMaxWallet(wallet.Json(), domestic);
                }
                return await MiniMaxFirstUsage(c, new[] { api + "/v1/token_plan/remains", api + legacy }, headers).ConfigureAwait(false);
            }
            catch (ExtraErr e) when (e.Problem.Kind == "extra" && e.Problem.Extra == ExtraCredentialProblem.Rejected && cookie is not null) { }
        }
        if (cookie is null) throw ExtraErr.Cred(ExtraCredentialProblem.Missing);
        var platform = "https://platform." + domain;
        var web = "https://www." + domain;
        var cnWeb = "https://www.minimax.cn";
        string group = CookieValue(cookie, "minimax_group_id_v2");
        if (group.Length == 0) group = CookieValue(cookie, "group_id");
        var query = group.Length >= 4 && group.All(char.IsDigit) ? "?GroupId=" + group : "";
        var urls = new List<string>();
        if (domestic) urls.Add(cnWeb + "/backend/account/token_plan/remains_percent");
        urls.Add(platform + legacy + query);
        urls.Add(web + legacy + query);
        var origin = domestic ? "https://platform.minimax.cn" : platform;
        var headers2 = new Dictionary<string, string>
        {
            ["Cookie"] = cookie, ["Origin"] = origin, ["Referer"] = origin + "/console/usage",
            ["User-Agent"] = UserAgent, ["X-Requested-With"] = "XMLHttpRequest",
        };
        var token = CookieValue(cookie, "_token");
        if (token.Length > 0) headers2["Authorization"] = "Bearer " + token;
        return await MiniMaxFirstUsage(c, urls, headers2).ConfigureAwait(false);
    }

    private static async Task<List<QuotaItem>> MiniMaxFirstUsage(Ctx c, IEnumerable<string> addresses, Dictionary<string, string> headers)
    {
        ExtraErr? firstError = null;
        bool rejected = false;
        foreach (var address in addresses)
        {
            try
            {
                var response = await Request(c, address, headers, null, 5).ConfigureAwait(false);
                var items = ExtraParse.Minimax(response.Json(), c.Now);
                if (items.Count > 0) return items;
            }
            catch (ExtraErr e)
            {
                if (e.Problem.Kind == "extra" && e.Problem.Extra == ExtraCredentialProblem.Rejected) rejected = true;
                else if (e.Problem.Message == "HTTP 429") throw;
                firstError ??= e;
            }
        }
        if (rejected) throw ExtraErr.Cred(ExtraCredentialProblem.Rejected);
        throw firstError ?? ExtraErr.NoPlan;
    }

    private static async Task<List<QuotaItem>> Alibaba(Ctx c, string? key, Dictionary<string, string>? web, bool domestic)
    {
        var action = "zeldaEasy.broadscope-bailian.codingPlan.queryCodingPlanInstanceInfoV2";
        var region = domestic ? "cn-beijing" : "ap-southeast-1";
        var origin = domestic ? "https://bailian.console.aliyun.com" : "https://modelstudio.console.alibabacloud.com";
        var referer = origin + "/" + region + "/?tab=" + (domestic ? "model" : "coding-plan");
        var commodity = domestic ? "sfm_codingplan_public_cn" : "sfm_codingplan_public_intl";
        var console = domestic ? "https://bailian-cs.console.aliyun.com" : "https://bailian-singapore-cs.alibabacloud.com";
        var baseHeaders = new Dictionary<string, string> { ["Origin"] = origin, ["Referer"] = referer, ["User-Agent"] = UserAgent };
        var query = "commodityCode=" + commodity;
        if (key is not null)
        {
            var headers = Merge(baseHeaders, new() { ["Authorization"] = "Bearer " + key, ["x-api-key"] = key, ["X-DashScope-API-Key"] = key });
            var url = origin + $"/data/api.json?action={action}&product=broadscope-bailian&api=queryCodingPlanInstanceInfoV2&currentRegionId={region}";
            var body = Utf8($"{{\"queryCodingPlanInstanceInfoRequest\":{{{JsonStr("commodityCode")}:{JsonStr(commodity)}}}}}");
            try
            {
                var resp = await Request(c, url, headers, body, web is null ? TimeoutSeconds : 5).ConfigureAwait(false);
                var items = ExtraParse.Alibaba(resp.Json());
                if (items.Count > 0) return items;
            }
            catch (ExtraErr) when (web is not null) { }
            if (web is null) throw ExtraErr.NoPlan;
        }
        if (web is null || !web.TryGetValue("Cookie", out var cookie) || cookie is null) throw ExtraErr.Cred(ExtraCredentialProblem.Missing);
        baseHeaders["Cookie"] = cookie;
        JsonElement? payload = null;
        try
        {
            var info = await Request(c, origin + "/tool/user/info.json", baseHeaders, null, 4).ConfigureAwait(false);
            payload = info.Json();
        }
        catch (ExtraErr) { }
        var sec = J.Str(J.Nested(new[] { "secToken", "sec_token" }, payload)) ?? CookieValue(cookie, "sec_token");
        var token = ExtraParse.Token(sec.Length > 0 ? sec : null);
        var rpc = domestic ? "BroadScopeAspnGateway" : "IntlBroadScopeAspnGateway";
        var site = domestic ? "BAILIAN_ALIYUN" : "MODELSTUDIO_ALIBABACLOUD";
        var url2 = console + $"/data/api.json?action={rpc}&product=sfm_bailian&api={action}&_v=undefined";
        var feTrace = Guid.NewGuid().ToString("N");
        var host = new Uri(origin).Host;
        var cornerstone = $"{{\"feTraceId\":{JsonStr(feTrace)},\"feURL\":{JsonStr(referer + "#/efm/coding_plan")},\"protocol\":\"V2\",\"console\":\"ONE_CONSOLE\",\"productCode\":\"p_efm\",\"domain\":{JsonStr(host)},\"consoleSite\":{JsonStr(site)},\"userNickName\":\"\",\"userPrincipalName\":\"\",\"xsp_lang\":\"en-US\"}}";
        var innerQuery = $"{{\"commodityCode\":{JsonStr(commodity)},\"onlyLatestOne\":true}}";
        var body2 = $"{{\"Api\":{JsonStr(action)},\"V\":\"1.0\",\"Data\":{{\"queryCodingPlanInstanceInfoRequest\":{innerQuery},\"cornerstoneParam\":{cornerstone}}}}}";
        baseHeaders["X-Requested-With"] = "XMLHttpRequest";
        var csrf = CookieValue(cookie, "XSRF-TOKEN");
        if (csrf.Length == 0) csrf = CookieValue(cookie, "csrf_token");
        if (csrf.Length > 0) { baseHeaders["x-xsrf-token"] = csrf; baseHeaders["x-csrf-token"] = csrf; }
        var form = new Dictionary<string, string> { ["params"] = body2, ["region"] = region, ["sec_token"] = token };
        var h2 = Merge(baseHeaders, new() { ["Content-Type"] = "application/x-www-form-urlencoded" });
        var resp2 = await Request(c, url2, h2, FormBody(form)).ConfigureAwait(false);
        return ExtraParse.Alibaba(resp2.Json());
    }

    private static string JsonStr(string s) => JsonSerializer.Serialize(s);

    private static async Task<List<QuotaItem>> QwenCloud(Ctx c, Dictionary<string, string> web, DateTime now)
    {
        var origin = "https://home.qwencloud.com";
        var headers = Merge(web, new() { ["Referer"] = origin + "/analytics/token-plan/team", ["Origin"] = origin });
        var info = await Request(c, origin + "/tool/user/info.json", headers).ConfigureAwait(false);
        var token = ExtraParse.QwenSession(info.WebJson());
        async Task<JsonElement> Rpc(string product, string action, string region, Dictionary<string, string> parameters)
        {
            var url = origin + $"/data/api.json?product={product}&action={action}";
            var form = new Dictionary<string, string>
            {
                ["product"] = product, ["action"] = action, ["sec_token"] = token, ["region"] = region,
                ["params"] = JsonSerializer.Serialize(parameters),
            };
            if (action == "GetSeatSubscriptionSummary") form["language"] = "zh-CN";
            var resp = await Request(c, url, Merge(headers, new() { ["Content-Type"] = "application/x-www-form-urlencoded" }), FormBody(form)).ConfigureAwait(false);
            return ExtraParse.QwenRpc(resp.WebJson());
        }
        var identity = await Rpc("ea-service", "LoadHumanInfo", "ap-southeast-1", new()).ConfigureAwait(false);
        var pars = new Dictionary<string, string> { ["productCode"] = "sfm_tokenplanteams_dp_intl" };
        var selector = ExtraParse.QwenBillingSelector(identity);
        if (selector is not null) pars["Nbid"] = selector;
        var envelope = await Rpc("BssOpenAPI-V3", "GetSeatSubscriptionSummary", "cn-hangzhou", pars).ConfigureAwait(false);
        return ExtraParse.Qwencloud(envelope, now);
    }

    public static string? Sub2ApiBase(string? value)
    {
        var trimmed = ExtraParse.HeaderValue(value);
        if (trimmed is null) return null;
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) is false) return null;
        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0) return null;
        var host = uri.Host.ToLowerInvariant();
        if (host.Length == 0) return null;
        var scheme = uri.Scheme.ToLowerInvariant();
        bool loopback = host is "localhost" or "127.0.0.1" or "::1" or "[::1]";
        if (!(scheme == "https" || (scheme == "http" && loopback))) return null;
        var portPart = uri.IsDefaultPort ? "" : ":" + uri.Port;
        var path = uri.AbsolutePath;
        while (path.EndsWith('/')) path = path[..^1];
        if (path.EndsWith("/v1/usage")) path = path[..^9];
        if (!path.EndsWith("/v1")) path += "/v1";
        return $"{scheme}://{host}{portPart}{path}";
    }

    public sealed record DoubaoReq(string Url, Dictionary<string, string> Headers, byte[] Body);

    public static DoubaoReq DoubaoRequest(string accessId, string secret, DateTime now)
    {
        const string host = "open.volcengineapi.com";
        const string query = "Action=GetCodingPlanUsage&Version=2024-01-01";
        const string type = "application/x-www-form-urlencoded; charset=utf-8";
        const string signedHeaders = "content-type;host;x-content-sha256;x-date";
        const string region = "cn-beijing";
        var timestamp = now.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var day = timestamp[..8];
        static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
        var digest = Hex(SHA256.HashData(Array.Empty<byte>()));
        var canonical = string.Join("\n", "POST", "/", query, "content-type:" + type, "host:" + host,
            "x-content-sha256:" + digest, "x-date:" + timestamp, "", signedHeaders, digest);
        var scope = $"{day}/{region}/ark/request";
        var message = string.Join("\n", "HMAC-SHA256", timestamp, scope, Hex(SHA256.HashData(Utf8(canonical))));
        byte[] signingKey = Utf8(secret);
        foreach (var text in new[] { day, region, "ark", "request" })
            signingKey = HMACSha256(signingKey, Utf8(text));
        var signature = Hex(HMACSha256(signingKey, Utf8(message)));
        var auth = $"HMAC-SHA256 Credential={accessId}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}";
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = type, ["Host"] = host, ["X-Content-Sha256"] = digest, ["X-Date"] = timestamp, ["Authorization"] = auth,
        };
        return new DoubaoReq($"https://{host}/?{query}", headers, Array.Empty<byte>());
    }

    private static byte[] HMACSha256(byte[] key, byte[] data) => HMACSHA256.HashData(key, data);
}
