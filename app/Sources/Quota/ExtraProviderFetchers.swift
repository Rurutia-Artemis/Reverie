// reverie:logic
import CryptoKit
import Foundation

private final class ExtraHTTPDelegate: NSObject, URLSessionDataDelegate, @unchecked Sendable {
    static let limit = 2 << 20
    let finished = DispatchSemaphore(value: 0)
    private(set) var result: Result<ExtraProviderFetcher.Response, ExtraAPIError> = .failure(.network)
    private var response: HTTPURLResponse?
    private var bytes = Data()
    private var oversized = false

    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }

    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive response: URLResponse,
                    completionHandler: @escaping (URLSession.ResponseDisposition) -> Void) {
        self.response = response as? HTTPURLResponse
        oversized = response.expectedContentLength > Int64(Self.limit)
        completionHandler(self.response == nil || oversized ? .cancel : .allow)
    }

    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive data: Data) {
        guard !oversized else { return }
        guard data.count <= Self.limit - bytes.count else {
            oversized = true
            bytes = Data()
            dataTask.cancel()
            return
        }
        bytes.append(data)
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        defer { finished.signal() }
        if oversized {
            result = .failure(.malformed)
        } else if let response, error == nil {
            let headers = response.allHeaderFields.reduce(into: [String: String]()) { headers, field in
                if let key = field.key as? String, let value = field.value as? String { headers[key.lowercased()] = value }
            }
            result = .success(.init(status: response.statusCode, body: bytes, headers: headers))
        } else {
            result = .failure((error as? URLError)?.code == .timedOut ? .timedOut : .network)
        }
        bytes = Data()
    }
}

struct ExtraProviderFetcher {
    typealias Parse = ExtraProviderParse

    struct Response {
        let status: Int
        let body: Data
        var headers: [String: String] = [:]

        var json: Parse.JSON {
            get throws { try Parse.check(status); return try Parse.object(body) }
        }

        var webJSON: Parse.JSON {
            get throws {
                if (300..<400).contains(status) { throw ExtraAPIError.credential(.rejected) }
                return try json
            }
        }
    }

    typealias Transport = (URLRequest, DispatchTime) throws -> Response
    static let timeout: TimeInterval = 15

    private static let userAgent = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/147.0.0.0 Safari/537.36"

    private let transport: Transport
    private let now: () -> Date

    init(transport: @escaping Transport = Self.send, now: @escaping () -> Date = Date.init) {
        self.transport = transport
        self.now = now
    }

    func fetch(_ provider: QuotaProvider, credential: ProviderCredential?) -> QuotaFetchResult {
        guard let credential else { return .problem(.extraCredential(.missing)) }
        let deadline = DispatchTime.now() + Self.timeout
        let start = now()
        do {
            if let requested = credential.region?.lowercased().trimmingCharacters(in: .whitespacesAndNewlines),
               ["global", "intl", "international", "sgp", "ap-southeast-1"].contains(requested) {
                return try fetch(provider, credential, domestic: false, now: start, deadline: deadline)
            }
            do {
                return try fetch(provider, credential, domestic: true, now: start, deadline: deadline)
            } catch ExtraAPIError.credential(.rejected) where
                Self.mayRetryWithKey(provider, credential: credential) {
                var keyOnly = credential
                keyOnly.manualCookie = nil
                return try fetch(provider, keyOnly, domestic: false, now: start, deadline: deadline)
            }
        } catch let error as ExtraAPIError {
            return .problem(error.problem)
        } catch {
            // Never surface the URL, transport/domain error, response, request, or credential.
            return .problem(ExtraAPIError.network.problem)
        }
    }

    private static func mayRetryWithKey(_ provider: QuotaProvider, credential: ProviderCredential) -> Bool {
        let region = credential.region?.lowercased().trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return ExtraProviderCatalog.entries[provider]?.input == .regionalKey &&
            ProviderCredential.headerValue(credential.apiKey) != nil && ["", "auto"].contains(region)
    }

