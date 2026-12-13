import Foundation

private final class MemoryProviderKeys: ProviderKeyBackend {
    private var values: [String: Data] = [:]
    func data(for providerID: String) throws -> Data? { values[providerID] }
    func save(_ data: Data, for providerID: String) throws { values[providerID] = data }
    func remove(for providerID: String) throws { values[providerID] = nil }
}

private struct StubUsageResponse {
    var path: String
    var json: String
    var status = 200
    var host: String? = nil
    var headers: [String: String] = [:]
}

private func fetchExtra(_ provider: QuotaProvider, _ credential: ProviderCredential,
                        _ replies: [StubUsageResponse], inspect: ((URLRequest, Int) -> Void)? = nil) -> QuotaFetchResult {
    var calls = 0
    let fetcher = ExtraProviderFetcher(transport: { request, deadline in
        expectTrue(calls < replies.count, "unexpected \(provider.rawValue) request")
        let expected = replies[calls]
        expectEqual(request.url?.path, expected.path, "\(provider.rawValue) request path")
        if let host = expected.host { expectEqual(request.url?.host, host, "\(provider.rawValue) host") }
        expectFalse(request.httpShouldHandleCookies, "\(provider.rawValue) only uses explicit cookies")
        expectTrue(deadline <= DispatchTime.now() + 15, "\(provider.rawValue) has a bounded deadline")
        inspect?(request, calls)
        calls += 1
        return ExtraProviderFetcher.Response(status: expected.status, body: Data(expected.json.utf8), headers: expected.headers)
    }, now: { Date(timeIntervalSince1970: 1_800_000_000) })
    let result = fetcher.fetch(provider, credential: credential)
    expectEqual(calls, replies.count, "\(provider.rawValue) request count")
    return result
}

private func items(_ result: QuotaFetchResult, _ provider: QuotaProvider) -> [QuotaItem] {
    if case .items(let items, _) = result {
        expectTrue(items.allSatisfy { $0.provider == provider && $0.id.hasPrefix(provider.rawValue + ".") }, "stable provider ownership")
        return items
    }
    expectTrue(false, "expected quota items for \(provider.rawValue): \(result)")
    return []
}

