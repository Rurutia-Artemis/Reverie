// reverie:logic 纯逻辑，单元测试会编进来，不许依赖 SwiftUI / AppKit。
import Foundation

/// 最小的 protobuf wire 解码：只够读 Antigravity 会话库里的用量记录。
/// 遇到截断、越界或不认识的 wire type 就停下，已经读到的字段照样返回，不崩溃。
struct ProtoField {
    enum Value { case varint(UInt64), bytes(Data), fixed(UInt64) }
    let number: Int
    let value: Value
}

struct ProtoMessage {
    let fields: [ProtoField]

    init(_ data: Data) {
        var out: [ProtoField] = []
        let b = [UInt8](data)
        var i = 0
        func varint() -> UInt64? {
            var r: UInt64 = 0, shift: UInt64 = 0
            while i < b.count, shift < 64 {
                let c = b[i]; i += 1
                r |= UInt64(c & 0x7F) << shift
                if c < 0x80 { return r }
                shift += 7
            }
            return nil
        }
        loop: while i < b.count {
            guard let key = varint(), key >> 3 > 0 else { break }
            let number = Int(key >> 3)
            switch key & 7 {
            case 0:
                guard let v = varint() else { break loop }
                out.append(ProtoField(number: number, value: .varint(v)))
            case 2:
                guard let l = varint(), l <= UInt64(b.count - i) else { break loop }
                out.append(ProtoField(number: number, value: .bytes(Data(b[i..<(i + Int(l))]))))
                i += Int(l)
            case 1:
                guard i + 8 <= b.count else { break loop }
                var v: UInt64 = 0
                for k in 0..<8 { v |= UInt64(b[i + k]) << UInt64(8 * k) }
                out.append(ProtoField(number: number, value: .fixed(v))); i += 8
            case 5:
                guard i + 4 <= b.count else { break loop }
                var v: UInt64 = 0
                for k in 0..<4 { v |= UInt64(b[i + k]) << UInt64(8 * k) }
                out.append(ProtoField(number: number, value: .fixed(v))); i += 4
            default:
                break loop
            }
        }
        fields = out
    }

    /// 第一个叫这个号的子消息（length-delimited 当作消息解）。
    func message(_ n: Int) -> ProtoMessage? { messages(n).first }
    func messages(_ n: Int) -> [ProtoMessage] {
        fields.compactMap { f in
            if f.number == n, case .bytes(let d) = f.value { return ProtoMessage(d) }
            return nil
        }
    }
    func string(_ n: Int) -> String? {
        for f in fields where f.number == n { if case .bytes(let d) = f.value { return String(data: d, encoding: .utf8) } }
        return nil
    }
    func int(_ n: Int) -> Int? {
        for f in fields where f.number == n { if case .varint(let v) = f.value { return Int(truncatingIfNeeded: v) } }
        return nil
    }
}