    private func fetch(_ provider: QuotaProvider, _ credential: ProviderCredential, domestic: Bool,
                       now: Date, deadline: DispatchTime) throws -> QuotaFetchResult {
        let key = ProviderCredential.headerValue(credential.apiKey)
        let cookie = ProviderCredential.headerValue(credential.manualCookie).map {
            $0.lowercased().hasPrefix("cookie:") ? String($0.dropFirst(7)).trimmingCharacters(in: .whitespaces) : $0
        }.flatMap(ProviderCredential.headerValue)
        let bearer = key.map { ["Authorization": "Bearer \($0)"] }
        let web = cookie.map { ["Cookie": $0, "User-Agent": Self.userAgent] }

        func request(_ address: String, headers: [String: String]? = nil, body: Data? = nil,
                     within seconds: TimeInterval = Self.timeout) throws -> Response {
            guard let url = URL(string: address) else { throw ExtraAPIError.malformed }
            let limit = min(deadline, .now() + seconds)
            return try perform(Self.request(url, headers: headers ?? [:], body: body), deadline: limit)
        }
        func json(_ address: String, headers: [String: String]? = nil, body: Data? = nil,
                  within seconds: TimeInterval = Self.timeout) throws -> Parse.JSON {
            try request(address, headers: headers, body: body, within: seconds).json
        }
        func required(_ headers: [String: String]?) throws -> [String: String] {
            guard let headers else { throw ExtraAPIError.credential(.missing) }
            return headers
        }
        let items: [QuotaItem]
        switch provider {
        case .deepseek:
            items = try Parse.deepseek(json("https://api.deepseek.com/user/balance", headers: required(bearer)))
        case .zai:
            let origin = domestic ? "https://open.bigmodel.cn" : "https://api.z.ai"
            let headers = try required(bearer)
            let quota = try Parse.zai(json(origin + "/api/monitor/usage/quota/limit", headers: headers), domestic: domestic)
            if domestic {
                let endpoint = "https://www.bigmodel.cn/api/biz/account/query-customer-account-report"
                let balance = try? Parse.zaiBalance(json(endpoint, headers: headers, within: 4))
                items = quota + (balance.map { [$0] } ?? [])
            } else { items = quota }
        case .moonshot:
            let origin = domestic ? "https://api.moonshot.cn" : "https://api.moonshot.ai"
            items = try Parse.moonshot(json(origin + "/v1/users/me/balance", headers: required(bearer)), domestic: domestic)
        case .kimi:
            let domain = domestic ? "kimi.com" : "kimi.ai"
            if let bearer {
                do {
                    return try Parse.result(Parse.kimi(json("https://api.\(domain)/coding/v1/usages", headers: bearer)))
                } catch ExtraAPIError.credential(.rejected) where cookie != nil {
                    // A manually supplied web session is an explicit alternative.
                }
            }
            guard let cookie, let token = Self.cookieToken("kimi-auth", from: cookie) else {
                throw ExtraAPIError.credential(.missing)
            }
            let origin = "https://www." + domain
            var headers = ["Cookie": "kimi-auth=" + token, "Authorization": "Bearer " + token,
                           "Origin": origin, "Referer": origin + "/code/console", "User-Agent": Self.userAgent,
                           "Connect-Protocol-Version": "1", "x-language": domestic ? "zh-CN" : "en-US",
                           "x-msh-platform": "web", "r-timezone": TimeZone.current.identifier]
            let claims = Parse.claims(token)
            for (header, claim) in [("x-msh-device-id", "device_id"), ("x-msh-session-id", "ssid"), ("x-traffic-id", "sub")] {
                headers[header] = ProviderCredential.headerValue(claims[claim] as? String)
            }
            items = try Parse.kimi(json(origin + "/apiv2/kimi.gateway.billing.v1.BillingService/GetUsages",
                                        headers: headers, body: Self.jsonBody(["scope": ["FEATURE_CODING"]])))
        case .minimax:
            items = try miniMax(key: key, cookie: cookie, domestic: domestic, now: now, deadline: deadline)
        case .alibaba:
            items = try alibaba(key: key, web: web, domestic: domestic, deadline: deadline)
        case .doubao:
            guard let accessID = ProviderCredential.headerValue(credential.accessKeyID), let key,
                  !accessID.contains(where: { $0.isWhitespace || $0 == "/" || $0 == "," }) else {
                throw ExtraAPIError.credential(.doubaoAccessKeys)
            }
            let signed = Self.doubaoRequest(accessID: accessID, key: key, now: now)
            items = try Parse.doubao(perform(signed, deadline: deadline).json)
        case .mimo:
            let region = domestic ? "cn" : "sgp"
            items = try Parse.mimo(json("https://token-plan-\(region).xiaomimimo.com/v1/platform/token_plan", headers: required(bearer)))
        case .sub2api:
            guard let base = Self.sub2apiBase(credential.baseURL) else { throw ExtraAPIError.credential(.invalidURL) }
            let headers = try required(bearer)
            var url = URLComponents(url: base.appendingPathComponent("usage"), resolvingAgainstBaseURL: false)!
            url.queryItems = [URLQueryItem(name: "days", value: "30"), URLQueryItem(name: "timezone", value: TimeZone.current.identifier)]
            let primary = try request(url.url!.absoluteString, headers: headers)
            if primary.status == 404 {
                let billing = base.appendingPathComponent("dashboard/billing").absoluteString
                let today = Calendar.current.startOfDay(for: now)
                let end = Calendar.current.date(byAdding: .day, value: 1, to: today) ?? now
                let start = Calendar.current.date(byAdding: .month, value: -3, to: end) ?? now
                let formatter = ISO8601DateFormatter()
                formatter.formatOptions = [.withFullDate, .withDashSeparatorInDate]
                formatter.timeZone = .current
                let usage = billing + "/usage?start_date=\(formatter.string(from: start))&end_date=\(formatter.string(from: end))"
                let subscription = try json(billing + "/subscription", headers: headers)
                items = try Parse.oneAPI(subscription, json(usage, headers: headers))
            } else { items = try Parse.sub2api(primary.json) }
        case .siliconflow:
            if let web, domestic {
                let origin = "https://cloud.siliconflow.cn"
                let billing = origin + "/me/expensebill"
                let page = try request(billing, headers: web.merging(["Accept": "text/html"]) { _, new in new })
                if (300..<400).contains(page.status), page.headers["location"]?.hasPrefix("https://account.siliconflow.cn/login") == true {
                    throw ExtraAPIError.credential(.rejected)
                }
                try Parse.check(page.status)
                guard let subject = page.headers["x-subject-id"],
                      subject.range(of: #"^[A-Za-z0-9_-]{1,128}$"#, options: .regularExpression) != nil else {
                    throw ExtraAPIError.malformed
                }
                let headers = web.merging(["Referer": billing, "x-subject-id": subject]) { _, new in new }
                let wallet = try request(origin + "/walletd-server/api/v1/subject/profile/peek", headers: headers)
                items = try Parse.siliconFlow(wallet.json, status: wallet.status, domestic: true, web: true)
            } else {
                let tld = domestic ? "cn" : "com"
                let response = try request("https://api.siliconflow.\(tld)/v1/user/info", headers: required(bearer))
                items = try Parse.siliconFlow((try? Parse.object(response.body)) ?? [:], status: response.status, domestic: domestic)
            }
        case .openrouter:
            items = try Parse.openRouter(json("https://openrouter.ai/api/v1/credits", headers: required(bearer)))
        case .chatbox:
            guard let key else { throw ExtraAPIError.credential(.missing) }
            items = try Parse.chatbox(json("https://api.chatboxai.app/api/license/detail/realtime",
                                           headers: ["Authorization": key, "Cache-Control": "no-store"]), now: now)
        case .tripo:
            items = try Parse.tripo(json("https://openapi.tripo3d.ai/v3/account/balance", headers: required(bearer)))
        case .zenmux:
            let origin = "https://zenmux.ai/api/v1/management"
            let headers = try required(bearer)
            let quotas = try Parse.zenmux(json(origin + "/subscription/detail", headers: headers))
            do {
                items = try quotas + Parse.zenmuxBalance(json(origin + "/payg/balance", headers: headers, within: 4))
            } catch where !quotas.isEmpty { items = quotas }
        case .stepfun:
            guard let cookie, let token = Self.cookieToken("Oasis-Token", from: cookie) else {
                throw ExtraAPIError.credential(.missing)
            }
            let webID = Self.cookieValue("Oasis-Webid", from: cookie)
                ?? token.components(separatedBy: "...").reversed().compactMap {
                    ProviderCredential.headerValue(Parse.claims($0)["device_id"] as? String)
                }.first ?? "c8a1002d2c457e758785a9979832217c7c0b884c"
            let headers = ["Cookie": "Oasis-Token=\(token); Oasis-Webid=\(webID)", "Oasis-Token": token,
                           "oasis-webid": webID, "oasis-appid": "10300", "oasis-platform": "web", "User-Agent": Self.userAgent]
            items = try Parse.stepfun(json("https://platform.stepfun.com/api/step.openapi.devcenter.Dashboard/QueryStepPlanRateLimit",
                                           headers: headers, body: Self.emptyJSON))
        case .longcat:
            let origin = "https://longcat.chat"
            let headers = try required(web).merging(["Origin": origin, "Referer": origin + "/platform/usage"]) { _, new in new }
            let summary = try? json(origin + "/api/pay/quota/metering/token-packs/summary", headers: headers,
                                    body: Self.emptyJSON, within: 4)
            if let summary, let current = try? Parse.longcat(summary), !current.isEmpty { items = current }
            else { items = try Parse.longcat(json(origin + "/api/lc-platform/v1/tokenUsage", headers: headers)) }
        case .qwencloud:
            items = try qwenCloud(web: required(web), now: now, deadline: deadline)
        case .traecn:
            let api = "https://api.trae.cn"
            let origin = "https://www.trae.cn"
            var headers = try required(web).merging(["Origin": origin, "Referer": origin + "/"]) { _, new in new }
            let exchange = try request(api + "/cloudide/api/v3/common/GetUserToken", headers: headers, body: Self.emptyJSON)
            let token = try Parse.traeToken(exchange.webJSON)
            headers["Authorization"] = "Cloud-IDE-JWT " + token
            let usage = try request(api + "/trae/api/v2/pay/user_current_entitlement_list", headers: headers,
                                    body: Self.jsonBody(["require_usage": true, "full_data": true]))
            items = try Parse.trae(usage.webJSON)
        case .qoder:
            let origin = domestic ? "https://qoder.com.cn" : "https://qoder.com"
            let headers = try required(web).merging([
                "Origin": origin, "Referer": origin + "/account/usage", "Accept": "application/json, text/plain, */*",
                "Accept-Language": "en-US,en;q=0.9", "X-Requested-With": "XMLHttpRequest", "Bx-V": "2.5.35"
            ]) { _, new in new }
            items = try Parse.qoder(json(origin + "/api/v2/me/usages/big_model_credits", headers: headers))
        case .workbuddy:
            let origin = "https://www.workbuddy.cn"
            let headers = try required(web).merging(["Origin": origin, "Referer": origin + "/profile/plans-usage"]) { _, new in new }
            items = try Parse.workbuddy(json(origin + "/billing/meter/get-user-resource-summary", headers: headers, body: Self.emptyJSON))
        case .manus:
            guard let cookie, let token = Self.cookieToken("session_id", from: cookie) else { throw ExtraAPIError.credential(.missing) }
            let headers = ["Authorization": "Bearer " + token, "Origin": "https://manus.im", "Referer": "https://manus.im/",
                           "Connect-Protocol-Version": "1", "User-Agent": Self.userAgent]
            items = try Parse.manus(json("https://api.manus.im/user.v1.UserService/GetAvailableCredits", headers: headers, body: Self.emptyJSON))
        case .claude, .codex, .antigravity:
            throw ExtraAPIError.malformed
        }
        return try Parse.result(items)
    }

