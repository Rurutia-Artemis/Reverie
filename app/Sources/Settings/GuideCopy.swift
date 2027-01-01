// reverie:logic 纯逻辑，单元测试会编进来，不许依赖 SwiftUI / AppKit。
import Foundation

/// 新用户引导、空状态和出错提示的文案，逐句取自定稿的文案表；名字带编号，方便和设计稿对照。
/// 一句标题说发生了什么，一句话说原因，只给一个按钮。不出现「命令行」「授权」「来源」这类词。
enum Copy {
    // 引导 · 通用
    static func g_step(n: Int) -> String { L("第 \(n) 步，共 4 步", "Step \(n) of 4") }
    static var g_skip: String { L("跳过引导", "Skip") }
    static var g_back: String { L("上一步", "Back") }
    static var g_next: String { L("下一步", "Next") }
    static var g_done: String { L("完成", "Done") }

    // 引导 1 · 选屏
    static var s1_t: String { L("用哪块屏？", "Which screen should Reverie use?") }
    static var s1_s: String { L("选中的屏会被 Reverie 铺满，别的窗口不能再放上去。以后随时能换。", "Reverie fills the screen you pick, leaving no room for other windows. Change it any time.") }
    static var s1_main: String { L("主屏", "Main screen") }
    static var s1_main_d: String { L("你正在用的这块，不会动", "The one you’re using. It stays as is.") }
    static var s1_rec: String { L("推荐", "Recommended") }
    static var s1_go: String { L("用这块屏", "Use this screen") }

    // 引导 1 · 没找到屏
    static var s1n_t: String { L("还没找到第二块屏", "No second screen yet") }
    static var s1n_s: String { L("接好以后，这里会自动出现，不用重开 Reverie。", "It shows up here once it’s connected. No need to reopen Reverie.") }
    static var s1n_r1: String { L("线插好，小屏已经亮了", "It’s plugged in and lit up") }
    static var s1n_r2: String { L("在「显示器」里设成「扩展」，不要选「镜像」", "In Displays, it’s set to extend, not mirror") }
    static var s1n_r3: String { L("靠专用软件传图的 USB 小屏，Mac 可能认不出来", "USB panels that need their own software may not be recognized") }
    static var s1n_go: String { L("打开显示器设置", "Open Displays settings") }
    static var s1n_alt: String { L("先看看预览", "Preview without a screen") }

    // 引导 1 · 镜像
    static var s1m_t: String { L("两块屏现在显示一样的画面", "Both screens show the same picture") }
    static var s1m_s: String { L("在「显示器」里把小屏的「用途」改成「扩展显示器」，Reverie 才能单独用它。", "In Displays, set the small screen to Extended display so Reverie can use it on its own.") }

    // 引导 2 · 放歌
    static var s2_t: String { L("放一首歌试试", "Play a song") }
    static var s2_s: String { L("用你平时的播放器就行，副屏会跟着变。", "Use your usual player. The second screen follows along.") }
    static var s2_wait: String { L("正在等你放歌…", "Waiting for a song…") }
    static var s2_got: String { L("认出来了", "Got it") }
    static var s2_r1: String { L("这四个直接能用", "These work right away") }
    static var s2_r1_d: String { L("网易云音乐、Apple Music、Spotify、QQ 音乐", "NetEase Music, Apple Music, Spotify, QQ Music") }
    static var s2_r2: String { L("也显示浏览器和别的应用", "Show browsers and other apps too") }
    static var s2_r2_d: String { L("网页里放的歌、视频和播客也会出现", "Songs, videos and podcasts from the web will appear") }
    static var s2_f: String { L("不听歌也行，没放歌时这块屏是一面时钟。", "No music? The screen is a clock when nothing plays.") }

    // 引导 3 · AI
    static var s3_t: String { L("要看 AI 额度和花费吗？", "Want to see AI limits and spend?") }
    static var s3_s: String { L("Reverie 会读这台电脑上已登录的工具。都没有也没关系，音乐和时钟照常用。", "Reverie reads the tools already signed in on this Mac. None? Music and the clock still work.") }
    static var s3_ok: String { L("已连上", "Connected") }
    static var s3_out: String { L("还没登录", "Not signed in") }
    static var s3_no: String { L("没装，不用管", "Not installed. Nothing to do") }
    static var s3_go: String { L("打开登录窗口", "Open sign-in") }
    static var s3_pages: String { L("显示 Usage 和 Spend 两页", "Show the Usage and Spend pages") }
    static var s3_pages_d: String { L("关掉后只留 Music，以后能在设置里打开", "Off leaves Music only. Turn it back on in Settings.") }
    static var s3_f: String { L("登录在终端窗口里进行，由你自己完成。Reverie 不会替你登录，也看不到密码。", "You sign in yourself in a Terminal window. Reverie never signs in for you or sees your password.") }

