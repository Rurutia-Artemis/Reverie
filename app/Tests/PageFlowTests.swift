import SwiftUI

/// 翻页、额度和消费变化的规则：比重怎么折算、打断后落在哪、数字和柱子从哪走到哪、什么算重置、什么时候不动。
func runPageFlowTests() {
    // 比重：弹簧怎么加减，合计都是 1
    var w = PageWeights.only("a") + PageWeights.only("b") - PageWeights.only("a")
    expectTrue(w == .only("b"), "missing pages count as zero")
    w = .only("a"); w.scale(by: 0.4)
    var v = PageWeights.only("b"); v.scale(by: 0.6)
    let mid = w + v
    expectTrue(abs(mid["a"] + mid["b"] - 1) < 1e-9, "weights still add up on the way")

    let faces = [PageFace(id: "m", role: .music, shares: [.cover, .clock]), PageFace(id: "q", role: .quota, shares: [.clock, .rings("Claude")]),
                 PageFace(id: "c", role: .cost, shares: [.clock, .total]), PageFace(id: "x", role: .mixed, staged: false, shares: [.cover, .rings("Claude")])]
    func cast(_ w: [String: Double], _ recent: [String], _ now: String, fade: Bool = false) -> PageCast {
        PageCast(PageWeights(w: w), pages: faces, recent: recent, current: now, crossfade: fade)
    }
    // 停着只画一页；最后一点尾巴也算停着
    expectFalse(cast(["q": 1], ["q"], "q").moving, "a resting page is alone")
    let rest = cast(["m": 0.004, "q": 0.996], ["m", "q"], "q")
    expectEqual(rest.stage.map(\.face.id), ["q"], "the spring tail is not drawn")
    expectEqual(rest.stage[0].weight, 1, "a resting page has full weight")
    // 连着打断：三页一起在场，比重折成 1
    let three = cast(["m": 0.2, "q": 0.5, "c": 0.3], ["m", "q", "c"], "c")
    expectEqual(three.stage.count, 3, "an interrupted switch keeps every page in play")
    expectTrue(abs(three.stage.reduce(0) { $0 + $1.weight } - 1) < 1e-9, "stage weights are normalised")
    // 混搭页：只有两边都有的东西走过去
    let board = cast(["m": 0.5, "x": 0.5], ["m", "x"], "x")
    expectEqual(board.shared, [.cover], "only blocks on both pages travel")
    expectTrue(cast(["c": 0.5, "x": 0.5], ["c", "x"], "x").shared.isEmpty, "nothing in common, nothing travels")
    // 减弱动态效果：整页淡入淡出，没有东西走
    let calm = cast(["m": 0.5, "x": 0.5], ["m", "x"], "x", fade: true)
    expectTrue(calm.stage.isEmpty && calm.shared.isEmpty && calm.tops.count == 2, "reduced motion only fades")
    // 当前页被删掉也有东西画
    expectEqual(cast(["gone": 1], ["gone"], "gone").stage.map(\.face.id), ["m"], "a removed page falls back to the first")
    // 旧字先走完，新字才来
    for i in 0...100 { let a = Double(i) / 100; expectTrue(PageFlow.text(a) == 0 || PageFlow.text(1 - a) == 0, "two pages never show text together") }

    // 官方三页整屏一起变，加了别的积木就算混搭
    for profile in BoardProfile.allCases {
        for page in BoardLayout.official(.auto, profile: profile).pages where page.role != .mixed { expectTrue(page.face.staged, "official \(page.role) page moves as a whole") }
    }

    // 卡片：数目不同也一一配对，切开的几块拼起来还是原来那张
    let cards = (0..<3).map { CGRect(x: 100 + CGFloat($0) * 200, y: 0, width: 190, height: 300) }, two = [CGRect(x: 100, y: 0, width: 190, height: 300), CGRect(x: 300, y: 0, width: 390, height: 300)]
    let pairs = PageTravel.pieces(cards, two)
    expectEqual(pairs.count, 3, "every card has a partner")
    expectEqual(pairs.dropFirst().map(\.to.rect).reduce(CGRect.null) { $0.union($1) }, two[1], "the split card covers the whole panel")
    expectEqual(PageTravel.pieces([], two).count, 2, "a page without cards does not break the switch")

    // 时间的路线：起点终点都对得上
    let a = CGRect(x: 584, y: 50, width: 102, height: 28), b = CGRect(x: 30, y: 420, width: 110, height: 40)
    for size in [CGSize(width: 2304, height: 528), CGSize(width: 1280, height: 720), CGSize(width: 1024, height: 768), CGSize(width: 720, height: 1280)] {
        for over in [0.0, 0.5, 1] {
            let from = PageTravel.route(a, b, 0, size, over: over), to = PageTravel.route(a, b, 1, size, over: over)
            expectTrue(abs(from.minX - a.minX) < 0.01 && abs(from.midY - a.midY) < 0.01, "clock leaves from its place")
            expectTrue(abs(to.minX - b.minX) < 0.01 && abs(to.midY - b.midY) < 0.01, "clock lands on its place")
        }
    }

    // 额度重置：用量掉下来而且下次重置时间往后挪
    let t = Date(timeIntervalSince1970: 1_000_000), later = t.addingTimeInterval(7 * 86400)
    expectTrue(QuotaReset.happened(used: (60, 0), at: (t, later)), "a new window is a reset")
    expectFalse(QuotaReset.happened(used: (60, 69), at: (t, later)), "using more is not a reset")
    expectFalse(QuotaReset.happened(used: (60, 40), at: (t, t.addingTimeInterval(30))), "a correction in the same window is not a reset")
    expectFalse(QuotaReset.happened(used: (nil, 0), at: (t, later)), "first data is not a reset")

    // 数值：没变不动，切回去原路倒回，连点很多次也落在最后那份
    let deck = RollDeck<Int>()
    deck.absorb(5, jump: false); expectEqual(deck.target, 0, "the first value just shows")
    deck.absorb(5, jump: false); expectEqual(deck.target, 0, "an unchanged refresh does not move")
    deck.absorb(8, jump: false)
    let start = deck.at(0)
    expectTrue(start == (5, 8, 0), "the first frame still shows the old value")
    expectTrue(deck.at(0.5) == (5, 8, 0.5), "then it moves to the new one")
    deck.absorb(5, jump: false); expectEqual(deck.target, 0, "going back reverses the same way")
    expectTrue(deck.at(0.5) == (8, 5, 0.5), "reversing starts from where it is")
    var p = 0.5
    for i in 0..<40 { deck.absorb(i % 7, jump: false); p += (Double(deck.target) - p) * 0.4; _ = deck.at(p) }
    deck.absorb(99, jump: false)
    expectTrue(deck.at(Double(deck.target)) == (99, 99, 1), "rapid changes land on the last value")
    deck.settle(); expectEqual(deck.faces.count, 1, "nothing old is kept at rest")
    deck.absorb(7, jump: true); expectTrue(deck.at(Double(deck.target)) == (7, 7, 1), "a quiet change is just replaced")

    // 7 根裂成 28–31 根：每根都有来处，顺序不乱，头尾对头尾
    for month in 1...31 {
        let map = BarMorph.pairs(7, month)
        expectEqual(map.count, max(7, month), "every bar has a partner")
        expectTrue(Set(map.map { $0.0 }).count == 7 && Set(map.map { $0.1 }).count == month, "no bar is left out")
        expectTrue(zip(map, map.dropFirst()).allSatisfy { $0.0 <= $1.0 && $0.1 <= $1.1 }, "bars keep their order")
        expectTrue(map.first! == (0, 0) && map.last! == (6, month - 1), "today stays today")
    }

    // 刚唤醒不补播；人自己按的照样动
    MotionGate.woke(); expectTrue(MotionGate.dataQuiet, "changes missed while asleep are not replayed")
    MotionGate.periodTapped(); expectFalse(MotionGate.dataQuiet, "a tap is always answered")
    print("PageFlowTests passed")
}
