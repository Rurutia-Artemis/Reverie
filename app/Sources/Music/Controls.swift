import Foundation

// MARK: - Playback controls via MediaRemote adapter
enum Controls {
    enum Command: Int { case playPause = 2, next = 4, previous = 5 }

    static func send(_ command: Command) {
        run(Config.perl, [Config.script, Config.framework, "send", String(command.rawValue)])
    }
    private static func run(_ path: String, _ args: [String]) {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: path)
        p.arguments = args
        p.standardOutput = FileHandle.nullDevice
        p.standardError = FileHandle.nullDevice
        try? p.run()
    }
}
