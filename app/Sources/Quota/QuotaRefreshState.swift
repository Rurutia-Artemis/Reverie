// reverie:logic
import Foundation

/// 每家来源单独排队；配置改变作废旧请求，换语言只在同一家仍忙时排一次补刷。
struct QuotaRefreshState {
    private(set) var inFlight: Set<QuotaProvider> = []
    private var tickets: [QuotaProvider: UUID] = [:]
    private var pending: [QuotaProvider: Lang] = [:]

    mutating func begin(_ provider: QuotaProvider, language: Lang, replayIfBusy: Bool) -> UUID? {
        guard inFlight.insert(provider).inserted else {
            if replayIfBusy { pending[provider] = language }
            return nil
        }
        let ticket = UUID()
        tickets[provider] = ticket
        return ticket
    }

    mutating func finish(_ provider: QuotaProvider, ticket: UUID) -> (accepted: Bool, replay: Lang?) {
        guard tickets[provider] == ticket else { return (false, nil) }
        invalidateTicket(provider)
        return (true, pending.removeValue(forKey: provider))
    }

    mutating func invalidate(_ provider: QuotaProvider) {
        invalidateTicket(provider)
        pending[provider] = nil
    }

    private mutating func invalidateTicket(_ provider: QuotaProvider) {
        tickets[provider] = nil
        inFlight.remove(provider)
    }
}
