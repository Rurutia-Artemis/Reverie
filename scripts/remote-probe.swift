#!/usr/bin/env swift
import Foundation

// 用法：swift scripts/remote-probe.swift [host] [port] --code 000000 [--count 7] [--cmd playPause]
// --save-token /path 与 --token-file /path 只用于本机自测，避免把 token 写进终端记录。
let args = Array(CommandLine.arguments.dropFirst())
func option(_ key: String) -> String? {
    guard let i = args.firstIndex(of: key), i + 1 < args.count else { return nil }
    return args[i + 1]
}
var positional: [String] = []
var i = 0
while i < args.count {
    if args[i].hasPrefix("--") { i += 2 }
    else { positional.append(args[i]); i += 1 }
}
let host = positional.first ?? "127.0.0.1"
let port = positional.count > 1 ? positional[1] : "47800"
let limit = Int(option("--count") ?? "7") ?? 7
let code = option("--code")
let token = option("--token") ?? option("--token-file").flatMap { try? String(contentsOfFile: $0, encoding: .utf8).trimmingCharacters(in: .whitespacesAndNewlines) }
let action = option("--cmd")
guard (code != nil) != (token != nil), limit > 0, let portNumber = Int(port), (1...65535).contains(portNumber),
      action == nil || ["playPause", "next", "prev", "like"].contains(action!) else {
    fputs("用法：swift scripts/remote-probe.swift [host] [port] --code 123456 或 --token ... [--count N] [--cmd playPause|next|prev|like]\n", stderr)
    exit(2)
}
let endpointHost = host.contains(":") && !host.hasPrefix("[") ? "[\(host)]" : host
guard let url = URL(string: "ws://\(endpointHost):\(portNumber)/ws") else { exit(2) }
let session = URLSession(configuration: .ephemeral)
let socket = session.webSocketTask(with: url)
socket.resume()
let timeout = Int(option("--timeout") ?? "20") ?? 20
DispatchQueue.global().asyncAfter(deadline: .now() + .seconds(max(1, timeout))) {
    fputs("失败：等待消息超时\n", stderr); socket.cancel(with: .goingAway, reason: nil); session.invalidateAndCancel(); exit(2)
}
Task {
    do {
        var hello: [String: Any] = ["type": "hello", "v": 1, "device": "Reverie 自测客户端"]
        hello["code"] = code; hello["token"] = token
        let data = try JSONSerialization.data(withJSONObject: hello, options: [.sortedKeys])
        try await socket.send(.string(String(decoding: data, as: UTF8.self)))
        var sentCommand = false
        for n in 1...limit {
            let raw = try await socket.receive()
            let data: Data
            switch raw {
            case .string(let s): data = Data(s.utf8)
            case .data(let d): data = d
            @unknown default: throw NSError(domain: "Probe", code: 1)
            }
            guard let msg = try JSONSerialization.jsonObject(with: data) as? [String: Any], let type = msg["type"] as? String,
                  msg["v"] as? Int == 1 else { throw NSError(domain: "Probe", code: 2) }
            var summary = ""
            switch type {
            case "welcome":
                summary = "macName=\(msg["macName"] ?? "") token=\(msg["token"] == nil ? "复用" : "已收到")"
                if let path = option("--save-token"), let value = msg["token"] as? String {
                    try Data(value.utf8).write(to: URL(fileURLWithPath: path), options: [.atomic])
                    try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: path)
                }
            case "reject": summary = "reason=\(msg["reason"] ?? "")"
            case "appearance": summary = "font=\(msg["fontScheme"] ?? "") coverTint=\(msg["coverTint"] ?? "")"
            case "music": summary = "phase=\(msg["phase"] ?? "") title=\(msg["title"] ?? "") playing=\(msg["playing"] ?? "") elapsed=\(msg["elapsed"] ?? "")"
            case "lyrics": summary = "lines=\((msg["lines"] as? [Any])?.count ?? 0)"
            case "artwork": summary = "coverBase64=\((msg["coverJPEG"] as? String)?.count ?? 0) backdropBase64=\((msg["backdropPNG"] as? String)?.count ?? 0)"
            case "quota": summary = "status=\(msg["status"] ?? "") cards=\((msg["cards"] as? [Any])?.count ?? 0) plans=\(msg["plans"] ?? "")"
            case "cost": summary = "period=\(msg["period"] ?? "") providers=\((msg["providers"] as? [Any])?.count ?? 0) days=\((msg["days"] as? [Any])?.count ?? 0)"
            default: break
            }
            print("\(n). \(type) v=1 \(summary)")
            if type == "reject" { socket.cancel(with: .normalClosure, reason: nil); session.invalidateAndCancel(); exit(3) }
            if type == "music", let action, !sentCommand, let key = option("--track-key") ?? msg["trackKey"] as? String {
                let command: [String: Any] = ["type": "cmd", "v": 1, "action": action, "trackKey": key]
                let encoded = try JSONSerialization.data(withJSONObject: command)
                try await socket.send(.string(String(decoding: encoded, as: UTF8.self)))
                sentCommand = true; print("已发送 cmd action=\(action)（Mac 日志为接收证据）")
            }
        }
        if action != nil && !sentCommand { throw NSError(domain: "Probe: 当前没有可控制歌曲", code: 3) }
        socket.cancel(with: .normalClosure, reason: nil); session.finishTasksAndInvalidate(); exit(0)
    } catch {
        fputs("失败：\(error)\n", stderr); socket.cancel(with: .goingAway, reason: nil); session.invalidateAndCancel(); exit(2)
    }
}
dispatchMain()
