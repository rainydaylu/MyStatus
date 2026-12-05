import AudioToolbox
import CPrivateAPI
import Darwin
import Foundation
import StatusDeckKit

enum SoftwareVolumeMode: String, CaseIterable {
    case systemAudio, virtualDevice
    var title: String {
        switch self {
        case .systemAudio: DeckL("系统音频", "System audio")
        case .virtualDevice: DeckL("虚拟声卡", "Virtual audio device")
        }
    }
}

protocol VolumeProcessingEngine: AnyObject {
    var mode: SoftwareVolumeMode { get }
    func setGain(_ value: Float)
    func consumeInputPeak() -> Float
}

enum VirtualAudioError: Error, LocalizedError {
    case unavailable, sharedMemory, missingGuard
    case operation(String, OSStatus)
    var errorDescription: String? {
        switch self {
        case .unavailable: DeckL("请先安装虚拟声卡驱动。", "Install the virtual audio driver first.")
        case .sharedMemory: DeckL("虚拟声卡的共享音频通道尚未准备好，请重新安装驱动。", "The shared audio channel is unavailable. Reinstall the driver.")
        case .missingGuard: DeckL("缺少音频恢复辅助程序。", "The audio recovery helper is missing.")
        case let .operation(name, status): "\(name) (\(status))"
        }
    }
}

private final class VirtualAudioIO {
    let bridge: OpaquePointer
    let gain: UnsafeMutablePointer<Float>
    init(bridge: OpaquePointer, gain: Float) {
        self.bridge = bridge
        self.gain = .allocate(capacity: 1)
        self.gain.initialize(to: gain)
    }
    deinit { gain.deallocate(); sd_audio_close(bridge) }
    func fill(_ queue: AudioQueueRef, _ buffer: AudioQueueBufferRef) {
        let frames = buffer.pointee.mAudioDataBytesCapacity / 8
        sd_audio_read(bridge, buffer.pointee.mAudioData.assumingMemoryBound(to: Float.self), frames, gain.pointee)
        buffer.pointee.mAudioDataByteSize = frames * 8
        AudioQueueEnqueueBuffer(queue, buffer, 0, nil)
    }
}

/// Receives an output-only HAL device through protected shared memory. No input
/// device, microphone, process tap, network or audio file is opened here.
final class VirtualAudioEngine: VolumeProcessingEngine {
    // Engine creation/disposal is serialized on the volume control queue. Also
    // track a replacement still awaiting its main-thread completion, so rapid
    // mode changes cannot leave two consumers or restore over the newest route.
    private static weak var activeEngine: VirtualAudioEngine?
    let mode = SoftwareVolumeMode.virtualDevice
    let outputUID: String
    private let previousSystemUID: String?
    private var io: VirtualAudioIO?
    private var queue: AudioQueueRef?
    private var recovery: Process?
    private var selected = false

