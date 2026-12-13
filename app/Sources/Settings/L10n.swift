// reverie:logic
import Foundation

/// 界面语言：中文（默认）/ English。所有给人看的文字写成 `L("中文", "English")`，切换后整页按 `renderKey` 重画、菜单下次打开重建。
/// 日志、歌词、歌名、命令行原文不翻。页面标题（Music / Usage / Spend）两种语言都用英文，不走 L。
enum Lang: String, CaseIterable, Identifiable {
    case zh, en
    var id: String { rawValue }
    var title: String { self == .zh ? "中文" : "English" }
    @TaskLocal static var parsing: Lang?
    nonisolated(unsafe) static var current = Lang.zh
}

@inline(__always) func L(_ zh: String, _ en: String) -> String { (Lang.parsing ?? Lang.current) == .en ? en : zh }
