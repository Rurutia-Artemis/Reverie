// reverie:logic 纯逻辑，单元测试会编进来，不许依赖 SwiftUI / AppKit。
import Foundation
import CryptoKit

/// 分块读 JSONL；每块结束释放解析临时对象，不把已读文件内容留在内存。
enum JSONLReader {
    static let chunkSize = 4 << 20
    static let maxLineSize = 16 << 20
    static let emptyHash: UInt64 = 14695981039346656037

    /// 只查新块里的换行。超长行只投影计价字段；不能投影的完整行通知调用方，半行不推进位置。
    static func read(url: URL, from offset: Int, upTo end: Int? = nil, chunkSize: Int = chunkSize,
                     fingerprint: Fingerprint? = nil, onOversize: ((Int) -> Void)? = nil, body: ([Data]) -> Void) -> Int? {
        guard offset >= 0, chunkSize > 0, (end ?? offset) >= offset,
              let h = try? FileHandle(forReadingFrom: url) else { return nil }
        defer { try? h.close() }
        do { try h.seek(toOffset: UInt64(offset)) } catch { return nil }
        var position = offset
        var cursor = offset
        var pending = Data()
        var projection: CostProjection?
        var dropping = false
        while cursor < (end ?? Int.max) {
            do {
                let count = min(chunkSize, (end ?? Int.max) - cursor)
                let done = try autoreleasepool {
                    guard let chunk = try h.read(upToCount: count), !chunk.isEmpty else { return true }
                    var lines: [Data] = []
                    var start = chunk.startIndex
                    while start < chunk.endIndex {
                        let newline = chunk.withUnsafeBytes { (bytes: UnsafeRawBufferPointer) -> Int? in
                            let base = bytes.baseAddress!
                            let i = start - chunk.startIndex
                            guard let hit = memchr(base + i, 0x0A, bytes.count - i) else { return nil }
                            return chunk.startIndex + base.distance(to: UnsafeRawPointer(hit))
                        }
                        let stop = newline ?? chunk.endIndex
                        if !dropping {
                            let segment = chunk[start..<stop]
                            if projection == nil, segment.count <= maxLineSize - pending.count {
                                // 整行在当前块内时直接用切片，跨块只保留独立的尾巴。
                                if pending.isEmpty, newline != nil { pending = segment }
                                else {
                                    // 跨块长行反复扩容会让分配器滞留大量不同尺寸的大块。
                                    // 只在长行首次跨过半块时预留统一上限，普通短行不付这笔开销。
                                    let threshold = JSONLReader.chunkSize / 2
                                    if pending.count <= threshold, pending.count + segment.count > threshold {
                                        pending.reserveCapacity(maxLineSize)
                                    }
                                    pending.append(contentsOf: segment)
                                }
                            } else {
                                if projection == nil {
                                    projection = CostProjection()
                                    dropping = !projection!.compact(&pending)
                                }
                                if dropping || !projection!.append(segment, to: &pending) {
                                    pending = Data()
                                    dropping = true
                                }
                            }
                        }
                        guard let newline else { break }
                        if dropping || projection?.finished == false {
                            onOversize?(position)
                        } else if projection != nil, (try? JSONSerialization.jsonObject(with: pending)) == nil {
                            onOversize?(position)
                        } else if !pending.isEmpty {
                            lines.append(pending)
                        }
                        projection = nil
                        pending = Data()
                        dropping = false
                        start = newline + 1
                        position = cursor + (start - chunk.startIndex)
                    }
                    fingerprint?.consume(chunk, completeBytes: max(0, position - cursor))
                    body(lines)
                    cursor += chunk.count
                    return false
                }
                if done { break }
            } catch { return nil }
        }
        // 扫描以采集到的文件长度为边界；中途变短或无法读满，不能提交部分结果。
        if let end, cursor != end { return nil }
        return position
    }

    /// 一次读同时解析并校验原始字节。跨块半行参与后续计算，但落盘的指纹只到最后一个换行。
    final class Fingerprint {
        private var running = SHA256()
        private var committed = SHA256()
        var digest: Data { Data(committed.finalize()) }

