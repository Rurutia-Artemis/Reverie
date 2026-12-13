import Foundation
import CoreGraphics

func runScreenModelTests() {
    let main = DisplayInfo(id: 1, uuid: "MAIN", name: "LG ULTRAGEAR+", frame: CGRect(x: 0, y: 0, width: 3008, height: 1269), isPrimary: true)
    let wokyis = DisplayInfo(id: 2, uuid: "244BE832", name: "Wokyis", frame: CGRect(x: -1280, y: 549, width: 1280, height: 720), isPrimary: false)
    let other = DisplayInfo(id: 3, uuid: "OTHER", name: "Studio", frame: CGRect(x: 3008, y: 0, width: 1920, height: 1080), isPrimary: false)
    let wokyis2 = DisplayInfo(id: 4, uuid: "SECOND", name: "Wokyis", frame: CGRect(x: 3008, y: 0, width: 1280, height: 720), isPrimary: false)

    // 带鱼屏一次性换屏
    let bar = DisplayInfo(id: 259, uuid: "BAR", name: "USB 横向副屏", frame: CGRect(x: 3008, y: 0, width: 2304, height: 528), isPrimary: false)
    expectEqual(UltrawideMigration.target(displays: [main, bar], rememberedUUID: "244BE832"), bar, "old screen gone, one bar screen: migrate")
    expectEqual(UltrawideMigration.target(displays: [main, wokyis, bar], rememberedUUID: "244BE832"), nil, "remembered screen still present: keep it")
    expectEqual(UltrawideMigration.target(displays: [main, other], rememberedUUID: "244BE832"), nil, "no bar screen: do not guess (a smaller screen is never picked)")
    let otherBar = DisplayInfo(id: 262, uuid: "OTHERBAR", name: "Bar 1920", frame: CGRect(x: 3008, y: 0, width: 1920, height: 480), isPrimary: false)
    expectEqual(UltrawideMigration.target(displays: [main, otherBar], rememberedUUID: "244BE832"), nil, "a different bar size is not the new screen")
    let bar2 = DisplayInfo(id: 260, uuid: "BAR2", name: "USB 横向副屏", frame: CGRect(x: 5312, y: 0, width: 2304, height: 528), isPrimary: false)
    expectEqual(UltrawideMigration.target(displays: [main, bar, bar2], rememberedUUID: "244BE832"), nil, "two bar screens: do not guess")
    let sameSizeOther = DisplayInfo(id: 263, uuid: "SAMESIZE", name: "Bar 2", frame: CGRect(x: 3008, y: 0, width: 2304, height: 528), isPrimary: false)
    expectEqual(UltrawideMigration.target(displays: [main, sameSizeOther], rememberedUUID: "244BE832"), nil, "same size but a different screen name: not the new screen")
    let barMain = DisplayInfo(id: 261, uuid: "BARMAIN", name: "Bar", frame: CGRect(x: 0, y: 0, width: 2304, height: 528), isPrimary: true)
    expectEqual(UltrawideMigration.target(displays: [barMain], rememberedUUID: "244BE832"), nil, "primary bar screen is never a target")
    expectEqual(UltrawideMigration.target(displays: [main, bar], rememberedUUID: nil), nil, "nothing remembered: first-run rule applies instead")

    // 目标屏解析
    expectEqual(TargetResolver.resolve(displays: [main, wokyis], preferredUUID: "244BE832", preferredName: "Wokyis"), wokyis, "UUID hit")
    expectEqual(TargetResolver.resolve(displays: [main, wokyis], preferredUUID: "GONE", preferredName: "Wokyis"), wokyis, "UUID miss falls back to name")
    expectEqual(TargetResolver.resolve(displays: [main, other], preferredUUID: "244BE832", preferredName: "Wokyis"), nil, "remembered screen missing: never another screen")
    expectEqual(TargetResolver.resolve(displays: [main, other, wokyis], preferredUUID: nil, preferredName: ""), wokyis, "first run: smallest non-primary display")
    expectEqual(TargetResolver.resolve(displays: [main, other], preferredUUID: nil, preferredName: ""), other, "first run with one external display")
    expectEqual(TargetResolver.resolve(displays: [main], preferredUUID: nil, preferredName: "Wokyis"), nil, "no target never returns main")
    expectEqual(TargetResolver.resolve(displays: [main, wokyis2, wokyis], preferredUUID: nil, preferredName: "Wokyis"), wokyis, "same-name screens pick lowest id")
    expectEqual(TargetResolver.resolve(displays: [main, wokyis2, wokyis], preferredUUID: "SECOND", preferredName: "Wokyis"), wokyis2, "UUID beats name order")
    let mainNamedWokyis = DisplayInfo(id: 1, uuid: "244BE832", name: "Wokyis", frame: main.frame, isPrimary: true)
    expectEqual(TargetResolver.resolve(displays: [mainNamedWokyis], preferredUUID: "244BE832", preferredName: "Wokyis"), nil, "primary display is never a target")

    // 状态机
    var sm = WindowStateMachine()
    expectEqual(sm.handle(.displaysChanged(target: wokyis)), [.show(frame: wokyis.frame), .status(nil)], "connect shows on target")
    expectEqual(sm.handle(.selfCheck(frameOK: true, visible: true)), [], "healthy self check does nothing")
    expectEqual(sm.handle(.selfCheck(frameOK: false, visible: true)), [.show(frame: wokyis.frame)], "bad frame re-shows in takeover")
    // 挪不走的窗口（显示桌面时被推到副屏的窗口等）：只提示，Reverie 不藏、照样盖在上面。
    expectEqual(sm.handle(.stuckChanged(apps: ["TestWindows"])), [.status("副屏上有挪不走的窗口，被盖住了：TestWindows")], "stuck window only notes")
    expectEqual(sm.mode, .takeover(frame: wokyis.frame), "stuck window never hides Reverie")
    expectEqual(sm.handle(.stuckChanged(apps: ["TestWindows"])), [], "same stuck list does nothing")
    expectEqual(sm.handle(.selfCheck(frameOK: false, visible: false)), [.show(frame: wokyis.frame)], "self check re-shows even with stuck window")
    expectEqual(sm.handle(.repin), [.show(frame: wokyis.frame), .status("副屏上有挪不走的窗口，被盖住了：TestWindows")], "repin keeps the note")
    expectEqual(sm.handle(.displaysChanged(target: wokyis)), [.show(frame: wokyis.frame), .status("副屏上有挪不走的窗口，被盖住了：TestWindows")], "wake reposition shows")
    expectEqual(sm.handle(.stuckChanged(apps: [])), [.status(nil)], "clean target clears the note")
    expectEqual(sm.handle(.displaysChanged(target: nil)), [.hide, .status("副屏未连接")], "disconnect hides")
    expectEqual(sm.handle(.selfCheck(frameOK: false, visible: false)), [], "missing target never shows")
    expectEqual(sm.handle(.stuckChanged(apps: ["X"])), [], "missing target outranks stuck")
    expectEqual(sm.mode, .targetMissing, "still missing")
    _ = sm.handle(.stuckChanged(apps: []))
    expectEqual(sm.handle(.displaysChanged(target: wokyis)), [.show(frame: wokyis.frame), .status(nil)], "reconnect shows again")
    expectEqual(sm.handle(.repin), [.show(frame: wokyis.frame), .status(nil)], "repin in takeover re-shows")
    expectEqual(WindowMode.targetMissing.missingTargetStatus(remoteEnabled: false, remoteListening: false, remoteStatus: "未开启"), "副屏未连接", "missing display remote disabled")
    expectEqual(WindowMode.targetMissing.missingTargetStatus(remoteEnabled: true, remoteListening: true, remoteStatus: "局域网服务已开启"), "副屏未连接，安卓推送运行中", "missing display remote listening")
    expectEqual(WindowMode.targetMissing.missingTargetStatus(remoteEnabled: true, remoteListening: false, remoteStatus: "启动失败"), "副屏未连接，安卓推送启动失败", "listener failure is not reported running")
    expectEqual(sm.mode.missingTargetStatus(remoteEnabled: true, remoteListening: true, remoteStatus: ""), nil, "reconnected display clears headless status")
    print("ScreenModelTests passed")
}
