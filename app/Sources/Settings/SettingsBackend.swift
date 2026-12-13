// reverie:logic
import Foundation

/// 设置存储接口：正式运行读写 UserDefaults；fixture 注入纯内存实现，不落盘。
protocol SettingsBackend: AnyObject {
    func object(forKey key: String) -> Any?
    func set(_ value: Any?, forKey key: String)
}

final class UserDefaultsBackend: SettingsBackend {
    private let d = UserDefaults.standard
    func object(forKey key: String) -> Any? { d.object(forKey: key) }
    func set(_ value: Any?, forKey key: String) { d.set(value, forKey: key) }
}

final class MemoryBackend: SettingsBackend {
    private var store: [String: Any] = [:]
    func object(forKey key: String) -> Any? { store[key] }
    func set(_ value: Any?, forKey key: String) { store[key] = value }
}
