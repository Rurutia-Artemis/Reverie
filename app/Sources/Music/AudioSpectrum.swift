import AppKit
import CoreAudio
import AudioToolbox
import Accelerate

/// 律动条的真实数据：用 Core Audio 的进程音频监听（macOS 14.2+）只听正在放歌的那个程序（网易云 / Apple Music），
/// 不听别的程序，也不录音存盘；每块音频做一次频谱，分成 N 段给律动条。第一次会弹「系统录音」授权。
final class AudioSpectrum: ObservableObject {
    /// 每根条 0…1；没在听时是空数组。
    @Published private(set) var levels: [Float] = []
    let bars: Int

    private var tapID = AudioObjectID(kAudioObjectUnknown)
    private var aggregateID = AudioObjectID(kAudioObjectUnknown)
    private var ioProc: AudioDeviceIOProcID?
    private var wanted: String?
    private let queue = DispatchQueue(label: "reverie.spectrum")

    private let n = 2048
    private let log2n: vDSP_Length
    private var fft: FFTSetup?
    // 只在串行音频队列使用；每一帧覆盖这些工作区，不重新分配。
    private var workX: [Float]
    private var workRe: [Float]
    private var workIm: [Float]
    private var workMags: [Float]
    private var window: [Float] = []
    private var ring: [Float] = []
    private var smooth: [Float] = []
    private var sampleRate: Double = 48_000
    private var lastPublish = Date.distantPast
    private var retry: Timer?
    /// 建起监听时的播放程序音频进程和输出设备；播放程序重开或换了耳机时对不上，就重建。
    private var tapped: (processes: [AudioObjectID], output: String)?
    private var health: Timer?

    /// 只听这两个播放器（和授权说明里写的一致）；别的来源一律不听。
    static let sources: Set<String> = ["com.netease.163music", "com.apple.Music"]

    /// 出图和没接音频时用的空实例（永远不听）。
    static let idle = AudioSpectrum(bars: 44)

    init(bars: Int) {
        self.bars = bars
        log2n = vDSP_Length(n.trailingZeroBitCount)
        fft = vDSP_create_fftsetup(log2n, FFTRadix(kFFTRadix2))
        workX = [Float](repeating: 0, count: n)
        workRe = [Float](repeating: 0, count: n / 2)
        workIm = [Float](repeating: 0, count: n / 2)
        workMags = [Float](repeating: 0, count: n / 2)
        window = [Float](repeating: 0, count: n)
        vDSP_hann_window(&window, vDSP_Length(n), Int32(vDSP_HANN_NORM))
        ring.reserveCapacity(n * 2)
        smooth = [Float](repeating: 0, count: bars)
    }

    deinit {
        stop()   // 停止音频回调、清空队列后再释放变换表。
        if let fft { vDSP_destroy_fftsetup(fft) }
    }

    /// 要听哪个程序（nil = 不听）。同一个程序重复调用什么都不做；建不起来（播放程序的音频进程还没起来等）每 4 秒重试。
    func listen(to source: String?) {
        let bundle = source.flatMap { Self.sources.contains($0) ? $0 : nil }
        guard bundle != wanted else { return }
        wanted = bundle
        teardown()
        attempt()
    }

    func stop() { wanted = nil; teardown() }

    private func attempt() {
        retry?.invalidate(); retry = nil
        guard let b = wanted, ioProc == nil else { return }
        if !start(b) {
            teardown()
            retry = Timer.scheduledTimer(withTimeInterval: 4, repeats: false) { [weak self] _ in self?.attempt() }
            return
        }
        health = Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { [weak self] _ in self?.checkHealth() }
    }

    private func checkHealth() {
        guard let b = wanted, let t = tapped else { return }
        let now = (Self.audioProcesses(bundlePrefix: b), Self.defaultOutputUID() ?? "")
        guard now.0 != t.processes || now.1 != t.output else { return }
        log("source or output changed; rebuilding")
        teardown()
        attempt()
    }