func runExtraProvidersTests() {
    let key = ProviderCredential(apiKey: "fixture-key-not-real")
    try! verifyStreamedHTTPBounds()
    verifyCredentialEdits()
    try! verifySub2APIEndpointBinding()
    verifyCookieStaysAtSelectedSite()
    let web = ProviderCredential(manualCookie: "session=fixture-cookie-not-real")
    let now = Date(timeIntervalSince1970: 1_800_000_000)
    let catalog = ExtraProviderCatalog.all
    expectEqual(catalog.count, 21, "catalog provider count")
    expectEqual(Set(catalog.map(\.id)), Set(QuotaProvider.allCases).subtracting(QuotaProvider.cliProviders), "catalog covers every non-CLI provider")

    let keys = ProviderKeys(backend: MemoryProviderKeys())
    do {
        let absent = try keys.credential(for: .zai)
        expectEqual(absent, nil, "missing credential")
        let credential = ProviderCredential(apiKey: "fixture", region: "auto", baseURL: "https://fixture.invalid",
                                            manualCookie: "s=fixture", accessKeyID: "fixture-id")
        try keys.save(credential, for: .zai)
        let saved = try keys.credential(for: .zai)
        expectEqual(saved, credential, "Keychain JSON round trip through memory backend")
        try keys.save(key, for: .zai)
        let updated = try keys.credential(for: .zai)
        expectEqual(updated, key, "overwrite removes old secrets")
        let separate = try keys.credential(for: .moonshot)
        expectEqual(separate, nil, "credentials are scoped by provider")
    } catch { expectTrue(false, "memory Keychain should not throw") }

    let deepseek = fetchExtra(.deepseek, key, [
        .init(path: "/user/balance", json: #"{"is_available":true,"balance_infos":[{"currency":"CNY","total_balance":"12.45","granted_balance":"2.00","topped_up_balance":"10.45"},{"currency":"USD","total_balance":"1.20"}]}"#, host: "api.deepseek.com"),
    ]) { request, _ in
        expectEqual(request.value(forHTTPHeaderField: "Authorization"), "Bearer fixture-key-not-real", "DeepSeek bearer auth")
    }
    expectEqual(items(deepseek, .deepseek).map(\.value), [.balance(amount: 12.45, unit: "CNY"), .balance(amount: 1.2, unit: "USD")], "DeepSeek total by currency")
    expectEqual(fetchExtra(.deepseek, key, [.init(path: "/user/balance", json: #"{"error":"fixture-key-not-real"}"#, status: 401)]),
                .problem(.extraCredential(.rejected)), "HTTP 401 becomes credential error without server text")
    let leak = fetchExtra(.deepseek, key, [.init(path: "/user/balance", json: #"{"msg":"fixture-key-not-real"}"#)])
    expectFalse(String(describing: leak).contains("fixture-key-not-real"), "malformed reply never reflects provider text")
    let oversized = fetchExtra(.deepseek, key, [
        .init(path: "/user/balance", json: #"{"balance_infos":[{"currency":"CNY","total_balance":"9e200"}]}"#),
    ])
    expectEqual(oversized, .problem(ExtraAPIError.malformed.problem), "reject a balance the existing card cannot represent")

    let zaiPlan = fetchExtra(.zai, key, [
        .init(path: "/api/monitor/usage/quota/limit", json: #"{"success":true,"code":200,"data":{"limits":[{"type":"TOKENS_LIMIT","unit":3,"number":5,"percentage":19,"usage":100,"currentValue":25,"remaining":75,"nextResetTime":1800000300000},{"type":"CREDIT_LIMIT","unit":6,"number":1,"percentage":50}]}}"#, host: "open.bigmodel.cn"),
        .init(path: "/api/biz/account/query-customer-account-report", json: #"{"success":true,"data":{"availableBalance":"5.25"}}"#, host: "www.bigmodel.cn"),
    ])
    let zaiItems = items(zaiPlan, .zai)
    expectEqual(zaiItems.map(\.id), ["zai.fiveHour", "zai.weekly", "zai.balance"], "GLM coding windows and wallet")
    expectEqual(zaiItems[0].value, .percent(usedPercent: 25, windowMinutes: 300, resetsAt: now.addingTimeInterval(300)), "GLM counts and millisecond reset")
    let zaiPrepaid = fetchExtra(.zai, key, [
        .init(path: "/api/monitor/usage/quota/limit", json: #"{"success":false,"code":500,"msg":"当前用户不存在coding plan"}"#),
        .init(path: "/api/biz/account/query-customer-account-report", json: #"{"success":true,"data":{"availableBalance":null,"balance":"3.75"}}"#),
    ])
    expectEqual(items(zaiPrepaid, .zai).map(\.value), [.balance(amount: 3.75, unit: "CNY")], "GLM prepaid without plan")

    let moonshotBody = #"{"code":0,"scode":"0","status":true,"data":{"available_balance":17.5,"cash_balance":14.5,"voucher_balance":3}}"#
    let moonshot = fetchExtra(.moonshot, key, [
        .init(path: "/v1/users/me/balance", json: "{}", status: 403, host: "api.moonshot.cn"),
        .init(path: "/v1/users/me/balance", json: moonshotBody, host: "api.moonshot.ai"),
    ])
    expectEqual(items(moonshot, .moonshot).first?.value, .balance(amount: 17.5, unit: "USD"), "Moonshot China then international")
    let moonshotCN = fetchExtra(.moonshot, ProviderCredential(apiKey: key.apiKey, region: "cn"), [
        .init(path: "/v1/users/me/balance", json: "{}", status: 401, host: "api.moonshot.cn"),
    ])
    expectEqual(moonshotCN, .problem(.extraCredential(.rejected)), "explicit China never falls back")
    expectEqual(fetchExtra(.moonshot, key, [
        .init(path: "/v1/users/me/balance", json: "{}", status: 429, host: "api.moonshot.cn"),
    ]), .problem(ExtraAPIError.http(429).problem), "auto region does not retry rate limits on another site")

    let kimi = fetchExtra(.kimi, key, [
        .init(path: "/coding/v1/usages", json: #"{"usages":{"limit_5h":{"used_ratio":0.12,"reset_time":"2027-01-15T08:05:00Z"},"limit_7d":{"used_ratio":0.5}}}"#, host: "api.kimi.com"),
    ])
    expectEqual(items(kimi, .kimi).map(\.id), ["kimi.fiveHour", "kimi.weekly"], "Kimi Code API windows")
    let kimiWeb = fetchExtra(.kimi, ProviderCredential(manualCookie: "kimi-auth=fixture-kimi-token"), [
        .init(path: "/apiv2/kimi.gateway.billing.v1.BillingService/GetUsages", json: #"{"usages":[{"scope":"FEATURE_CODING","detail":{"limit":"100","remaining":"75"},"limits":[{"window":{"duration":5,"timeUnit":"TIME_UNIT_HOUR"},"detail":{"limit":"20","used":"2"}}]}]}"#, host: "www.kimi.com"),
    ]) { request, _ in
        expectEqual(request.httpMethod, "POST", "Kimi web request")
        expectEqual(request.value(forHTTPHeaderField: "Authorization"), "Bearer fixture-kimi-token", "only explicit Kimi token")
    }
    expectEqual(items(kimiWeb, .kimi).map(\.remainingPercent), [90, 75], "Kimi web legacy counters")

    let minimax = fetchExtra(.minimax, ProviderCredential(apiKey: "sk-cp-fixture"), [
        .init(path: "/v1/token_plan/remains", json: #"{"base_resp":{"status_code":0},"model_remains":[{"model_name":"MiniMax-M2","current_interval_total_count":100,"current_interval_usage_count":80,"current_weekly_total_count":1000,"current_weekly_usage_count":500}]}"#, host: "api.minimaxi.com"),
    ])
    expectEqual(items(minimax, .minimax).map(\.remainingPercent), [80, 50], "MiniMax usage_count is remaining, not consumed")
    let standard = ProviderCredential(apiKey: "sk-api-fixture")
    let miniMaxWallet = fetchExtra(.minimax, standard, [
        .init(path: "/account/query_balance", json: #"{"available_amount":"13.91","cash_balance":"10","voucher_balance":"3.91","credit_balance":"0","owed_amount":"0","base_resp":{"status_code":0}}"#, host: "api.minimaxi.com"),
    ])
    expectEqual(items(miniMaxWallet, .minimax).first?.value, .balance(amount: 13.91, unit: "CNY"), "MiniMax standard key uses first-party wallet")
    let minimaxWeb = fetchExtra(.minimax, ProviderCredential(apiKey: standard.apiKey, manualCookie: web.manualCookie), [
        .init(path: "/account/query_balance", json: #"{"base_resp":{"status_code":2049}}"#, host: "api.minimaxi.com"),
        .init(path: "/backend/account/token_plan/remains_percent", json: #"{"data":{"model_remains":[{"model_name":"MiniMax-M2","current_interval_used_percent":25,"current_interval_total_percent":100}]}}"#, host: "www.minimax.cn"),
    ])
    expectEqual(items(minimaxWeb, .minimax).first?.remainingPercent, 75, "MiniMax standard key uses explicit web session for quota")

    let dashBody = #"{"success":true,"data":{"Data":{"codingPlanInstanceInfo":{"codingPlanQuotaInfo":{"per5HourUsedQuota":20,"per5HourTotalQuota":80,"perWeekUsedQuota":60,"perWeekTotalQuota":120}}}}}"#
    let alibaba = fetchExtra(.alibaba, ProviderCredential(apiKey: "sk-sp-fixture", region: "global"), [
        .init(path: "/data/api.json", json: dashBody, host: "modelstudio.console.alibabacloud.com"),
    ]) { request, _ in
        expectEqual(request.value(forHTTPHeaderField: "X-DashScope-API-Key"), "sk-sp-fixture", "Alibaba API headers")
        expectTrue(request.url?.query?.contains("currentRegionId=ap-southeast-1") == true, "Alibaba Singapore region")
    }
    expectEqual(items(alibaba, .alibaba).map(\.remainingPercent), [75, 50], "Alibaba Coding Plan counters")
    let dashWeb = fetchExtra(.alibaba, web, [
        .init(path: "/tool/user/info.json", json: #"{"data":{"secToken":"fixture-sec-token"}}"#),
        .init(path: "/data/api.json", json: dashBody, host: "bailian-cs.console.aliyun.com"),
    ]) { request, index in
        if index == 1 { expectTrue(String(decoding: request.httpBody ?? Data(), as: UTF8.self).contains("sec_token=fixture-sec-token"), "Alibaba form RPC carries console CSRF token") }
    }
    expectEqual(items(dashWeb, .alibaba).count, 2, "Alibaba manual web fallback")

    let doubao = fetchExtra(.doubao, ProviderCredential(apiKey: "fixture-signing-secret", accessKeyID: "fixture-AccessKey"), [
        .init(path: "/", json: #"{"ResponseMetadata":{},"Result":{"Status":"Active","QuotaUsage":[{"Level":"session","Percent":12.5,"ResetTimestamp":1800003600},{"Level":"weekly","Percent":50,"ResetTimestamp":1800072000},{"Level":"monthly","Percent":20}]}}"#, host: "open.volcengineapi.com"),
    ]) { request, _ in
        let auth = request.value(forHTTPHeaderField: "Authorization") ?? ""
        expectTrue(auth.hasPrefix("HMAC-SHA256 Credential=fixture-AccessKey/20270115/cn-beijing/ark/request, "), "Doubao signed region and identity")
        expectFalse(auth.contains("fixture-signing-secret"), "Secret Access Key is never placed on wire")
        expectEqual(request.url?.query, "Action=GetCodingPlanUsage&Version=2024-01-01", "Doubao read-only action")
    }
    expectEqual(items(doubao, .doubao).map(\.remainingPercent), [87.5, 50, 80], "Doubao signing API percent windows")
    expectEqual(fetchExtra(.doubao, key, []), .problem(.extraCredential(.doubaoAccessKeys)), "inference key does not run a billable prompt")

    let mimo = fetchExtra(.mimo, key, [
        .init(path: "/v1/platform/token_plan", json: "{}", status: 401, host: "token-plan-cn.xiaomimimo.com"),
        .init(path: "/v1/platform/token_plan", json: #"{"object":"token_plan","period":{"start_at":"2027-01-15 00:00:00","end_at":"2027-01-16 00:00:00"},"quota":{"total_credits":1000,"used_credits":225,"remaining_credits":775}}"#, host: "token-plan-sgp.xiaomimimo.com"),
    ])
    expectEqual(items(mimo, .mimo).last?.value, .balance(amount: 775, unit: "Credits"), "MiMo credit balance")
    expectEqual(items(mimo, .mimo).first?.remainingPercent, 77.5, "MiMo remaining ratio")

    let relay = ProviderCredential(apiKey: key.apiKey, baseURL: "http://127.0.0.1:8080/proxy/v1/usage/")
    let relayPrimary = fetchExtra(.sub2api, relay, [
        .init(path: "/proxy/v1/usage", json: #"{"mode":"standard","isValid":true,"quota":{"limit":10,"used":3,"remaining":7,"unit":"USD"},"rate_limits":[{"window":"5h","limit":100,"used":10,"remaining":90,"reset_at":"2027-01-15T09:00:00Z"}]}"#, host: "127.0.0.1"),
    ])
    expectEqual(items(relayPrimary, .sub2api).first?.value, .balance(amount: 7, unit: "USD"), "Sub2API remaining funds")
    let relayFallback = fetchExtra(.sub2api, relay, [
        .init(path: "/proxy/v1/usage", json: "Not found", status: 404),
        .init(path: "/proxy/v1/dashboard/billing/subscription", json: #"{"object":"billing_subscription","hard_limit_usd":12.50}"#),
        .init(path: "/proxy/v1/dashboard/billing/usage", json: #"{"object":"list","total_usage":250}"#),
    ]) { request, index in
        if index == 2 { expectTrue(request.url?.query?.contains("start_date=") == true, "OneAPI billing date range") }
    }
    expectEqual(items(relayFallback, .sub2api).first?.value, .balance(amount: 10, unit: L("额度", "Quota")),
                "OneAPI divides total_usage by 100 without assuming a site currency")
    let unlimitedRelay = fetchExtra(.sub2api, relay, [
        .init(path: "/proxy/v1/usage", json: "", status: 404),
        .init(path: "/proxy/v1/dashboard/billing/subscription", json: #"{"hard_limit_usd":100000000}"#),
        .init(path: "/proxy/v1/dashboard/billing/usage", json: #"{"total_usage":250}"#),
    ])
    expectEqual(unlimitedRelay, .problem(ExtraAPIError.noPlan.problem), "OneAPI unlimited sentinel is not a huge cash balance")
    expectEqual(ExtraProviderFetcher.sub2apiBase("http://example.invalid"), nil, "reject plaintext outside loopback")
    expectEqual(ExtraProviderFetcher.sub2apiBase("https://user:password@example.invalid"), nil, "reject embedded credentials")
    expectEqual(ExtraProviderFetcher.sub2apiBase("http://[::1]:8020")?.port, 8020, "accept IPv6 loopback")
    expectEqual(ExtraProviderFetcher.sub2apiBase("https://example.invalid/path?key=fixture"), nil, "reject credentials placed in URL query")

    for offline in [
        StubUsageResponse(path: "/v1/user/info", json: #"{"code":20092,"message":"fixture-key-not-real"}"#),
        StubUsageResponse(path: "/v1/user/info", json: "", status: 410),
    ] {
        expectEqual(fetchExtra(.siliconflow, key, [offline]), .problem(.extraCredential(.siliconFlowRetired)), "SiliconFlow CN retired API")
    }
    let silicon = fetchExtra(.siliconflow, ProviderCredential(apiKey: key.apiKey, region: "global"), [
        .init(path: "/v1/user/info", json: #"{"code":20000,"status":true,"data":{"totalBalance":"11.25","chargeBalance":"10","balance":"1.25"}}"#, host: "api.siliconflow.com"),
    ])
    expectEqual(items(silicon, .siliconflow).first?.value, .balance(amount: 11.25, unit: "USD"), "SiliconFlow global wallet")
    let siliconWeb = fetchExtra(.siliconflow, web, [
        .init(path: "/me/expensebill", json: "<html>", headers: ["x-subject-id": "demo-user"]),
        .init(path: "/walletd-server/api/v1/subject/profile/peek", json: #"{"code":20000,"data":{"financialInfo":{"balance":"1750000000000"}}}"#),
    ]) { request, index in
        if index == 1 { expectEqual(request.value(forHTTPHeaderField: "x-subject-id"), "demo-user", "SiliconFlow extracts wallet scope from console page") }
    }
    expectEqual(items(siliconWeb, .siliconflow).first?.value, .balance(amount: 1.75, unit: "CNY"), "SiliconFlow native wallet conversion")

    let openrouter = fetchExtra(.openrouter, key, [
        .init(path: "/api/v1/credits", json: #"{"data":{"total_credits":30,"total_usage":12.25}}"#, host: "openrouter.ai"),
    ])
    expectEqual(items(openrouter, .openrouter).first?.value, .balance(amount: 17.75, unit: "USD"), "OpenRouter net balance")
    let chatbox = fetchExtra(.chatbox, key, [
        .init(path: "/api/license/detail/realtime", json: #"{"data":{"status":"active","unified_token_usage_details":[{"type":"plan","token_limit":1000,"token_usage":250}],"token_expire_time":"2028-01-01T00:00:00Z"}}"#, host: "api.chatboxai.app"),
    ]) { request, _ in expectEqual(request.value(forHTTPHeaderField: "Authorization"), key.apiKey, "Chatbox takes bare license key") }
    expectEqual(items(chatbox, .chatbox).first?.remainingPercent, 75, "Chatbox plan tokens")
    let tripo = fetchExtra(.tripo, key, [
        .init(path: "/v3/account/balance", json: #"{"code":0,"data":{"balance":50.5,"frozen":25}}"#, host: "openapi.tripo3d.ai"),
    ])
    expectEqual(items(tripo, .tripo).first?.value, .balance(amount: 50.5, unit: "Credits"), "Tripo balance already excludes frozen credits")
    let zenmux = fetchExtra(.zenmux, key, [
        .init(path: "/api/v1/management/subscription/detail", json: #"{"success":true,"data":{"plan":{"tier":"pro"},"account_status":"healthy","quota_5_hour":{"usage_percentage":0.25,"used_flows":2,"max_flows":8,"remaining_flows":6}}}"#),
        .init(path: "/api/v1/management/payg/balance", json: #"{"success":true,"data":{"total_credits":4.75,"currency":"USD"}}"#),
    ])
    expectEqual(items(zenmux, .zenmux).map(\.value), [
        .percent(usedPercent: 25, windowMinutes: 300, resetsAt: nil),
        .balance(amount: 4.75, unit: "USD"),
    ], "ZenMux flows and prepaid balance")

    let stepfun = fetchExtra(.stepfun, ProviderCredential(manualCookie: "Oasis-Token=fixture-step-token; Oasis-Webid=fixture-device"), [
        .init(path: "/api/step.openapi.devcenter.Dashboard/QueryStepPlanRateLimit", json: #"{"status":1,"five_hour_usage_left_rate":"0.8","weekly_usage_left_rate":0.5,"five_hour_usage_reset_time":"1800003600","weekly_usage_reset_time":1800532800}"#),
    ]) { request, _ in
        expectEqual(request.value(forHTTPHeaderField: "oasis-webid"), "fixture-device", "StepFun preserves paired device")
        expectEqual(request.value(forHTTPHeaderField: "Oasis-Token"), "fixture-step-token", "StepFun token header")
    }
    expectEqual(items(stepfun, .stepfun).map(\.remainingPercent), [80, 50], "StepFun response is remaining fraction, not used")
    let longcat = fetchExtra(.longcat, web, [
        .init(path: "/api/pay/quota/metering/token-packs/summary", json: #"{"code":0,"data":{}}"#),
        .init(path: "/api/lc-platform/v1/tokenUsage", json: #"{"code":0,"data":{"usage":{"totalToken":"1000","availableToken":"600"}}}"#),
    ])
    expectEqual(items(longcat, .longcat).first?.remainingPercent, 60, "LongCat usage fallback")

    let qwen = fetchExtra(.qwencloud, web, [
        .init(path: "/tool/user/info.json", json: #"{"data":{"secToken":"fixture-qwen"}}"#),
        .init(path: "/data/api.json", json: #"{"successResponse":true,"data":{"Success":true,"Data":{"SellerInfoDto":{"Nbid":"fixture-billing"}}}}"#),
        .init(path: "/data/api.json", json: #"{"successResponse":true,"data":{"Success":true,"Data":{"ProductCode":"sfm_tokenplanteams_dp_intl","StartTime":1799900000000,"EndTime":1800300000000,"SubscriptionGroupList":[{"EquityList":[{"EquityCode":"credit_value","TotalValue":100,"SurplusValue":40}]}]}}}"#),
    ]) { request, index in
        if index == 2 { expectTrue(String(decoding: request.httpBody ?? Data(), as: UTF8.self).contains("fixture-billing"), "Qwen billing selector from console") }
    }
    expectEqual(items(qwen, .qwencloud).last?.value, .balance(amount: 40, unit: "Credits"), "Qwen Team available credits")
    let trae = fetchExtra(.traecn, web, [
        .init(path: "/cloudide/api/v3/common/GetUserToken", json: #"{"Result":{"Token":"fixture-trae-jwt"}}"#),
        .init(path: "/trae/api/v2/pay/user_current_entitlement_list", json: #"{"is_credits_billing":true,"usage_summary":{"total_amount":200,"consumed_amount":25},"user_entitlement_pack_list":[{"group_type":0,"status":1,"display_desc":"Pro"}]}"#),
    ]) { request, index in
        if index == 1 { expectEqual(request.value(forHTTPHeaderField: "Authorization"), "Cloud-IDE-JWT fixture-trae-jwt", "Trae CN exchanges manually entered Cookie for a scoped JWT") }
    }
    expectEqual(items(trae, .traecn).last?.value, .balance(amount: 175, unit: "Credits"), "Trae credit balance")
    let traeExpired = fetchExtra(.traecn, web, [
        .init(path: "/cloudide/api/v3/common/GetUserToken", json: #"{"error":"fixture-cookie-not-real"}"#, status: 401),
    ])
    expectEqual(traeExpired, .problem(.extraCredential(.rejected)), "Trae expired Cookie avoids unauthorized usage request")
    expectEqual(fetchExtra(.traecn, web, [
        .init(path: "/cloudide/api/v3/common/GetUserToken", json: "", status: 302),
    ]), .problem(.extraCredential(.rejected)), "Trae login redirect is reported without following it")
    let qoder = fetchExtra(.qoder, web, [
        .init(path: "/api/v2/me/usages/big_model_credits", json: #"{"totalQuota":{"quotaSummary":{"usedValue":20,"limitValue":100,"usagePercentage":20}},"sharedQuota":{"quotaSummary":{"used_value":30,"limit_value":100}},"nextResetAt":1800020000000}"#, host: "qoder.com.cn"),
    ])
    expectEqual(items(qoder, .qoder).first?.remainingPercent, 75, "Qoder includes shared pool")
    let workbuddy = fetchExtra(.workbuddy, web, [
        .init(path: "/billing/meter/get-user-resource-summary", json: #"{"code":0,"data":{"Packages":[{"CapacityUnit":"credits","CycleTotalCapacity":"500","CycleRemainCapacity":"125"}]}}"#, host: "www.workbuddy.cn"),
    ])
    expectEqual(items(workbuddy, .workbuddy).last?.value, .balance(amount: 125, unit: "Credits"), "WorkBuddy decimal credit strings")
    let manus = fetchExtra(.manus, ProviderCredential(manualCookie: "session_id=fixture-manus-session"), [
        .init(path: "/user.v1.UserService/GetAvailableCredits", json: #"{"availableCredits":{"totalCredits":500,"periodicCredits":400,"proMonthlyCredits":800,"refreshCredits":50,"maxRefreshCredits":100}}"#, host: "api.manus.im"),
    ]) { request, _ in expectEqual(request.value(forHTTPHeaderField: "Authorization"), "Bearer fixture-manus-session", "Manus Session Token") }
    expectEqual(items(manus, .manus).map(\.remainingPercent), [nil, 50, 50], "Manus remaining balance and quota windows")

    let base = QuotaSnapshot(items: [], generatedAt: nil, updatedAt: [:])
    let recent = base.merging(.deepseek, deepseek, at: now)
    expectEqual(QuotaSelection.autoSelectingNewProviders([], seen: [], items: recent.items),
                ["deepseek.balance", "deepseek.balanceUSD"], "balance-only services show on first discovery")
    let later = now.addingTimeInterval(1200)
    let merged = recent.merging(.moonshot, moonshot, at: later)
        .merging(.deepseek, .problem(.extraCredential(.rejected)), at: later)
    expectTrue(merged.isStale(.deepseek, now: later, after: 900), "failed extra ages independently")
    expectFalse(merged.isStale(.moonshot, now: later, after: 900), "success stays fresh alongside a failure")
    expectEqual(merged.items.filter { $0.provider == .deepseek }, recent.items, "failure retains earlier balance")
    expectEqual(merged.excluding([.moonshot]).generatedAt, now, "removing provider recomputes newest remaining timestamp")
    expectEqual(merged.excluding([.deepseek]).problems[.deepseek], nil, "disabled provider is not visible")
    print("ExtraProvidersTests passed (21 providers)")
}


private func verifyCredentialEdits() {
    let keys = ProviderKeys(backend: MemoryProviderKeys())
    let original = ProviderCredential(apiKey: "test-key", region: "cn", baseURL: "https://fixture.invalid", manualCookie: "test-cookie", accessKeyID: "test-id")
    try! keys.save(original, for: .kimi)
    let changed = try! keys.credential(for: .kimi)!.updating(with: ProviderCredential(apiKey: "new-key", manualCookie: "  "))
    expectEqual(changed.manualCookie, original.manualCookie, "blank Cookie keeps its saved value")
    expectEqual(changed.accessKeyID, original.accessKeyID, "blank access ID keeps its saved value")
    expectEqual(changed.baseURL, original.baseURL, "blank endpoint keeps its saved value")
    expectEqual(changed.apiKey, "new-key", "a supplied key replaces only that field")
    try! keys.save(changed, for: .kimi)
    try! keys.remove(for: .kimi)
    expectEqual(try! keys.credential(for: .kimi), nil, "clearing explicitly removes the keychain entry")
}

private func verifyCookieStaysAtSelectedSite() {
    _ = fetchExtra(.kimi, ProviderCredential(region: "auto", manualCookie: "kimi-auth=fixture"), [
        .init(path: "/apiv2/kimi.gateway.billing.v1.BillingService/GetUsages", json: "{}", status: 401, host: "www.kimi.com")
    ])
    _ = fetchExtra(.kimi, ProviderCredential(apiKey: "fixture-key", region: "auto", manualCookie: "kimi-auth=fixture"), [
        .init(path: "/coding/v1/usages", json: "{}", status: 401, host: "api.kimi.com"),
        .init(path: "/apiv2/kimi.gateway.billing.v1.BillingService/GetUsages", json: "{}", status: 401, host: "www.kimi.com"),
        .init(path: "/coding/v1/usages", json: "{}", status: 401, host: "api.kimi.ai")
    ]) { request, i in
        if i == 2 { expectEqual(request.value(forHTTPHeaderField: "Cookie"), nil, "only API key can reach alternate host") }
    }
}

private func verifySub2APIEndpointBinding() throws {
    let keys = ProviderKeys(backend: MemoryProviderKeys())
    let original = ProviderCredential(apiKey: "old-fixture-key", baseURL: "https://Old.Fixture.Invalid:443/base/")
    try keys.save(original, for: .sub2api)
    try keys.update(.init(apiKey: "", baseURL: "https://old.fixture.invalid/base/v1/usage"), for: .sub2api)
    let same = try keys.credential(for: .sub2api)
    expectEqual(same?.apiKey, original.apiKey, "equivalent normalized endpoint keeps key")
    expectEqual(same?.baseURL, "https://old.fixture.invalid/base/v1", "endpoint is stored normalized")
    for invalid in ["https://new.fixture.invalid/base", "https://old.fixture.invalid/other", "http://old.fixture.invalid", ""] {
        do {
            try keys.update(.init(apiKey: "", baseURL: invalid), for: .sub2api)
            expectTrue(false, "endpoint change without an explicit key must not save")
        } catch {
            expectEqual(try keys.credential(for: .sub2api), same, "a rejected change cannot modify credentials")
        }
    }
    let fetcher = ExtraProviderFetcher(transport: { request, _ in
        expectEqual(request.url?.host, "old.fixture.invalid", "only the old endpoint is still bound after rejection")
        expectEqual(request.value(forHTTPHeaderField: "Authorization"), "Bearer old-fixture-key", "saved key stays at its original endpoint")
        return .init(status: 401, body: Data())
    })
    _ = fetcher.fetch(.sub2api, credential: try keys.credential(for: .sub2api))
    try keys.update(.init(apiKey: "new-fixture-key", baseURL: "https://new.fixture.invalid/base/"), for: .sub2api)
    let changed = try keys.credential(for: .sub2api)
    expectEqual(changed?.baseURL, "https://new.fixture.invalid/base/v1", "new key permits an endpoint change")
    expectEqual(changed?.apiKey, "new-fixture-key", "new endpoint never inherits old key")
}

private final class UsageResponseFixture: URLProtocol, @unchecked Sendable {
    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }

    override func startLoading() {
        let url = request.url!
        let headers: [String: String] = url.path == "/declared" ? ["Content-Length": "2097153"] : [:]
        client?.urlProtocol(self, didReceive: HTTPURLResponse(url: url, statusCode: 200, httpVersion: "HTTP/1.1", headerFields: headers)!,
                            cacheStoragePolicy: .notAllowed)
        if url.path != "/declared" {
            let chunk = Data(repeating: 65, count: 256 << 10)
            for _ in 0..<(url.path == "/exact" ? 8 : 9) { client?.urlProtocol(self, didLoad: chunk) }
        }
        client?.urlProtocolDidFinishLoading(self)
    }
    override func stopLoading() {}
}

private func verifyStreamedHTTPBounds() throws {
    func load(_ path: String) throws -> ExtraProviderFetcher.Response {
        let config = URLSessionConfiguration.ephemeral
        config.protocolClasses = [UsageResponseFixture.self]
        return try ExtraProviderFetcher.send(URLRequest(url: URL(string: "https://fixture.invalid/" + path)!),
                                             deadline: .now() + 4, configuration: config)
    }
    expectEqual(try load("exact").body.count, 2 << 20, "exact 2 MiB is accepted")
    for path in ["declared", "chunked"] {
        do { _ = try load(path); expectTrue(false, "oversized \(path) response must fail") }
        catch ExtraAPIError.malformed {}
    }
}