    init(outputUID: String, initialGain: Float, replacing requestedPrevious: VirtualAudioEngine? = nil) throws {
        let previous = Self.activeEngine ?? requestedPrevious
        guard let virtualID = VirtualAudioDevice.id(for: VirtualAudioDevice.uid),
              outputUID != VirtualAudioDevice.uid, VirtualAudioDevice.id(for: outputUID) != nil else { throw VirtualAudioError.unavailable }
        self.outputUID = outputUID
        let currentSystemUID = VirtualAudioDevice.defaultUID(system: true)
        previousSystemUID = currentSystemUID == VirtualAudioDevice.uid
            ? UserDefaults.standard.string(forKey: VirtualAudioDevice.systemKey) : currentSystemUID
        do {
            try previous?.pauseForReplacement()
            guard let bridge = sd_audio_open(getuid(), 1) else { throw VirtualAudioError.sharedMemory }
            let io = VirtualAudioIO(bridge: bridge, gain: initialGain)
            self.io = io
            var format = AudioStreamBasicDescription(mSampleRate: 48_000,
                mFormatID: kAudioFormatLinearPCM, mFormatFlags: kAudioFormatFlagIsFloat | kAudioFormatFlagIsPacked,
                mBytesPerPacket: 8, mFramesPerPacket: 1, mBytesPerFrame: 8, mChannelsPerFrame: 2,
                mBitsPerChannel: 32, mReserved: 0)
            var created: AudioQueueRef?
            let status = AudioQueueNewOutput(&format, { context, queue, buffer in
                guard let context else { return }
                Unmanaged<VirtualAudioIO>.fromOpaque(context).takeUnretainedValue().fill(queue, buffer)
            }, Unmanaged.passUnretained(io).toOpaque(), nil, nil, 0, &created)
            guard status == noErr, let created else { throw VirtualAudioError.operation("AudioQueueNewOutput", status) }
            queue = created
            var target = outputUID as CFString
            try check(AudioQueueSetProperty(created, kAudioQueueProperty_CurrentDevice, &target,
                                             UInt32(MemoryLayout<CFString>.size)), "AudioQueue output")
            for _ in 0..<4 {
                var buffer: AudioQueueBufferRef?
                try check(AudioQueueAllocateBuffer(created, 480 * 8, &buffer), "AudioQueue buffer")
                if let buffer { io.fill(created, buffer) }
            }
            try check(AudioQueueStart(created, nil), "AudioQueue start")
            guard let helper = Bundle.main.url(forAuxiliaryExecutable: "mystatus-audio-guard"),
                  FileManager.default.isExecutableFile(atPath: helper.path) else { throw VirtualAudioError.missingGuard }
            let guardProcess = Process()
            guardProcess.executableURL = helper
            guardProcess.arguments = [String(getpid()), outputUID, previousSystemUID ?? ""]
            try guardProcess.run()
            recovery = guardProcess
            UserDefaults.standard.set(outputUID, forKey: VirtualAudioDevice.targetKey)
            UserDefaults.standard.set(previousSystemUID, forKey: VirtualAudioDevice.systemKey)
            guard VirtualAudioDevice.select(virtualID) else { throw VirtualAudioError.operation("Select virtual output", -1) }
            selected = true
            if previousSystemUID == outputUID {
                guard VirtualAudioDevice.select(virtualID, system: true) else { throw VirtualAudioError.operation("Select virtual system output", -1) }
            }
            previous?.selected = false
            Self.activeEngine = self
        } catch {
            // The previous engine retains routing ownership on a failed restart.
            if previous != nil { selected = false }
            stop()
            previous?.resumeAfterFailedReplacement()
            throw error
        }
    }

    deinit { stop() }
    private func check(_ status: OSStatus, _ name: String) throws { if status != noErr { throw VirtualAudioError.operation(name, status) } }
    private func pauseForReplacement() throws {
        if let queue { try check(AudioQueuePause(queue), "Pause virtual output") }
    }
    private func resumeAfterFailedReplacement() {
        if let queue { AudioQueueStart(queue, nil) }
    }
    private func stop() {
        if Self.activeEngine === self { Self.activeEngine = nil }
        if selected { VirtualAudioDevice.restore(output: outputUID, system: previousSystemUID); selected = false }
        if let queue { AudioQueueStop(queue, true); AudioQueueDispose(queue, true); self.queue = nil }
        if let recovery, recovery.isRunning { recovery.terminate() }
        recovery = nil
        io = nil
    }
    func setGain(_ value: Float) { io?.gain.pointee = value }
    func consumeInputPeak() -> Float { io.map { sd_audio_peak($0.bridge) } ?? 0 }
    var diagnostics: (written: UInt64, consumed: UInt64, dropped: UInt64) {
        guard let io else { return (0, 0, 0) }
        return (sd_audio_written(io.bridge), sd_audio_read_count(io.bridge), sd_audio_dropped(io.bridge))
    }
}