    private func miniMax(key: String?, cookie: String?, domestic: Bool, now: Date, deadline: DispatchTime) throws -> [QuotaItem] {
        let domain = domestic ? "minimaxi.com" : "minimax.io"
        let legacy = "/v1/api/openplatform/coding_plan/remains"
        if let key {
            let headers = ["Authorization": "Bearer " + key, "Content-Type": "application/json", "MM-API-Source": "Reverie"]
            let api = "https://api." + domain
            do {
                // MiniMax 官方 CLI v1.0.28 将按量密钥送往独立的钱包余额接口。
                if key.hasPrefix("sk-api-") {
                    let wallet = Self.request(URL(string: api + "/account/query_balance")!, headers: headers)
                    return try Parse.miniMaxWallet(perform(wallet, deadline: deadline).json, domestic: domestic)
                }
                return try miniMaxFirstUsage([api + "/v1/token_plan/remains", api + legacy], headers: headers, now: now, deadline: deadline)
            } catch ExtraAPIError.credential(.rejected) where cookie != nil {
            }
        }
        guard let cookie else { throw ExtraAPIError.credential(.missing) }
        let platform = "https://platform." + domain
        let web = "https://www." + domain
        let cnWeb = "https://www.minimax.cn"
        let group = Self.cookieValue("minimax_group_id_v2", from: cookie) ?? Self.cookieValue("group_id", from: cookie)
        let query = group.flatMap { id in
            id.range(of: #"^\d{4,}$"#, options: .regularExpression) != nil ? "?GroupId=" + id : nil
        } ?? ""
        let urls = (domestic ? [cnWeb + "/backend/account/token_plan/remains_percent"] : []) +
            [platform + legacy + query, web + legacy + query]
        let origin = domestic ? "https://platform.minimax.cn" : platform
        var headers = ["Cookie": cookie, "Origin": origin, "Referer": origin + "/console/usage",
                       "User-Agent": Self.userAgent, "X-Requested-With": "XMLHttpRequest"]
        if let token = Self.cookieValue("_token", from: cookie) { headers["Authorization"] = "Bearer " + token }
        return try miniMaxFirstUsage(urls, headers: headers, now: now, deadline: deadline)
    }

    private func miniMaxFirstUsage(_ addresses: [String], headers: [String: String], now: Date, deadline: DispatchTime) throws -> [QuotaItem] {
        var firstError: ExtraAPIError?
        var rejected = false
        for address in addresses {
            let url = URL(string: address)!
            do {
                let response = try perform(Self.request(url, headers: headers), deadline: min(deadline, .now() + 5))
                let items = try Parse.minimax(response.json, now: now)
                if !items.isEmpty { return items }
            } catch let error as ExtraAPIError {
                if case .credential(.rejected) = error { rejected = true }
                else if case .http(429) = error { throw error }
                firstError = firstError ?? error
            }
        }
        if rejected { throw ExtraAPIError.credential(.rejected) }
        throw firstError ?? ExtraAPIError.noPlan
    }

    private func alibaba(key: String?, web: [String: String]?, domestic: Bool, deadline: DispatchTime) throws -> [QuotaItem] {
        let action = "zeldaEasy.broadscope-bailian.codingPlan.queryCodingPlanInstanceInfoV2"
        let region = domestic ? "cn-beijing" : "ap-southeast-1"
        let origin = domestic ? "https://bailian.console.aliyun.com" : "https://modelstudio.console.alibabacloud.com"
        let referer = origin + "/\(region)/?tab=" + (domestic ? "model" : "coding-plan")
        let commodity = domestic ? "sfm_codingplan_public_cn" : "sfm_codingplan_public_intl"
        let console = domestic ? "https://bailian-cs.console.aliyun.com" : "https://bailian-singapore-cs.alibabacloud.com"
        var base = ["Origin": origin, "Referer": referer, "User-Agent": Self.userAgent]
        let params = ["commodityCode": commodity]
        if let key {
            let headers = base.merging(["Authorization": "Bearer " + key, "x-api-key": key, "X-DashScope-API-Key": key]) { _, new in new }
            let url = URL(string: origin + "/data/api.json?action=\(action)&product=broadscope-bailian&api=queryCodingPlanInstanceInfoV2&currentRegionId=\(region)")!
            let request = Self.request(url, headers: headers, body: Self.jsonBody(["queryCodingPlanInstanceInfoRequest": params]))
            do {
                let items = try Parse.alibaba(perform(request, deadline: web == nil ? deadline : min(deadline, .now() + 5)).json)
                if !items.isEmpty { return items }
            } catch let error as ExtraAPIError {
                if web == nil { throw error }
            }
            if web == nil { throw ExtraAPIError.noPlan }
        }
        guard let cookie = web?["Cookie"] else { throw ExtraAPIError.credential(.missing) }
        base["Cookie"] = cookie
        let info = Self.request(URL(string: origin + "/tool/user/info.json")!, headers: base)
        let payload = try? perform(info, deadline: min(deadline, .now() + 4)).json
        let token = try Parse.token(Parse.nested(["secToken", "sec_token"], in: payload) ?? Self.cookieValue("sec_token", from: cookie))
        let rpc = domestic ? "BroadScopeAspnGateway" : "IntlBroadScopeAspnGateway"
        let site = domestic ? "BAILIAN_ALIYUN" : "MODELSTUDIO_ALIBABACLOUD"
        let url = URL(string: console + "/data/api.json?action=\(rpc)&product=sfm_bailian&api=\(action)&_v=undefined")!
        let cornerstone = ["feTraceId": UUID().uuidString.lowercased(), "feURL": referer + "#/efm/coding_plan",
                           "protocol": "V2", "console": "ONE_CONSOLE", "productCode": "p_efm",
                           "domain": URL(string: origin)!.host!, "consoleSite": site, "userNickName": "",
                           "userPrincipalName": "", "xsp_lang": "en-US"]
        let query: Parse.JSON = ["commodityCode": commodity, "onlyLatestOne": true]
        let body: Parse.JSON = ["Api": action, "V": "1.0",
                                "Data": ["queryCodingPlanInstanceInfoRequest": query, "cornerstoneParam": cornerstone]]
        base["X-Requested-With"] = "XMLHttpRequest"
        if let csrf = Self.cookieValue("XSRF-TOKEN", from: cookie) ?? Self.cookieValue("csrf_token", from: cookie) {
            base["x-xsrf-token"] = csrf
            base["x-csrf-token"] = csrf
        }
        let request = Self.formRequest(url, headers: base, form: ["params": Self.jsonText(body), "region": region, "sec_token": token])
        return try Parse.alibaba(perform(request, deadline: deadline).json)
    }

    private func qwenCloud(web: [String: String], now: Date, deadline: DispatchTime) throws -> [QuotaItem] {
        let origin = "https://home.qwencloud.com"
        let headers = web.merging(["Referer": origin + "/analytics/token-plan/team", "Origin": origin]) { _, new in new }
        let info = Self.request(URL(string: origin + "/tool/user/info.json")!, headers: headers)
        let token = try Parse.qwenSession(perform(info, deadline: deadline).webJSON)
        func rpc(_ product: String, _ action: String, _ region: String, _ params: [String: String]) throws -> Parse.JSON {
            let url = URL(string: origin + "/data/api.json?product=\(product)&action=\(action)")!
            var form = ["product": product, "action": action, "sec_token": token, "region": region, "params": Self.jsonText(params)]
            if action == "GetSeatSubscriptionSummary" { form["language"] = "zh-CN" }
            return try Parse.qwenRPC(perform(Self.formRequest(url, headers: headers, form: form), deadline: deadline).webJSON)
        }
        let identity = try rpc("ea-service", "LoadHumanInfo", "ap-southeast-1", [:])
        var params = ["productCode": "sfm_tokenplanteams_dp_intl"]
        if let selector = Parse.qwenBillingSelector(identity) { params["Nbid"] = selector }
        return try Parse.qwencloud(rpc("BssOpenAPI-V3", "GetSeatSubscriptionSummary", "cn-hangzhou", params), now: now)
    }

    static func sub2apiBase(_ value: String?) -> URL? {
        guard let value = ProviderCredential.headerValue(value),
              var url = URLComponents(string: value), let host = url.host?.lowercased(),
              !host.isEmpty, url.user == nil, url.password == nil, url.query == nil, url.fragment == nil else { return nil }
        guard let scheme = url.scheme?.lowercased() else { return nil }
        // An HTTP API key may only travel to the user's own machine.
        let loopback = ["localhost", "127.0.0.1", "::1", "[::1]"].contains(host)
        guard scheme == "https" || (scheme == "http" && loopback) else { return nil }
        url.scheme = scheme
        url.host = host
        if (scheme == "https" && url.port == 443) || (scheme == "http" && url.port == 80) { url.port = nil }
        while url.percentEncodedPath.hasSuffix("/") { url.percentEncodedPath.removeLast() }
        if url.percentEncodedPath.hasSuffix("/v1/usage") { url.percentEncodedPath.removeLast(6) }
        if !url.percentEncodedPath.hasSuffix("/v1") { url.percentEncodedPath += "/v1" }
        return url.url
    }

    private static func cookieValue(_ name: String, from raw: String) -> String? {
        for pair in raw.split(separator: ";") {
            let parts = pair.split(separator: "=", maxSplits: 1)
            if parts.count == 2, parts[0].trimmingCharacters(in: .whitespaces).lowercased() == name.lowercased() {
                return ProviderCredential.headerValue(String(parts[1]))
            }
        }
        return nil
    }

    private static func cookieToken(_ name: String, from raw: String) -> String? {
        cookieValue(name, from: raw) ?? (!raw.contains(";") && !raw.contains("=") ? raw : nil)
    }

    private static let emptyJSON = Data("{}".utf8)
    private static func jsonBody(_ value: Parse.JSON) -> Data {
        (try? JSONSerialization.data(withJSONObject: value, options: [.sortedKeys])) ?? emptyJSON
    }
    private static func jsonText(_ value: Parse.JSON) -> String { String(decoding: jsonBody(value), as: UTF8.self) }

    private static func formRequest(_ url: URL, headers: [String: String], form: [String: String]) -> URLRequest {
        let allowed = CharacterSet(charactersIn: "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~")
        let encoded = form.sorted { $0.key < $1.key }.map { key, value in
            key + "=" + (value.addingPercentEncoding(withAllowedCharacters: allowed) ?? "")
        }.joined(separator: "&")
        return request(url, headers: headers.merging(["Content-Type": "application/x-www-form-urlencoded"]) { _, new in new },
                       body: Data(encoded.utf8))
    }

    private static func request(_ url: URL, headers: [String: String], body: Data? = nil) -> URLRequest {
        var request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: timeout)
        request.httpShouldHandleCookies = false
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        if let body {
            request.httpMethod = "POST"
            request.httpBody = body
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        for (field, value) in headers { request.setValue(value, forHTTPHeaderField: field) }
        return request
    }

    // 参考 CodexBar 的 Volcengine V4 签名。只请求查账接口，不发送会产生用量的推理请求。
    static func doubaoRequest(accessID: String, key: String, now: Date) -> URLRequest {
        let host = "open.volcengineapi.com"
        let query = "Action=GetCodingPlanUsage&Version=2024-01-01"
        let type = "application/x-www-form-urlencoded; charset=utf-8"
        let signedHeaders = "content-type;host;x-content-sha256;x-date"
        let region = "cn-beijing"
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime]
        let timestamp = formatter.string(from: now).replacingOccurrences(of: "-", with: "").replacingOccurrences(of: ":", with: "")
        let day = String(timestamp.prefix(8))
        func hex(_ bytes: some Sequence<UInt8>) -> String { bytes.map { String(format: "%02x", $0) }.joined() }
        let digest = hex(SHA256.hash(data: Data()))
        let canonical = ["POST", "/", query, "content-type:" + type, "host:" + host, "x-content-sha256:" + digest,
                         "x-date:" + timestamp, "", signedHeaders, digest].joined(separator: "\n")
        let scope = [day, region, "ark", "request"].joined(separator: "/")
        let message = ["HMAC-SHA256", timestamp, scope, hex(SHA256.hash(data: Data(canonical.utf8)))].joined(separator: "\n")
        let signingKey = [day, region, "ark", "request"].reduce(Data(key.utf8)) { secret, text in
            Data(HMAC<SHA256>.authenticationCode(for: Data(text.utf8), using: SymmetricKey(data: secret)))
        }
        let signature = hex(HMAC<SHA256>.authenticationCode(for: Data(message.utf8), using: SymmetricKey(data: signingKey)))
        let auth = "HMAC-SHA256 Credential=\(accessID)/\(scope), SignedHeaders=\(signedHeaders), Signature=\(signature)"
        return request(URL(string: "https://\(host)/?\(query)")!, headers: [
            "Content-Type": type, "Host": host, "X-Content-Sha256": digest, "X-Date": timestamp, "Authorization": auth
        ], body: Data())
    }