        fileprivate func consume(_ bytes: Data, completeBytes: Int) {
            if completeBytes > 0 {
                running.update(data: bytes.prefix(completeBytes))
                committed = running
            }
            if completeBytes < bytes.count { running.update(data: bytes.dropFirst(completeBytes)) }
        }

        /// 追加前仍核对整个历史前缀，防止中段改写。只有从旧缓存迁移的文件兼算一次 FNV。
        static func prefix(url: URL, through end: Int, legacy: UInt64? = nil) -> (hash: Fingerprint, matchesLegacy: Bool)? {
            guard end >= 0, let file = try? FileHandle(forReadingFrom: url) else { return nil }
            defer { try? file.close() }
            let hash = Fingerprint()
            var fnv = emptyHash
            var remaining = end
            do {
                while remaining > 0 {
                    let count = try autoreleasepool {
                        guard let bytes = try file.read(upToCount: min(remaining, chunkSize)), !bytes.isEmpty else { return 0 }
                        hash.running.update(data: bytes)
                        if legacy != nil {
                            bytes.withUnsafeBytes { (buffer: UnsafeRawBufferPointer) in
                                for byte in buffer { fnv = (fnv ^ UInt64(byte)) &* 1099511628211 }
                            }
                        }
                        return bytes.count
                    }
                    guard count > 0 else { return nil }
                    remaining -= count
                }
                hash.committed = hash.running
                return (hash, legacy == fnv)
            } catch { return nil }
        }
    }

    /// 流式验证整行的 JSON 语法，只留下 CostParse 读取的对象路径和标量。
    private struct CostProjection {
        private enum Scope {
            case root, message, usage, payload, info, lastUsage, scalar, discard

            func child(_ key: String) -> Scope? {
                switch (self, key) {
                case (.root, "message"): return .message
                case (.root, "payload"): return .payload
                case (.message, "usage"): return .usage
                case (.payload, "info"): return .info
                case (.info, "last_token_usage"): return .lastUsage
                case (.root, "timestamp"), (.root, "requestId"), (.root, "type"),
                     (.message, "id"), (.message, "model"), (.payload, "type"), (.payload, "model"),
                     (.usage, "input_tokens"), (.usage, "output_tokens"),
                     (.usage, "cache_creation_input_tokens"), (.usage, "cache_read_input_tokens"),
                     (.lastUsage, "input_tokens"), (.lastUsage, "output_tokens"),
                     (.lastUsage, "cached_input_tokens"), (.lastUsage, "cache_write_input_tokens"):
                    return .scalar
                default: return nil
                }
            }

            var keepsKeys: Bool { self != .discard && self != .scalar }
        }

        private enum Phase {
            case firstKey, key, colon, member, objectEnd
            case firstElement, element, arrayEnd
        }

        private struct Container {
            let scope: Scope
            let emits: Bool
            var phase: Phase
            var fields: Set<String> = []
            var member: Scope = .discard
        }

        private enum Number {
            case sign, zero, integer, point, fraction, exponent, exponentSign, exponentDigits
            var complete: Bool { self == .zero || self == .integer || self == .fraction || self == .exponentDigits }

            func next(_ byte: UInt8) -> Number? {
                switch (self, byte) {
                case (.sign, 0x30): return .zero
                case (.sign, 0x31...0x39), (.integer, 0x30...0x39): return .integer
                case (.zero, 0x2E), (.integer, 0x2E): return .point
                case (.point, 0x30...0x39), (.fraction, 0x30...0x39): return .fraction
                case (.zero, 0x45), (.zero, 0x65), (.integer, 0x45), (.integer, 0x65),
                     (.fraction, 0x45), (.fraction, 0x65): return .exponent
                case (.exponent, 0x2B), (.exponent, 0x2D): return .exponentSign
                case (.exponent, 0x30...0x39), (.exponentSign, 0x30...0x39), (.exponentDigits, 0x30...0x39):
                    return .exponentDigits
                default: return nil
                }
            }
        }

        private enum Token {
            case none, key, string, number(Number), literal([UInt8], Int)
        }

        private static let literalLimit = 1024
        private static let trueBytes: [UInt8] = [0x74, 0x72, 0x75, 0x65]
        private static let falseBytes: [UInt8] = [0x66, 0x61, 0x6C, 0x73, 0x65]
        private static let nullBytes: [UInt8] = [0x6E, 0x75, 0x6C, 0x6C]

