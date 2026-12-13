// reverie:logic
import Foundation
import LocalAuthentication
import Security

struct ProviderCredential: Codable, Equatable {
    var apiKey: String? = nil
    var region: String? = nil
    var baseURL: String? = nil
    var manualCookie: String? = nil
    var accessKeyID: String? = nil  // 火山方舟签名用，apiKey 字段在该来源存 Secret Access Key。

    /// 未重填的字段保留；整项清除由钥匙串删除入口处理。
    func updating(with input: Self) -> Self {
        Self(apiKey: Self.headerValue(input.apiKey) ?? apiKey,
             region: Self.headerValue(input.region) ?? region,
             baseURL: Self.headerValue(input.baseURL) ?? baseURL,
             manualCookie: Self.headerValue(input.manualCookie) ?? manualCookie,
             accessKeyID: Self.headerValue(input.accessKeyID) ?? accessKeyID)
    }

    func updating(with input: Self, for provider: QuotaProvider) throws -> Self {
        var result = updating(with: input)
        guard ExtraProviderCatalog.entries[provider]?.input == .urlAndKey else { return result }
        guard let destination = ExtraProviderFetcher.sub2apiBase(input.baseURL) else {
            throw ExtraAPIError.credential(.invalidURL)
        }
        if Self.headerValue(input.apiKey) == nil {
            // 只使用本次明确输入的密钥，或已绑定同一规范化服务地址的旧密钥。
            guard Self.headerValue(apiKey) != nil, ExtraProviderFetcher.sub2apiBase(baseURL) == destination else {
                throw ExtraAPIError.credential(.missing)
            }
        }
        result.baseURL = destination.absoluteString
        return result
    }

    static func headerValue(_ value: String?) -> String? {
        let trimmed = value?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        guard !trimmed.isEmpty, trimmed.unicodeScalars.allSatisfy({ !CharacterSet.controlCharacters.contains($0) }) else { return nil }
        return trimmed
    }
}

protocol ProviderKeyBackend {
    func data(for providerID: String) throws -> Data?
    func save(_ data: Data, for providerID: String) throws
    func remove(for providerID: String) throws
}

struct ProviderKeys {
    let backend: any ProviderKeyBackend

    init(backend: any ProviderKeyBackend = KeychainProviderKeyBackend()) {
        self.backend = backend
    }

    func credential(for provider: QuotaProvider) throws -> ProviderCredential? {
        guard let data = try backend.data(for: provider.rawValue) else { return nil }
        return try JSONDecoder().decode(ProviderCredential.self, from: data)
    }

    func save(_ credential: ProviderCredential, for provider: QuotaProvider) throws {
        try backend.save(JSONEncoder().encode(credential), for: provider.rawValue)
    }

    func update(_ input: ProviderCredential, for provider: QuotaProvider) throws {
        let existing = try credential(for: provider) ?? ProviderCredential()
        try save(existing.updating(with: input, for: provider), for: provider)
    }

    func remove(for provider: QuotaProvider) throws {
        try backend.remove(for: provider.rawValue)
    }
}

struct KeychainProviderKeyBackend: ProviderKeyBackend {
    struct Failure: Error { let status: OSStatus }

    private func query(_ providerID: String) -> [String: Any] {
        let context = LAContext()
        context.interactionNotAllowed = true
        return [kSecClass as String: kSecClassGenericPassword,
                kSecAttrService as String: "Reverie.provider",
                kSecAttrAccount as String: providerID,
                kSecUseAuthenticationContext as String: context]
    }

    func data(for providerID: String) throws -> Data? {
        var query = query(providerID)
        query[kSecReturnData as String] = true
        query[kSecMatchLimit as String] = kSecMatchLimitOne
        var value: CFTypeRef?
        let status = SecItemCopyMatching(query as CFDictionary, &value)
        if status == errSecItemNotFound { return nil }
        guard status == errSecSuccess, let data = value as? Data else { throw Failure(status: status) }
        return data
    }

    func save(_ data: Data, for providerID: String) throws {
        let query = query(providerID)
        let value = [kSecValueData as String: data]
        var status = SecItemUpdate(query as CFDictionary, value as CFDictionary)
        if status == errSecItemNotFound {
            status = SecItemAdd(query.merging(value) { _, new in new } as CFDictionary, nil)
            if status == errSecDuplicateItem { status = SecItemUpdate(query as CFDictionary, value as CFDictionary) }
        }
        guard status == errSecSuccess else { throw Failure(status: status) }
    }

    func remove(for providerID: String) throws {
        let status = SecItemDelete(query(providerID) as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else { throw Failure(status: status) }
    }
}