    private func teardown() {
        retry?.invalidate(); retry = nil
        health?.invalidate(); health = nil
        tapped = nil
        if let p = ioProc {
            AudioDeviceStop(aggregateID, p)
            AudioDeviceDestroyIOProcID(aggregateID, p)
        }
        ioProc = nil
        if aggregateID != kAudioObjectUnknown { AudioHardwareDestroyAggregateDevice(aggregateID) }
        if tapID != kAudioObjectUnknown, #available(macOS 14.2, *) { AudioHardwareDestroyProcessTap(tapID) }
        aggregateID = AudioObjectID(kAudioObjectUnknown)
        tapID = AudioObjectID(kAudioObjectUnknown)
        queue.sync { ring.removeAll(keepingCapacity: true); smooth = [Float](repeating: 0, count: bars) }
        if !levels.isEmpty { levels = [] }
    }

    // MARK: 建监听

    private func start(_ bundle: String) -> Bool {
        guard #available(macOS 14.2, *) else { log("process tap needs macOS 14.2; visualizer stays idle"); return true }
        return startTap(bundle)
    }

    @available(macOS 14.2, *)
    private func startTap(_ bundle: String) -> Bool {
        let processes = Self.audioProcesses(bundlePrefix: bundle)
        guard !processes.isEmpty, let outputUID = Self.defaultOutputUID() else {
            log("no audio process for \(bundle)"); return false
        }
        let desc = CATapDescription(stereoMixdownOfProcesses: processes)
        desc.uuid = UUID()
        desc.muteBehavior = .unmuted
        desc.isPrivate = true
        var tap = AudioObjectID(kAudioObjectUnknown)
        var err = AudioHardwareCreateProcessTap(desc, &tap)
        guard err == noErr else { log("create tap failed \(err)"); return false }
        tapID = tap

        let dict: [String: Any] = [
            kAudioAggregateDeviceNameKey: "Reverie 律动条",
            kAudioAggregateDeviceUIDKey: UUID().uuidString,
            kAudioAggregateDeviceMainSubDeviceKey: outputUID,
            kAudioAggregateDeviceIsPrivateKey: true,
            kAudioAggregateDeviceIsStackedKey: false,
            kAudioAggregateDeviceTapAutoStartKey: true,
            kAudioAggregateDeviceSubDeviceListKey: [[kAudioSubDeviceUIDKey: outputUID]],
            kAudioAggregateDeviceTapListKey: [[kAudioSubTapDriftCompensationKey: true, kAudioSubTapUIDKey: desc.uuid.uuidString]],
        ]
        var agg = AudioObjectID(kAudioObjectUnknown)
        err = AudioHardwareCreateAggregateDevice(dict as CFDictionary, &agg)
        guard err == noErr else { log("create aggregate failed \(err)"); return false }
        aggregateID = agg

        var fmt = AudioStreamBasicDescription()
        var size = UInt32(MemoryLayout<AudioStreamBasicDescription>.size)
        var addr = AudioObjectPropertyAddress(mSelector: kAudioTapPropertyFormat, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
        if AudioObjectGetPropertyData(tap, &addr, 0, nil, &size, &fmt) == noErr, fmt.mSampleRate > 0 { sampleRate = fmt.mSampleRate }
        let channels = max(1, Int(fmt.mChannelsPerFrame))

        var proc: AudioDeviceIOProcID?
        err = AudioDeviceCreateIOProcIDWithBlock(&proc, agg, queue) { [weak self] _, input, _, _, _ in
            self?.consume(input, channels: channels)
        }
        guard err == noErr, let proc else { log("create ioproc failed \(err)"); return false }
        ioProc = proc
        err = AudioDeviceStart(agg, proc)
        guard err == noErr else { log("start failed \(err)"); return false }
        tapped = (processes, outputUID)
        log("listening to \(bundle) (\(processes.count) process, \(Int(sampleRate)) Hz)")
        return true
    }

    // MARK: 频谱

    private func consume(_ list: UnsafePointer<AudioBufferList>, channels: Int) {
        let abl = UnsafeMutableAudioBufferListPointer(UnsafeMutablePointer(mutating: list))
        guard let buf = abl.first, let data = buf.mData else { return }
        let count = Int(buf.mDataByteSize) / MemoryLayout<Float>.size
        let samples = data.assumingMemoryBound(to: Float.self)
        // 交错的立体声：取各声道平均。分开存放（非交错）时 abl 有多块，只取第一块已经够看节奏。
        let ch = abl.count > 1 ? 1 : channels
        var i = 0
        while i + ch <= count {
            var s: Float = 0
            for c in 0..<ch { s += samples[i + c] }
            ring.append(s / Float(ch))
            i += ch
        }
        if ring.count > n * 2 { ring.removeFirst(ring.count - n * 2) }
        guard ring.count >= n, Date().timeIntervalSince(lastPublish) > 1.0 / 30 else { return }
        lastPublish = Date()
        analyze()
    }

    private func analyze() {
        guard let fft else { return }
        ring.withUnsafeBufferPointer { samples in
            let frame = samples.baseAddress!.advanced(by: samples.count - n)
            vDSP_vmul(frame, 1, window, 1, &workX, 1, vDSP_Length(n))
        }
        workRe.withUnsafeMutableBufferPointer { rp in
            workIm.withUnsafeMutableBufferPointer { ip in
                var split = DSPSplitComplex(realp: rp.baseAddress!, imagp: ip.baseAddress!)
                workX.withUnsafeBufferPointer { xp in
                    xp.baseAddress!.withMemoryRebound(to: DSPComplex.self, capacity: n / 2) { vDSP_ctoz($0, 2, &split, 1, vDSP_Length(n / 2)) }
                }
                vDSP_fft_zrip(fft, &split, 1, log2n, FFTDirection(FFT_FORWARD))
                vDSP_zvabs(&split, 1, &workMags, 1, vDSP_Length(n / 2))
            }
        }
        // 40 Hz – 14 kHz 按对数分段，每段取平均幅度换成分贝，-58…-8 dB 映射到 0…1。
        let binHz = sampleRate / Double(n)
        let lo = 40.0, hi = min(14_000, sampleRate / 2 - binHz)
        var out = [Float](repeating: 0, count: bars)
        for b in 0..<bars {
            let f0 = lo * pow(hi / lo, Double(b) / Double(bars)), f1 = lo * pow(hi / lo, Double(b + 1) / Double(bars))
            let i0 = max(1, Int(f0 / binHz)), i1 = max(i0 + 1, Int(f1 / binHz))
            var sum: Float = 0
            for k in i0..<min(i1, n / 2) { sum += workMags[k] }
            let avg = sum / Float(max(1, min(i1, n / 2) - i0)) / Float(n) * 4
            let db = 20 * log10(max(avg, 1e-7))
            let v = min(1, max(0, (db + 58) / 50))
            // 起得快、落得慢，看起来跟拍又不抖。
            smooth[b] = v > smooth[b] ? v * 0.75 + smooth[b] * 0.25 : smooth[b] * 0.82 + v * 0.18
            out[b] = smooth[b]
        }
        DispatchQueue.main.async { [weak self] in
            guard let self, self.ioProc != nil else { return }
            self.levels = out
        }
    }

    // MARK: Core Audio 查询

    /// 这个播放器本身在 Core Audio 里的进程对象（bundle id 完全相同；网易云和 Apple Music 都由主进程出声，不认名字相近的别的程序）。
    private static func audioProcesses(bundlePrefix: String) -> [AudioObjectID] {
        var addr = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyProcessObjectList, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
        var size: UInt32 = 0
        guard AudioObjectGetPropertyDataSize(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, &size) == noErr else { return [] }
        var ids = [AudioObjectID](repeating: 0, count: Int(size) / MemoryLayout<AudioObjectID>.size)
        guard AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, &size, &ids) == noErr else { return [] }
        return ids.filter { id in
            var a = AudioObjectPropertyAddress(mSelector: kAudioProcessPropertyBundleID, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
            var s = UInt32(MemoryLayout<CFString?>.size)
            var name: Unmanaged<CFString>?
            guard AudioObjectGetPropertyData(id, &a, 0, nil, &s, &name) == noErr, let v = name?.takeRetainedValue() as String? else { return false }
            return v == bundlePrefix
        }
    }

    private static func defaultOutputUID() -> String? {
        var addr = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDefaultOutputDevice, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
        var dev = AudioObjectID(0)
        var size = UInt32(MemoryLayout<AudioObjectID>.size)
        guard AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, &size, &dev) == noErr else { return nil }
        addr.mSelector = kAudioDevicePropertyDeviceUID
        var uid: Unmanaged<CFString>?
        size = UInt32(MemoryLayout<CFString?>.size)
        guard AudioObjectGetPropertyData(dev, &addr, 0, nil, &size, &uid) == noErr else { return nil }
        return uid?.takeRetainedValue() as String?
    }

    private func log(_ s: String) {
        try? ReverieLog.append(s, to: ReverieLog.file("spectrum"))
    }
}