    private func perform(_ request: URLRequest, deadline: DispatchTime) throws -> Response {
        guard DispatchTime.now() < deadline else { throw ExtraAPIError.timedOut }
        return try transport(request, deadline)
    }

    static func send(_ input: URLRequest, deadline: DispatchTime) throws -> Response {
        try send(input, deadline: deadline, configuration: .ephemeral)
    }

    static func send(_ input: URLRequest, deadline: DispatchTime, configuration: URLSessionConfiguration) throws -> Response {
        let now = DispatchTime.now().uptimeNanoseconds
        guard deadline.uptimeNanoseconds > now else { throw ExtraAPIError.timedOut }
        var request = input
        request.timeoutInterval = min(request.timeoutInterval, TimeInterval(deadline.uptimeNanoseconds - now) / 1e9)
        configuration.httpCookieStorage = nil
        configuration.httpShouldSetCookies = false
        configuration.urlCredentialStorage = nil
        configuration.urlCache = nil
        configuration.timeoutIntervalForResource = timeout
        let delegate = ExtraHTTPDelegate()
        let session = URLSession(configuration: configuration, delegate: delegate, delegateQueue: nil)
        defer { session.finishTasksAndInvalidate() }
        let task = session.dataTask(with: request)
        task.resume()
        guard delegate.finished.wait(timeout: deadline) == .success else {
            task.cancel()
            throw ExtraAPIError.timedOut
        }
        return try delegate.result.get()
    }
}
