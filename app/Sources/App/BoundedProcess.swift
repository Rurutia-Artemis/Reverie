// reverie:logic
import Foundation
import Darwin

/// 单次命令的标准输出。读端非阻塞；子进程退出后，即使它的后代留着管道也不等 EOF。
enum BoundedProcess {
    enum Failure: Error, Equatable { case timeout, outputLimit, pipe }
    struct Output {
        let data: Data
        let status: Int32
    }

    static func read(_ process: Process, timeout: TimeInterval, maxBytes: Int) throws -> Output {
        let pipe = Pipe()
        process.standardOutput = pipe
        let handle = pipe.fileHandleForReading
        let fd = handle.fileDescriptor
        defer { try? handle.close() }
        guard fcntl(fd, F_SETFL, O_NONBLOCK) >= 0 else { throw Failure.pipe }
        var bytes = Data()
        var chunk = [UInt8](repeating: 0, count: 64 << 10)
        let deadline = DispatchTime.now() + timeout
        try process.run()
        defer {
            if process.isRunning {
                process.terminate()
                if process.isRunning { kill(process.processIdentifier, SIGKILL) }
            }
        }
        var reachedEOF = false
        while DispatchTime.now() < deadline {
            if !reachedEOF {
                let n = chunk.withUnsafeMutableBytes { Darwin.read(fd, $0.baseAddress, $0.count) }
                if n > 0 {
                    guard n <= maxBytes - bytes.count else { throw Failure.outputLimit }
                    bytes.append(contentsOf: chunk.prefix(n))
                    continue
                }
                if n == 0 { reachedEOF = true }
                else if errno == EINTR { continue }
                else if errno != EAGAIN && errno != EWOULDBLOCK { throw Failure.pipe }
            }
            if !process.isRunning {
                // 进程结束时最后一次写入可能晚于上面的 EAGAIN；再读一次，不等继承管道的进程。
                if !reachedEOF {
                    while DispatchTime.now() < deadline {
                        let n = chunk.withUnsafeMutableBytes { Darwin.read(fd, $0.baseAddress, $0.count) }
                        if n <= 0 { break }
                        guard n <= maxBytes - bytes.count else { throw Failure.outputLimit }
                        bytes.append(contentsOf: chunk.prefix(n))
                    }
                }
                return Output(data: bytes, status: process.terminationStatus)
            }
            // EOF 后只等进程退出；仍有管道时等数据，避免空转。
            let left = deadline.uptimeNanoseconds - min(deadline.uptimeNanoseconds, DispatchTime.now().uptimeNanoseconds)
            let ms = Int32(min(20, (left + 999_999) / 1_000_000))
            if reachedEOF { _ = Darwin.poll(nil, 0, ms) }
            else {
                var input = pollfd(fd: fd, events: Int16(POLLIN), revents: 0)
                _ = Darwin.poll(&input, 1, ms)
            }
        }
        throw Failure.timeout
    }
}