        private var stack: [Container] = []
        private var token = Token.none
        private var started = false
        private var retainsToken = false
        private var literal: [UInt8] = []
        private var longString = false
        private var escaped = false
        private var hexDigits = 0
        private var utf8Remaining = 0
        private var utf8Range: ClosedRange<UInt8> = 0x80...0xBF

        var finished: Bool {
            if case .none = token { return started && stack.isEmpty }
            return false
        }

        mutating func compact(_ data: inout Data) -> Bool {
            // 输出不会超出已读位置；同一状态接着处理下一个分块，不另存 16 MiB 原文。
            let size = data.withUnsafeMutableBytes { (buffer: UnsafeMutableRawBufferPointer) -> Int? in
                var output = 0
                for index in buffer.indices {
                    let byte = buffer[index]
                    guard consume(byte, emit: {
                        guard output <= index else { return false }
                        buffer[output] = $0
                        output += 1
                        return true
                    }) else { return nil }
                }
                return output
            }
            guard let size else { return false }
            data.removeLast(data.count - size)
            return true
        }

        mutating func append(_ chunk: Data, to output: inout Data) -> Bool {
            chunk.withUnsafeBytes { (bytes: UnsafeRawBufferPointer) in
                for byte in bytes {
                    guard consume(byte, emit: {
                        guard output.count < JSONLReader.maxLineSize else { return false }
                        output.append($0)
                        return true
                    }) else { return false }
                }
                return true
            }
        }

        private mutating func consume(_ byte: UInt8, emit: (UInt8) -> Bool) -> Bool {
            switch token {
            case .key: return stringByte(byte, isKey: true, emit: emit)
            case .string: return stringByte(byte, isKey: false, emit: emit)
            case .literal(let bytes, let index):
                guard byte == bytes[index], !retainsToken || emit(byte) else { return false }
                token = index + 1 == bytes.count ? .none : .literal(bytes, index + 1)
                return true
            case .number(let number):
                if let next = number.next(byte) {
                    token = .number(next)
                    return !retainsToken || emit(byte)
                }
                guard number.complete else { return false }
                token = .none
            case .none: break
            }

            if byte == 0x20 || byte == 0x09 || byte == 0x0D { return true }
            guard let index = stack.indices.last else {
                guard !started, byte == 0x7B else { return false }
                started = true
                return startValue(byte, scope: .root, emit: emit)
            }

            switch (stack[index].phase, byte) {
            case (.firstKey, 0x7D), (.objectEnd, 0x7D), (.firstElement, 0x5D), (.arrayEnd, 0x5D):
                let container = stack.removeLast()
                return !container.emits || emit(byte)
            case (.firstKey, 0x22), (.key, 0x22):
                token = .key
                retainsToken = stack[index].scope.keepsKeys
                return true
            case (.colon, 0x3A):
                stack[index].phase = .member
                return stack[index].member == .discard || emit(byte)
            case (.member, _):
                stack[index].phase = .objectEnd
                return startValue(byte, scope: stack[index].member, emit: emit)
            case (.firstElement, _), (.element, _):
                stack[index].phase = .arrayEnd
                return startValue(byte, scope: .discard, emit: emit)
            case (.objectEnd, 0x2C):
                stack[index].phase = .key
                return true
            case (.arrayEnd, 0x2C):
                stack[index].phase = .element
                return true
            default: return false
            }
        }

        private mutating func startValue(_ byte: UInt8, scope: Scope, emit: (UInt8) -> Bool) -> Bool {
            retainsToken = scope != .discard
            switch byte {
            case 0x7B, 0x5B:
                // 额外限制嵌套深度，让恶意输入也无法用栈撑满内存。
                guard stack.count < 4096 else { return false }
                let array = byte == 0x5B
                stack.append(Container(scope: array ? .discard : scope, emits: retainsToken,
                                       phase: array ? .firstElement : .firstKey))
            case 0x22: token = .string
            case 0x2D: token = .number(.sign)
            case 0x30: token = .number(.zero)
            case 0x31...0x39: token = .number(.integer)
            case 0x74: token = .literal(Self.trueBytes, 1)
            case 0x66: token = .literal(Self.falseBytes, 1)
            case 0x6E: token = .literal(Self.nullBytes, 1)
            default: return false
            }
            return !retainsToken || emit(byte)
        }

