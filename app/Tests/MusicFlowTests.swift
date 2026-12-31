import SwiftUI

/// 换歌、开始停止的规则：什么时候换、往哪边翻、打断后接到哪；整屏时钟的提示不碰数字和日期。
func runMusicFlowTests() {
    let covers = (0..<4).map { _ in NSImage(size: NSSize(width: 1, height: 1)) }
    func song(_ n: Int, pending: Bool = false) -> MusicVM {
        var vm = MusicVM()
        vm.phase = .track; vm.title = "\(n)"; vm.identity = TrackIdentity(source: "t", key: "\(n)")
        vm.coverPending = pending; vm.artwork = pending ? nil : covers[n]
        return vm
    }
    let size = CGSize(width: 2304, height: 528), center = CGPoint(x: 264, y: 264), t0 = Date(timeIntervalSince1970: 1_000)
    func frame(_ d: SongDeck, _ p: Double) -> FlowStageState { d.frame(position: p, scene: 1, late: 1, size: size, center: center) }

    // 第一首直接上；停着时没有动画
    let deck = SongDeck()
    deck.absorb(song(0))
    expectEqual(deck.next(at: t0), .none, "same song needs no move")
    expectFalse(frame(deck, 0).flow.busy, "a resting deck draws nothing extra")

    // 等封面：先留着旧歌，封面到了才走；一直不来就到点先换歌名
    deck.absorb(song(1, pending: true))
    expectEqual(deck.current?.title, "0", "the old song stays while the cover loads")
    expectEqual(deck.next(at: t0), .wait(SongDeck.patience), "waits for the cover")

    // Send three clicks, with the live song changing before the screen catches up each time.
    // Run with a ready cover, a cover delayed until mid-transition, and no cover at all.
    for cover in ["ready", "late", "missing"] {
        let rapid = SongDeck()
        var sent: [TrackIdentity] = []
        var commands: [Controls.Command] = []
        var current = NowPlayingStore(allowed: [])
        let actions = MusicActions(send: { current.control($0, expected: $1, sameSource: true) })
        for i in 0..<3 {
            let live = song(i, pending: i > 0 && cover != "ready")
            var reducer = PlaybackReducer(allowed: ["t"])
            _ = reducer.reduceGet(["bundleIdentifier": "t", "title": live.title, "contentItemIdentifier": live.title], now: 0)
            current = NowPlayingStore(reducer: reducer, sendControl: { command, id in
                sent.append(id)
                commands.append(command)
            })
            if i == 0 { rapid.absorb(live) }
            let position = i == 0 || cover != "ready" ? 0 : 0.10 + Double(i) * 0.05
            let shown = frame(rapid, position)
            rapid.send(.next, to: shown.transportIdentity(titleDistances: [:]), using: actions)
            rapid.absorb(live)
            if i > 0 && cover == "ready" { rapid.commit(resting: false) }
        }
        expectEqual(sent, (0..<3).compactMap { song($0).identity }, "all three rapid Next clicks use the live identity with a \(cover) cover")
        if cover != "ready" {
            expectEqual(rapid.next(at: t0), .wait(SongDeck.patience), "same player can skip during the cover wait")
            if cover == "late" { rapid.absorb(song(2)) }
            let elapsed = cover == "late" ? 0.4 : SongDeck.patience
            expectEqual(rapid.next(at: t0.addingTimeInterval(elapsed)), .go, "the title starts at arrival or timeout")
            rapid.commit(resting: false)
            let shown = frame(rapid, 0.10).transportIdentity(titleDistances: [:])
            rapid.send(.previous, to: shown, using: actions)
            rapid.send(.playPause, to: shown, using: actions)
            expectEqual(Array(commands.suffix(2)), [.previous, .playPause], "same-player Previous and Pause work mid-wave with a \(cover) cover")
            expectEqual(Array(sent.suffix(2)), Array(repeating: song(2).identity!, count: 2), "both commands use the current song")
        }
    }

    // The same title and track key in two sources still need a visual handoff.
    for cover in ["ready", "late", "missing"] {
        let player = SongDeck(), old = song(0)
        var incoming = song(0, pending: cover != "ready")
        let incomingID = TrackIdentity(source: "other", key: "0")
        incoming.identity = incomingID
        var reducer = PlaybackReducer(allowed: ["t", "other"])
        _ = reducer.reduceGet(["bundleIdentifier": "other", "title": "0", "contentItemIdentifier": "0"], now: 0)
        var commands: [Controls.Command] = []
        let live = NowPlayingStore(reducer: reducer, sendControl: { command, identity in
            expectEqual(identity, incomingID, "the command reaches the live source")
            commands.append(command)
        })
        let actions = MusicActions(send: { live.control($0, expected: $1, sameSource: true) })
        // Use two different widths so the handoff waits for the further title, not just its leading letter.
        let distances = [old.identity!: 410.0, incomingID: 520.0]
        func press(_ q: Double, _ command: Controls.Command = .next) {
            let shown = frame(player, q).transportIdentity(titleDistances: distances)
            player.send(command, to: shown, using: actions)
        }

        player.absorb(old)
        player.absorb(incoming)
        press(0)
        expectEqual(commands, [], "old title must not send a command to a different live player (\(cover))")
        if cover == "ready" {
            expectEqual(player.next(at: t0), .go, "ready cover starts the swap immediately")
        } else {
            expectEqual(player.next(at: t0), .wait(SongDeck.patience), "the old title stays while the cover loads")
            press(0, .previous)
            expectEqual(commands, [], "wait does not release a cross-player Previous")
            if cover == "late" { incoming.coverPending = false; incoming.artwork = covers[0]; player.absorb(incoming) }
            let elapsed = cover == "late" ? 0.4 : SongDeck.patience
            expectEqual(player.next(at: t0.addingTimeInterval(elapsed)), .go, "arrival or timeout starts the title swap")
        }

        player.commit(resting: false)
        let handoff = stride(from: 0.01, to: 0.998, by: 0.001).first { frame(player, $0).flow.passed(520) == 1 }!
        press(handoff - 0.001, .playPause)
        expectEqual(commands, [], "cross-player Pause is blocked until the wave clears both titles")
        expectTrue(frame(player, handoff).flow.textMoves, "the spring is still in flight at title handoff")
        press(handoff)
        expectEqual(commands, [.next], "cross-player Next works on the first newly titled frame (\(cover))")
        press(handoff, .previous)
        press(handoff, .playPause)
        expectEqual(commands, [.next, .previous, .playPause], "all controls share the title handoff")
        expectFalse(live.control(.next, expected: old.identity), "a remote command still needs the exact live identity")
        expectFalse(live.control(.next, expected: TrackIdentity(source: "other", key: "old")),
                    "a stale remote command from the same player remains rejected")
    }

    deck.absorb(song(2, pending: true))
    guard case .wait(let left) = deck.next(at: t0.addingTimeInterval(0.4)) else { return expectTrue(false, "still waiting") }
    expectTrue(abs(left - (SongDeck.patience - 0.4)) < 0.001, "skipping again does not restart the wait")
    expectEqual(deck.next(at: t0.addingTimeInterval(0.7)), .go, "a missing cover never blocks the title")
    deck.commit(resting: false)
    expectEqual(deck.current?.title, "2", "title changes without the cover")
    expectEqual(deck.next(at: t0), .none, "nothing more until the cover arrives")
    deck.settle(); _ = frame(deck, Double(deck.target))
    deck.absorb(song(2))
    expectEqual(deck.next(at: t0), .go, "the late cover moves on its own")
    deck.commit(resting: false)
    let late = frame(deck, Double(deck.target) - 0.5)
    expectTrue(late.flow.coverMoves && !late.flow.textMoves && late.textFaces.count == 1, "only the cover moves")

    // 从整屏时钟开始：第一首也先等封面
    let start = SongDeck()
    start.absorb(MusicVM()); start.absorb(song(0, pending: true))
    expectEqual(start.next(at: t0), .wait(SongDeck.patience), "the first song waits for its cover too")
    start.absorb(song(0)); expectEqual(start.next(at: t0), .go, "starts once the cover is in")

    // 走到一半跳到下一首：接着往前；露面的不换掉，没露面的不排队
    let skip = SongDeck()
    skip.absorb(song(0)); skip.absorb(song(1)); skip.commit(resting: false)
    _ = frame(skip, 0.4)
    skip.absorb(song(2)); skip.commit(resting: false)
    expectEqual(skip.target, 2, "goes on past the song in motion")
    skip.absorb(song(3)); skip.commit(resting: false)
    expectEqual(skip.target, 2, "a song nobody has seen yet is replaced, not queued")
    expectEqual(skip.current?.title, "3", "the newest song wins")

    // 走到一半切回来：原路倒回
    let back = SongDeck()
    back.absorb(song(0)); _ = frame(back, 0); back.absorb(song(1)); back.note(direction: 1); back.commit(resting: false)
    _ = frame(back, 0.4)
    back.absorb(song(0, pending: true))
    expectEqual(back.next(at: t0), .go, "its cover is still at hand, no wait")
    back.note(direction: -1); back.commit(resting: false)
    expectEqual(back.target, 0, "reverses along the same path")
    expectTrue(back.current?.artwork === covers[0], "keeps the cover it already had")

    // 停稳后按上一首：从上面翻下来
    let prev = SongDeck()
    prev.absorb(song(1)); prev.note(direction: -1); prev.absorb(song(0)); prev.commit(resting: false)
    expectEqual(prev.target, -1, "previous goes the other way")
    let f = frame(prev, -0.3)
    expectTrue(f.flow.dir == -1 && abs(f.flow.q - 0.3) < 1e-9 && f.vm.title == "0", "new song comes from above")
    expectFalse(frame(prev, -1).flow.busy, "lands at rest")

    // 前沿经过只顶一次，不反向，不留尾巴
    var flow = SongFlow(size: size, center: center); flow.coverMoves = true
    for x in stride(from: 300.0, through: 2000, by: 100) {
        var peaks = 0, last = 0.0, rising = true
        for q in stride(from: 0.0, through: 1, by: 0.002) {
            flow.q = q; let n = flow.nudge(x)
            expectTrue(n >= 0, "never swings back")
            if n < last - 1e-9, rising { peaks += 1; rising = false } else if n > last + 1e-9 { rising = true }
            last = n
        }
        expectEqual(peaks, 1, "one nudge at \(x)"); expectTrue(last == 0, "ends still")
    }
    flow.q = 0.98
    expectTrue(flow.passed(Double(flow.reach)) > 0.999, "colour has crossed the whole screen before the end")
    flow.q = 0.5
    let crest = flow.front - flow.soft * 0.35
    let constrained = flow.textNudge(crest, amplitude: 32, scale: 0.07, height: 40, headroom: 16)
    expectTrue(constrained > 0 && constrained * (32 + 0.07 * 20) <= 13.001, "a bump fits its actual headroom, including glyph scaling")
    expectEqual(flow.textNudge(crest, amplitude: 32, scale: 0.07, height: 40, headroom: 44), flow.nudge(crest), "enough room preserves the original bump")
    flow.q = 0; flow.scene = 0.99
    expectTrue(flow.entered(Double(flow.reach)) > 0.99 && flow.coverPush == 1, "everything is in place at the end")

    // 大动作 1.3 秒内停住
    let spring = Spring(duration: Motion.bigSeconds, bounce: 0)
    expectTrue(abs(1 - spring.value(target: 1.0, time: 1.3)) < 0.005, "big moves settle within 1.3 s")
    expectTrue(SongFlow.settled(spring.value(target: 1.0, time: 1.2)) == 1 && SongFlow.settled(1 - spring.value(target: 1.0, time: 1.2)) == 0, "start and stop are fully still by 1.2 s")

    // 封面从上沿进来：全程只竖着走，一路往下、不回头，停稳在原位
    var above = SongFlow(size: CGSize(width: 1280, height: 720), center: CGPoint(x: 640, y: 260))
    above.fromTop = true; above.coverEdge = 500; above.scene = 0
    expectTrue(above.coverEdge + above.coverShift.height < 0, "cover starts off the top edge")
    var lastShift = -CGFloat.infinity
    for i in 0...100 {
        above.scene = Double(i) / 100
        expectTrue(above.coverShift.width == 0 && above.coverShift.height >= lastShift, "cover only moves down"); lastShift = above.coverShift.height
    }
    expectEqual(above.coverShift, CGSize.zero, "cover ends in place")
    expectTrue(stride(from: 0.0, to: 3, by: 0.01).allSatisfy { spring.value(target: 1.0, time: $0) <= 1.0001 }, "no overshoot")

    // 整屏时钟：各种比例下提示不碰数字和日期，都在画面里
    for s in [(2304, 528), (1920, 480), (1280, 720), (1024, 768), (800, 640), (720, 1280), (720, 960), (720, 2560)] {
        let l = SkyLayout(CGSize(width: s.0, height: s.1)), all = CGRect(x: 0, y: 0, width: s.0, height: s.1)
        expectTrue(all.contains(l.hintFrame) && all.contains(l.dateFrame) && l.hintFrame.width > 200 && l.hintFrame.height > 28, "\(s) hint and date on screen")
        expectFalse(l.hintFrame.intersects(l.dateFrame), "\(s) hint clear of the date")
        let digits = CGRect(x: 0, y: l.digitsTop, width: CGFloat(s.0), height: l.horizon - l.digitsTop)
        expectFalse(l.hintFrame.intersects(digits), "\(s) hint clear of the digits")
        expectTrue(l.digitsTop > 0 && l.dateFrame.maxY <= l.digitsTop + 1 || l.dateFrame.minY >= l.horizon, "\(s) date clear of the digits")
    }
    expectEqual(SkyTone.at(0), SkyTone.at(24), "midnight joins up")
    expectTrue(SkyLayout(size).body(at: 12).day && !SkyLayout(size).body(at: 22.25).day, "sun by day, moon by night")
    print("MusicFlowTests passed")
}
