// reverie:logic
import Foundation

struct PricingCatalog: Codable {
    static let path = URL(fileURLWithPath: NSHomeDirectory())
        .appendingPathComponent("Library/Application Support/Reverie/pricing-catalog.json")
    static let endpoint = URL(string: "https://models.dev/api.json")!
    static let byteLimit = 16 << 20

    private(set) var formatVersion = 1
    let fetchedAt: Date
    let prices: [String: Price]

    static func load(from url: URL = path) -> Self? {
        guard let data = try? Data(contentsOf: url), let catalog = try? JSONDecoder().decode(Self.self, from: data),
              catalog.formatVersion == 1, catalog.prices.count >= 10 else { return nil }
        return catalog
    }

    func save(to url: URL = path) throws {
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try JSONEncoder().encode(self).write(to: url, options: .atomic)
    }

    static func fetch(configuration: URLSessionConfiguration = .ephemeral,
                      completion: @escaping (PricingCatalog?) -> Void) {
        configuration.timeoutIntervalForRequest = 20
        configuration.timeoutIntervalForResource = 20
        configuration.urlCache = nil
        configuration.httpShouldSetCookies = false
        configuration.urlCredentialStorage = nil
        let delegate = Download(completion: completion)
        let session = URLSession(configuration: configuration, delegate: delegate, delegateQueue: nil)
        session.dataTask(with: endpoint).resume()
    }

    static func allows(_ url: URL?) -> Bool {
        guard let url else { return false }
        return url.scheme?.lowercased() == "https" && url.host?.lowercased() == "models.dev"
            && url.user == nil && url.password == nil && (url.port == nil || url.port == 443)
    }

    private final class Download: NSObject, URLSessionDataDelegate, @unchecked Sendable {
        // URLSession entrega todos estos eventos en su cola serial de delegado.
        private let completion: (PricingCatalog?) -> Void
        private var body = Data()
        private var accepted = false

        init(completion: @escaping (PricingCatalog?) -> Void) {
            self.completion = completion
        }

        func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                        newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
            guard PricingCatalog.allows(request.url) else {
                completionHandler(nil)
                task.cancel()
                return
            }
            completionHandler(request)
        }

        func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive response: URLResponse,
                        completionHandler: @escaping (URLSession.ResponseDisposition) -> Void) {
            accepted = PricingCatalog.allows(response.url) && (response as? HTTPURLResponse)?.statusCode == 200
                && response.expectedContentLength <= Int64(PricingCatalog.byteLimit)
            completionHandler(accepted ? .allow : .cancel)
        }

        func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive data: Data) {
            guard accepted, data.count <= PricingCatalog.byteLimit - body.count else {
                accepted = false
                body = Data()
                dataTask.cancel()
                return
            }
            body.append(data)
        }

        func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
            let prices = accepted && error == nil ? Pricing.parseModelsDevCatalog(body) : nil
            body = Data()
            session.finishTasksAndInvalidate()
            completion(prices.map { PricingCatalog(fetchedAt: Date(), prices: $0) })
        }
    }
}
