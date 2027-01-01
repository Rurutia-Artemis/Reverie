// reverie:logic
import Foundation

/// 界面语言：中文 / English。老安装没选过时是中文；全新安装第一次打开跟系统走，之后记住。所有给人看的文字写成 `L("中文", "English")`，切换后整页按 `renderKey` 重画、菜单下次打开重建。
/// 日志、歌词、歌名、命令行原文不翻。页面标题（Music / Usage / Spend）两种语言都用英文，不走 L。
enum Lang: String, CaseIterable, Identifiable {
    case zh, en
    var id: String { rawValue }
    var title: String { self == .zh ? "中文" : "English" }
    /// 全新安装第一次打开：系统是中文就用中文，其他一律英文。
    static func firstLaunch(system: [String]) -> Lang {
        guard let code = system.first?.lowercased() else { return .zh }
        return code.hasPrefix("zh") || code.hasPrefix("yue") ? .zh : .en
    }
    @TaskLocal static var parsing: Lang?
    nonisolated(unsafe) static var current = Lang.zh
}

@inline(__always) func L(_ zh: String, _ en: String) -> String { (Lang.parsing ?? Lang.current) == .en ? en : zh }