    // 引导 4 · 翻页
    static var s4_t: String { L("怎么翻页", "Turning pages") }
    static var s4_s: String { L("现在就能试，副屏会跟着翻。", "Try it now. The second screen turns as you go.") }
    static var s4_s1: String { L("现在只有 Music 一页。打开 Usage 和 Spend 后，就这样翻。", "Only Music is on for now. This is how you turn pages once Usage and Spend are on.") }
    static var s4_key: String { L("键盘", "Keyboard") }
    static var s4_key_d: String { L("在哪个软件里都能按。和别的软件冲突就换 ⌃⌥", "Works in any app. Pick ⌃⌥ if another app uses these keys") }
    static var s4_mouse: String { L("鼠标", "Mouse") }
    static var s4_mouse_d: String { L("移到副屏右上角，会落下一条栏：翻页、设置、退出。退出要按住 1 秒", "Top right of the second screen: pages, settings and quit. Hold quit for 1 second") }
    static var s4_bar: String { L("菜单栏图标", "Menu bar icon") }
    static var s4_bar_d: String { L("翻页、换主题、打开设置和退出都在这里", "Turn pages, change theme, open settings or quit") }
    static var s4_login: String { L("开机自动启动", "Launch at login") }
    static var s4_login_d: String { L("重启电脑后不用再找它", "Ready again after a restart") }
    static var s4_f: String { L("关掉窗口后 Reverie 还在。想找回设置，再打开一次 Reverie 就行。", "Reverie keeps running after you close this window. To get back to settings, just open Reverie again.") }

    // Usage · 没装
    static var u0_t: String { L("没找到 Claude Code、Codex 或 Antigravity", "No Claude Code, Codex or Antigravity found") }
    static var u0_w: String { L("装好其中一个并登录，这里会自动显示剩余额度。只用网页版或桌面版的话读不到。", "Install one and sign in. The web and desktop apps don’t count.") }
    static var u0_b: String { L("收起这一页", "Hide this page") }

    // Usage · 没登录
    static var u1_t: String { L("还没登录", "Not signed in") }
    static var u1_w: String { L("会打开一个终端窗口，由你自己登录。", "A Terminal window opens and you sign in there yourself.") }
    static var u1_b: String { L("打开登录窗口", "Open sign-in") }

    // Usage · 正在读
    static var u2_t: String { L("正在读取额度", "Reading your limits") }
    static var u2_w: String { L("通常不到半分钟。", "Usually under half a minute.") }
    static var u2_b: String { L("先看 Music", "Go to Music") }

    // Usage · 没读到
    static var u3_t: String { L("这次没取到额度", "Couldn’t read your limits") }
    static func u3_w(minutes: Int) -> String { L("可能是网络断了。\(minutes) 分钟后会自动再试。", "You may be offline. Reverie tries again in \(minutes) minutes.") }
    static var u3_b: String { L("现在再试", "Try now") }

    // Usage · 没选额度
    static var u4_t: String { L("还没选要显示的额度", "No limits selected") }
    static var u4_w: String { L("每家最多选 4 项。", "Pick up to 4 for each tool.") }
    static var u4_b: String { L("去设置里选", "Choose in Settings") }

    // Spend · 正在统计
    static var p0_t: String { L("正在统计", "Calculating") }

    // Spend · 没有记录
    static var p1_t: String { L("还没有可以统计的记录", "Nothing to count yet") }
    static var p1_w: String { L("在这台电脑上用过 Claude Code、Codex 或 Antigravity 后，花费会自动出现。", "Spend appears after you use Claude Code, Codex or Antigravity on this Mac.") }
    static var p1_b: String { L("收起这一页", "Hide this page") }

    // Spend · 有记录没读到，一个金额也没有
    static var p2_t: String { L("部分记录未读取", "Some records unavailable") }
    static var p2_w: String { L("记录可能在没接上的硬盘里。", "They may be on a drive that isn’t connected.") }
    static var p2_b: String { L("再算一次", "Count again") }

    // 屏幕断开
    static var d1_t: String { L("副屏没连上", "Second screen not connected") }
    static func d1_w(_ name: String) -> String { L("「\(name)」断开了或没通电，接回来会自动显示。", "\(name) is unplugged or off. It comes back by itself.") }
    static var d1_b: String { L("打开显示器设置", "Open Displays settings") }

    // 换了一块屏
    static func d2_t(_ name: String) -> String { L("「\(name)」没接上", "\(name) isn’t connected") }
    static func d2_w(_ name: String) -> String { L("现在接着的是「\(name)」", "\(name) is connected instead") }
    static func d2_b(_ name: String) -> String { L("改用「\(name)」", "Use \(name)") }

    // 窗口被挡住
    static func a1_t(_ app: String) -> String { L("「\(app)」被 Reverie 挡住了", "\(app) is hidden behind Reverie") }
    static var a1_b: String { L("去设置里打开自动挪窗…", "Turn On Window Moving in Settings…") }

    // 挪窗口的开关
    static var a2_t: String { L("挪开挡在后面的窗口", "Move windows out from behind Reverie") }
    static var a2_w: String { L("还差一步：在系统设置里允许 Reverie", "One more step: allow Reverie in System Settings") }
    static var a2_b: String { L("去允许", "Allow") }

    // 去开权限
    static var a3_t: String { L("在列表里找到 Reverie，打开开关", "Find Reverie in the list and turn it on") }
    static var a3_w: String { L("回来就生效。不允许也行，只是窗口要自己挪。", "It works right away. You can skip this and move windows yourself.") }
    static var a3_b: String { L("打开系统设置", "Open System Settings") }

    // 再看一遍引导
    static var x1_t: String { L("使用引导", "Setup guide") }
    static var x1_b: String { L("再看一遍", "Show again") }

    // 引导 1 · 镜像
    static var s1m_a: String { L("现在", "Now") }
    static var s1m_a_d: String { L("小屏在重复主屏", "The small screen repeats the main one") }
    static var s1m_b: String { L("改好以后", "After the change") }
    static var s1m_b_d: String { L("小屏归 Reverie 用", "The small screen belongs to Reverie") }
}
