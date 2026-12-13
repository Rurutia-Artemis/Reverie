import Foundation

// MARK: - Playback controls via MediaRemote adapter
enum Controls {
    static func togglePlay() { send(2) }
    static func next() { send(4) }
    static func previous() { send(5) }
    static func send(_ id: Int) { run(Config.perl, [Config.script, Config.framework, "send", String(id)]) }
    private static func run(_ path: String, _ args: [String]) {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: path)
        p.arguments = args
        p.standardOutput = FileHandle.nullDevice
        p.standardError = FileHandle.nullDevice
        try? p.run()
    }
}
