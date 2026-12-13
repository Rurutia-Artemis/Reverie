import Foundation

func runRemoteProtocolTests() {
    var checks = 0
    func check(_ value: Bool, _ message: String) { checks += 1; expectTrue(value, "Remote: " + message) }
    func roundtrip(_ message: RemoteMessage) {
        do {
            let data = try message.encoded()
            let obj = try JSONSerialization.jsonObject(with: data) as? [String: Any]
            check(obj?["type"] as? String == message.type && obj?["v"] as? Int == 1, "每条消息带 type / v")
            check(try RemoteMessage.decode(data) == message, "\(message.type) 往返")
        } catch { check(false, "往返失败 \(error)") }
    }
    roundtrip(.hello(.init(code: "000000", device: "测试安卓")))
    let token = String(repeating: "ab", count: 32)
    roundtrip(.hello(.init(token: token, device: "Android")))
    for action in RemoteCommand.Action.allCases where action != .setCostPeriod { roundtrip(.cmd(.init(action: action, trackKey: "opaque"))) }
    for period in RemoteCommand.Period.allCases {
        let command = RemoteCommand(action: .setCostPeriod, period: period)
        roundtrip(.cmd(command))
        let data = try! RemoteMessage.cmd(command).encoded()
        let obj = try! JSONSerialization.jsonObject(with: data) as! [String: Any]
        check(obj["trackKey"] == nil && obj["period"] as? String == period.rawValue, "周期命令不依赖歌曲")
    }
    for json in [
        #"{"type":"cmd","v":1,"action":"setCostPeriod"}"#,
        #"{"type":"cmd","v":1,"action":"setCostPeriod","period":"year"}"#,
        #"{"type":"cmd","v":1,"action":"setCostPeriod","period":1}"#,
        #"{"type":"cmd","v":1,"action":"setCostPeriod","period":null}"#,
        #"{"type":"cmd","v":1,"action":"setCostPeriod","period":"week","trackKey":"opaque"}"#,
        #"{"type":"cmd","v":1,"action":"next"}"#,
        #"{"type":"cmd","v":1,"action":"next","trackKey":""}"#,
        #"{"type":"cmd","v":1,"action":"next","trackKey":"opaque","period":"week"}"#
    ] { check((try? RemoteMessage.decode(Data(json.utf8))) == nil, "拒绝非法周期/音乐命令") }
    roundtrip(.welcome(.init(token: token, macName: "Mac")))
    roundtrip(.welcome(.init(token: nil, macName: "Mac")))
    roundtrip(.reject(.init(reason: "invalidCode")))
    roundtrip(.appearance(.init(palette: .init(name: "night", isLight: false, colors: ["bg": "#000000FF"], inkScale: 1,
        glowWarm: 0.14, glowCool: 0.14, albumGlow: 1, shadow: 1, panelShadow: 0), coverTint: "normal", musicMiddle: "lyrics",
        lyricsTranslation: true, lyricsMode: false, idleShowsQuota: false, fontScheme: "alimama", fontWeightAdjust: 0,
        fontBevel: 60, japaneseFont: "Hiragino Sans")))
    roundtrip(.music(.init(phase: "track", otherAppName: nil, title: "歌", artist: "歌手", album: "专辑", albumYear: 2024,
        trackNo: 3, sourceName: "网易云音乐", sourceDot: "#E83A3AFF", elapsed: 12.5, elapsedAt: 1790000000.125,
        playing: true, playbackRate: 1, duration: 246, liked: nil, trackKey: "opaque", palette: ["glow": "#123456FF"])))
    roundtrip(.lyrics(.init(trackKey: "opaque", lines: [.init(t: 1.25, text: "歌词", tr: "翻译"), .init(t: 3, text: "无翻译", tr: nil)])))
    roundtrip(.lyrics(.init(trackKey: nil, lines: [])))
    roundtrip(.artwork(.init(trackKey: "opaque", coverJPEG: "AA==", backdropPNG: "AQ==", backdropLuminance: 0.4)))
    roundtrip(.artwork(.init(trackKey: nil, coverJPEG: nil, backdropPNG: nil, backdropLuminance: nil)))
    roundtrip(.quota(.init(status: "ok", reason: nil, cards: [
        .init(id: "claude.weekly", provider: "Claude", title: "每周", kind: "percent", used: 42, windowMinutes: 10080,
              resetsAt: 1791000000, colors: ["#FF5A36FF", "#FF9A6EFF"]),
        .init(id: "codex.credits", provider: "Codex", title: "Credits", kind: "balance", amount: 0, unit: "credits", colors: []),
        .init(id: "codex.weekly", provider: "Codex", title: "每周", kind: "missing", colors: [])],
        updatedMinutes: 2, updatedAt: 1790000000, providerUpdatedAt: ["Claude": 1790000000], staleAfter: 900,
        stale: ["Codex": 100], problems: ["Codex": "未登录"], plans: ["Claude": "Max 20x"], showUsed: false, now: 1790000120)))
    roundtrip(.quota(.init(status: "unavailable", reason: "读取中", cards: [], updatedMinutes: nil, updatedAt: nil,
        providerUpdatedAt: [:], staleAfter: 900, stale: [:], problems: [:], plans: [:], showUsed: true, now: 0)))
    roundtrip(.cost(.init(providers: [.init(name: "Claude", models: [.init(id: "test", name: "模型", usd: 1.25, tokens: 123,
        colors: ["#FF9500FF", "#FFC862FF"])], daily: [0, 1.25], total: 1.25)], period: "month", days: [20261001,20261002],
        dayLabels: ["1 日", "今天"], updatedMinutes: 1, updatedAt: 1790000000, scanning: false, now: 1790000060)))
    for json in ["{}", "{\"type\":\"hello\",\"v\":2,\"device\":\"x\"}", "{\"type\":\"unknown\",\"v\":1}",
                 "{\"type\":\"cmd\",\"v\":1,\"action\":\"delete\",\"trackKey\":\"x\"}"] {
        check((try? RemoteMessage.decode(Data(json.utf8))) == nil, "非法消息被拒")
    }
    check(RemoteAuth.validHello(.init(code: "123456", device: "安卓")), "合法配对码")
    check(RemoteAuth.validHello(.init(token: token, device: "安卓")), "合法 token")
    for hello in [RemoteHello(device: "x"), .init(code: "12345", device: "x"), .init(code: "１２３４５６", device: "x"),
                  .init(code: "123456", token: token, device: "x"), .init(code: "123456", device: " "),
                  .init(token: "bad", device: "x"), .init(code: "123456", device: String(repeating: "a", count: 101)),
                  .init(code: "123456", device: "x\ny")] { check(!RemoteAuth.validHello(hello), "非法 hello") }
    for ip in ["10.0.0.1", "172.16.0.1", "172.31.255.255", "192.168.1.2", "169.254.0.1", "127.0.0.1", "127.255.1.2",
               "::1", "0:0:0:0:0:0:0:1", "fe80::1%en0", "febf:ffff::1", "fd00::1", "fdff:ffff::1", "::ffff:192.168.1.1",
               "::ffff:7f00:1"] { check(RemoteAuth.isPrivateAddress(ip), "私网 \(ip)") }
    for ip in ["8.8.8.8", "100.64.0.1", "172.15.0.1", "172.32.0.1", "192.169.0.1", "169.253.0.1", "0.0.0.0", "::",
               "2001:db8::1", "fc00::1", "fe7f::1", "fec0::1", "ff02::1", "::ffff:8.8.8.8", "localhost", "10.bad.0.1",
               "192.168.1.256", "fd00:::1", "fd00::zz", "fd00::1:2:3:4:5:6:7:8", "fd00:1", "127.1", "10.0.0.1%en0"] {
        check(!RemoteAuth.isPrivateAddress(ip), "公网/非法 \(ip)")
    }
    check(RemoteAuth.tokenSHA256("") == "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", "SHA256 空串标准向量")
    check(RemoteAuth.tokenSHA256("abc") == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", "SHA256 abc 标准向量")
    check(RemoteAuth.tokenSHA256(String(repeating: "a", count: 1000)) == "41edece42d63e8d9bf515a9ba6932e1c20cbc9f5a5d134645adb5db1b9737ea3", "SHA256 多块标准向量")
    let device = RemoteDevice(name: "安卓", tokenSHA256: RemoteAuth.tokenSHA256(token), pairedAt: 1, lastSeen: 2)
    check(RemoteAuth.device(for: token, devices: [device]) == device, "哈希匹配设备")
    check(RemoteAuth.device(for: String(repeating: "cd", count: 32), devices: [device]) == nil, "错误 token 不匹配")
    check(RemoteAuth.validToken(RemoteAuth.token()), "生成 32 字节随机 token")
    check(RemoteAuth.validCode(RemoteAuth.pairingCode()), "生成 6 位随机配对码")
    check(RemoteAuth.equal("123456", "123456") && !RemoteAuth.equal("123456", "123457") && !RemoteAuth.equal("1", "12"), "等时比较")
    var limiter = RemotePairingLimiter()
    for n in 0..<4 { limiter.failed("a", now: Double(n)); check(!limiter.blocked("a", now: Double(n)), "不足五次不锁") }
    limiter.failed("a", now: 4)
    check(limiter.blocked("a", now: 303), "第五次后锁五分钟")
    check(!limiter.blocked("b", now: 303), "不同地址独立")
    check(!limiter.blocked("a", now: 304), "到期解锁")
    limiter.failed("a", now: 305); limiter.succeeded("a")
    for n in 0..<4 { limiter.failed("a", now: 306 + Double(n)) }
    check(!limiter.blocked("a", now: 310), "成功清零连续错误")
    print("RemoteProtocolTests passed (\(checks) checks)")
}
