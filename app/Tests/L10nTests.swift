import Foundation

/// 界面语言：L() 按 Lang.current 取中文或英文；纯逻辑里生成的额度项名字跟着语言走。
func runL10nTests() {
    let saved = Lang.current
    defer { Lang.current = saved }
    Lang.current = .zh
    expectEqual(L("额度", "Usage"), "额度", "zh picks Chinese")
    expectEqual(QuotaParse.windowKind(provider: .codex, minutes: 300)?.title, "5 小时", "zh five-hour title")
    expectEqual(QuotaParse.windowKind(provider: .codex, minutes: 1440)?.title, "1 天", "zh day window")
    Lang.current = .en
    expectEqual(L("额度", "Usage"), "Usage", "en picks English")
    expectEqual(QuotaParse.windowKind(provider: .codex, minutes: 300)?.title, "5 hours", "en five-hour title")
    expectEqual(QuotaParse.windowKind(provider: .codex, minutes: 10080)?.title, "Weekly", "en weekly title")
    expectEqual(QuotaParse.windowKind(provider: .codex, minutes: 120)?.title, "2 hours", "en hour window")
    expectEqual(Lang.allCases.map(\.title), ["中文", "English"], "picker shows each language in itself")
    print("L10nTests passed")
}
