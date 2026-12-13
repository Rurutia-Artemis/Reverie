// reverie:logic
import Foundation

enum ReverieLog {
    static let maxBytes = 2 * 1024 * 1024

    static func file(_ name: String) -> URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Logs/Reverie", isDirectory: true)
            .appendingPathComponent(name + ".log")
    }

    static func append(_ message: String, to url: URL) throws {
        let line = ISO8601DateFormatter().string(from: Date()) + " " + message + "\n"
        try append(Data(line.utf8), to: url)
    }

    /// 同一份日志由其原有的串行队列负责，轮转后只留一份旧档。
    static func append(_ data: Data, to url: URL) throws {
        guard data.count <= maxBytes else { throw CocoaError(.fileWriteOutOfSpace) }
        try rotateIfNeeded(at: url, reserving: data.count)
        let fm = FileManager.default
        guard fm.fileExists(atPath: url.path) else {
            try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try data.write(to: url, options: .atomic)
            return
        }
        let handle = try FileHandle(forWritingTo: url)
        defer { try? handle.close() }
        try handle.seekToEnd()
        try handle.write(contentsOf: data)
    }

    static func rotateIfNeeded(at url: URL, reserving bytes: Int = 0) throws {
        let fm = FileManager.default
        guard let size = (try? fm.attributesOfItem(atPath: url.path)[.size]) as? Int,
              size > maxBytes - bytes else { return }
        let archive = url.appendingPathExtension("old")
        if fm.fileExists(atPath: archive.path) { try fm.removeItem(at: archive) }
        try fm.moveItem(at: url, to: archive)
    }
}
