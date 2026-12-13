import Foundation

func runRefreshSafetyTests() {
    var state = QuotaRefreshState()
    let claude = state.begin(.claude, language: .zh, replayIfBusy: false)!
    let codex = state.begin(.codex, language: .zh, replayIfBusy: false)!
    expectTrue(state.finish(.codex, ticket: codex).accepted, "fast source finishes while another is busy")
    let second = state.begin(.codex, language: .en, replayIfBusy: false)!
    expectTrue(second != codex, "fast source can refresh independently again")
    expectEqual(state.begin(.claude, language: .en, replayIfBusy: true), nil, "busy source queues language refresh")
    expectEqual(state.begin(.claude, language: .zh, replayIfBusy: true), nil, "latest language wins during rapid changes")
    expectEqual(state.finish(.claude, ticket: claude).replay, .zh, "one pending language refresh is returned")
    let old = state.begin(.deepseek, language: .zh, replayIfBusy: false)!
    state.invalidate(.deepseek)
    let replacement = state.begin(.deepseek, language: .en, replayIfBusy: false)!
    expectFalse(state.finish(.deepseek, ticket: old).accepted, "old credentials cannot publish after new request starts")
    expectTrue(state.finish(.deepseek, ticket: replacement).accepted, "replacement request completes normally")
    let mainLang = Lang.current
    expectEqual(Lang.$parsing.withValue(.en) { L("每周", "Weekly") }, "Weekly", "parser uses captured language")
    expectEqual(Lang.current, mainLang, "parser override does not change UI language")

    expectEqual(QuotaNumbers.reset(Date(timeIntervalSince1970: 0)), nil, "old reset timestamp is discarded")
    expectEqual(QuotaParse.date(Double.greatestFiniteMagnitude), nil, "oversized reset timestamp is discarded")
    expectEqual(QuotaParse.date("2099-12-31T00:00:00Z") != nil, true, "valid ISO timestamp survives")
    expectEqual(QuotaParse.date("2101-01-01T00:00:00Z"), nil, "far future ISO timestamp is discarded")
    expectEqual(QuotaNumbers.window(525_601), nil, "oversized window discarded")
    expectEqual(QuotaNumbers.window(525_600), 525_600, "one-year window is allowed")
    expectEqual(QuotaNumbers.minutes(.infinity), nil, "non-finite countdown is not converted")
    expectTrue((QuotaNumbers.minutes(Double.greatestFiniteMagnitude) ?? Int.max) < Int.max, "finite extremes are bounded")
    expectEqual(QuotaNumbers.percent(Double.greatestFiniteMagnitude), 100, "percent conversion clamps before Int")
    expectEqual(QuotaNumbers.percent(.nan), 0, "invalid percentage is harmless")
    expectEqual(QuotaNumbers.labeledBalance(12.3, unit: "USD", locale: Locale(identifier: "en_US_POSIX")), "$12.30 USD",
                "secondary balance shows symbol, precision and currency")

    let oldStream = MediaStreamBuffer()
    let nextStream = MediaStreamBuffer()
    expectTrue(oldStream.consume(Data("{\"old\":".utf8)).isEmpty, "partial line is held by its own stream")
    expectEqual(nextStream.consume(Data("{\"new\":1}\n".utf8)), [Data("{\"new\":1}".utf8)], "new stream does not inherit old bytes")
    expectEqual(oldStream.consume(Data("1}\n".utf8)), [Data("{\"old\":1}".utf8)], "original stream owns its pending bytes")

    func process(_ script: String) -> Process {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/bin/sh")
        p.arguments = ["-c", script]
        p.standardInput = FileHandle.nullDevice
        p.standardError = FileHandle.nullDevice
        return p
    }
    let finished = try! BoundedProcess.read(process("printf OK"), timeout: 2, maxBytes: 2)
    expectEqual(finished.data, Data("OK".utf8), "bounded command drains final output")
    do {
        _ = try BoundedProcess.read(process("printf '%4096s' x"), timeout: 2, maxBytes: 1024)
        expectTrue(false, "command output must stop at its limit")
    } catch {
        expectEqual(error as? BoundedProcess.Failure, .outputLimit, "command rejects oversized output")
    }
    do {
        _ = try BoundedProcess.read(process("exec /bin/sleep 2"), timeout: 0.1, maxBytes: 1024)
        expectTrue(false, "hung command must time out")
    } catch {
        expectEqual(error as? BoundedProcess.Failure, .timeout, "hung command is bounded")
    }
    print("RefreshSafetyTests passed")
}