        private mutating func stringByte(_ byte: UInt8, isKey: Bool, emit: (UInt8) -> Bool) -> Bool {
            if utf8Remaining > 0 {
                guard utf8Range.contains(byte) else { return false }
                utf8Remaining -= 1
                utf8Range = 0x80...0xBF
            } else if hexDigits > 0 {
                switch byte {
                case 0x30...0x39, 0x41...0x46, 0x61...0x66: hexDigits -= 1
                default: return false
                }
            } else if escaped {
                escaped = false
                switch byte {
                case 0x22, 0x2F, 0x5C, 0x62, 0x66, 0x6E, 0x72, 0x74: break
                case 0x75: hexDigits = 4
                default: return false
                }
            } else {
                switch byte {
                case 0x22:
                    defer {
                        token = .none
                        literal.removeAll(keepingCapacity: true)
                        longString = false
                    }
                    if isKey { return finishKey(emit: emit) }
                    return !retainsToken || (literal.allSatisfy(emit) && emit(byte))
                case 0x5C: escaped = true
                case 0x20...0x7F: break
                case 0xC2...0xDF: utf8Remaining = 1
                case 0xE0: utf8Remaining = 2; utf8Range = 0xA0...0xBF
                case 0xE1...0xEC, 0xEE...0xEF: utf8Remaining = 2
                case 0xED: utf8Remaining = 2; utf8Range = 0x80...0x9F
                case 0xF0: utf8Remaining = 3; utf8Range = 0x90...0xBF
                case 0xF1...0xF3: utf8Remaining = 3
                case 0xF4: utf8Remaining = 3; utf8Range = 0x80...0x8F
                default: return false
                }
            }
            if retainsToken && !longString {
                if literal.count < Self.literalLimit { literal.append(byte) }
                else { longString = true; literal.removeAll(keepingCapacity: true) }
            }
            return true
        }

        private mutating func finishKey(emit: (UInt8) -> Bool) -> Bool {
            let index = stack.count - 1
            stack[index].phase = .colon
            stack[index].member = .discard
            guard retainsToken, !longString else { return true }
            let key: String
            if literal.contains(0x5C) {
                var quoted = Data([0x22])
                quoted.append(contentsOf: literal)
                quoted.append(0x22)
                guard let decoded = (try? JSONSerialization.jsonObject(with: quoted, options: .fragmentsAllowed)) as? String else {
                    return false
                }
                key = decoded
            } else {
                key = String(decoding: literal, as: UTF8.self)
            }
            guard let scope = stack[index].scope.child(key) else { return true }
            let first = stack[index].fields.isEmpty
            guard stack[index].fields.insert(key).inserted else { return false }
            stack[index].member = scope
            return (first || emit(0x2C)) && emit(0x22) && key.utf8.allSatisfy(emit) && emit(0x22)
        }
    }
}

extension JSONLReader {
    /// 仅同名跨根会话走这里。两个副本都续写时，只认最后一条逐字节相同的完整行。
    static func sharedPrefix(_ left: URL, _ right: URL, through end: Int) -> Int? {
        guard let a = try? FileHandle(forReadingFrom: left) else { return nil }
        defer { try? a.close() }
        guard let b = try? FileHandle(forReadingFrom: right) else { return nil }
        defer { try? b.close() }
        var offset = 0, boundary = 0
        do {
            while offset < end {
                let matches = try autoreleasepool { () throws -> Bool in
                    let n = min(chunkSize, end - offset)
                    guard let x = try a.read(upToCount: n), let y = try b.read(upToCount: n),
                          x.count == n, y.count == n else { throw CocoaError(.fileReadUnknown) }
                    let length = x == y ? n : (0..<n).first { x[$0] != y[$0] } ?? n
                    if let i = x.prefix(length).lastIndex(of: 10) { boundary = offset + i + 1 }
                    offset += n
                    return length == n
                }
                if !matches { break }
            }
            return boundary
        } catch { return nil }
    }
}
