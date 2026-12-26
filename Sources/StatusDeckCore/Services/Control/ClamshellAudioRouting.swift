import AppKit
import CoreAudio
import CoreGraphics
import CPrivateAPI
import IOKit
import IOKit.pwr_mgt

struct ClamshellAudioEnvironment: Equatable {
    let isLidClosed: Bool?
    let externalDisplays: Set<CGDirectDisplayID>

    static func read() -> Self {
        let root = IOServiceGetMatchingService(kIOMainPortDefault, IOServiceMatching("IOPMrootDomain"))
        var closed: Bool?
        if root != 0 {
            closed = (IORegistryEntryCreateCFProperty(root, "AppleClamshellState" as CFString,
                                                     kCFAllocatorDefault, 0)?.takeRetainedValue() as? NSNumber)?.boolValue
            IOObjectRelease(root)
        }
        var count: UInt32 = 0
        guard CGGetOnlineDisplayList(0, nil, &count) == .success, count > 0 else {
            return Self(isLidClosed: closed, externalDisplays: [])
        }
        var ids = [CGDirectDisplayID](repeating: 0, count: Int(count))
        guard CGGetOnlineDisplayList(count, &ids, &count) == .success else {
            return Self(isLidClosed: closed, externalDisplays: [])
        }
        return Self(isLidClosed: closed,
                    externalDisplays: Set(ids.prefix(Int(count)).filter { CGDisplayIsBuiltin($0) == 0 }))
    }
}

/// A docked, closed Mac should not fall back to its covered speakers. A manual
/// choice lasts until the lid or connected displays change; never fight it.
struct ClamshellAudioPolicy {
    private var environment: ClamshellAudioEnvironment?
    private var manuallySelected = false
    private var automaticTarget: AudioDeviceID?

    mutating func userSelectedOutput(in next: ClamshellAudioEnvironment) {
        updateEnvironment(next)
        manuallySelected = true
    }

    mutating func target(in next: ClamshellAudioEnvironment, outputs: [AudioOutputDevice]) -> AudioDeviceID? {
        updateEnvironment(next)
        guard next.isLidClosed == true, !next.externalDisplays.isEmpty, !manuallySelected,
              let current = outputs.first(where: \.isCurrent), current.transport == .builtIn,
              current.dataSource != .headphones, current.dataSource != .externalSpeaker else { return nil }
        // This includes a selection made in macOS after our automatic switch.
        if let automaticTarget, outputs.contains(where: { $0.id == automaticTarget }) { return nil }
        return outputs.compactMap { device -> (AudioDeviceID, Int)? in
            let priority: Int
            switch device.transport {
            case .hdmi, .displayPort: priority = 0
            case .thunderbolt: priority = 1
            case .usb: priority = 2
            case .bluetooth, .bluetoothLowEnergy: priority = 3
            default: return nil // No loopback, aggregate, AirPlay or unknown routes.
            }
            return (device.id, priority)
        }.sorted { $0.1 == $1.1 ? $0.0 < $1.0 : $0.1 < $1.1 }.first?.0
    }

    mutating func didSelectAutomatically(_ id: AudioDeviceID) { automaticTarget = id }

    mutating func systemDidWake() {
        // macOS may restore the built-in output while the dock wakes up.
        automaticTarget = nil
    }

    private mutating func updateEnvironment(_ next: ClamshellAudioEnvironment) {
        if environment != next {
            environment = next
            manuallySelected = false
            automaticTarget = nil
        }
    }
}

/// Notifications only: no background timer, DDC traffic or audio capture.
@MainActor
final class ClamshellAudioRouter {
    private let outputs: () -> [AudioOutputDevice]
    private let select: (AudioDeviceID) -> Bool
    private var policy = ClamshellAudioPolicy()
    private var work: DispatchWorkItem?
    private var wakeObserver: NSObjectProtocol?
    private var port: IONotificationPortRef?
    private var root: io_service_t = 0
    private var lidNotification: io_object_t = 0
    private var observesDisplays = false

    var observationStatus: [String: Bool] {
        ["lid": lidNotification != 0, "displays": observesDisplays, "wake": wakeObserver != nil]
    }

    init(outputs: @escaping () -> [AudioOutputDevice], select: @escaping (AudioDeviceID) -> Bool) {
        self.outputs = outputs
        self.select = select
    }

    func start() {
        root = IOServiceGetMatchingService(kIOMainPortDefault, IOServiceMatching("IOPMrootDomain"))
        if root != 0, let port = IONotificationPortCreate(kIOMainPortDefault) {
            self.port = port
            IONotificationPortSetDispatchQueue(port, .main)
            IOServiceAddInterestNotification(port, root, kIOGeneralInterest, { context, _, message, _ in
                guard message == SDClamshellStateChangeMessage(), let context else { return }
                MainActor.assumeIsolated {
                    Unmanaged<ClamshellAudioRouter>.fromOpaque(context).takeUnretainedValue().schedule()
                }
            }, Unmanaged.passUnretained(self).toOpaque(), &lidNotification)
        }
        observesDisplays = CGDisplayRegisterReconfigurationCallback(Self.displayChanged,
            Unmanaged.passUnretained(self).toOpaque()) == .success
        wakeObserver = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didWakeNotification, object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.policy.systemDidWake()
                self?.schedule(after: 2)
            }
        }
        schedule()
    }

    func stop() {
        work?.cancel()
        work = nil
        if let wakeObserver { NSWorkspace.shared.notificationCenter.removeObserver(wakeObserver) }
        wakeObserver = nil
        if observesDisplays {
            CGDisplayRemoveReconfigurationCallback(Self.displayChanged, Unmanaged.passUnretained(self).toOpaque())
            observesDisplays = false
        }
        if lidNotification != 0 { IOObjectRelease(lidNotification); lidNotification = 0 }
        if let port { IONotificationPortDestroy(port); self.port = nil }
        if root != 0 { IOObjectRelease(root); root = 0 }
    }

    func userSelectedOutput() {
        policy.userSelectedOutput(in: .read())
    }

    /// Audio devices often arrive after their display. Recheck on either event,
    /// coalescing bursts and letting the driver settle before selecting it.
    func schedule(after delay: TimeInterval = 0.75) {
        work?.cancel()
        let item = DispatchWorkItem { [weak self] in
            MainActor.assumeIsolated { self?.evaluate() }
        }
        work = item
        DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: item)
    }

    private func evaluate() {
        guard let target = policy.target(in: .read(), outputs: outputs()) else { return }
        if select(target) { policy.didSelectAutomatically(target) }
    }

    private static let displayChanged: CGDisplayReconfigurationCallBack = { _, flags, context in
        guard !flags.contains(.beginConfigurationFlag), let context else { return }
        let router = Unmanaged<ClamshellAudioRouter>.fromOpaque(context).takeUnretainedValue()
        DispatchQueue.main.async { [weak router] in router?.schedule() }
    }
}
