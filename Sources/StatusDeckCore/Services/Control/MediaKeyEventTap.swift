import AppKit
import Carbon
import CoreGraphics

enum BrightnessKeyPreference {
    static let key = "keys.preferExternal"
    static let defaultPreferExternal = false

    static func prefersExternal(in defaults: UserDefaults = .standard) -> Bool {
        defaults.object(forKey: key) as? Bool ?? defaultPreferExternal
    }
}

/// Immutable routing facts prepared on the UI thread. The event thread must never
/// wait for AppKit, DDC, a volume engine, or a SwiftUI redraw to decide pass-through.
struct MediaKeyTapRouting {
    struct Display {
        let id: CGDirectDisplayID
        let bounds: CGRect
        let builtIn: Bool
        let apple: Bool
    }
    var displays: [Display] = []
    var preferExternal = BrightnessKeyPreference.defaultPreferExternal
    var standardKeys = true
    var volume = false

    func takes(_ key: MediaKeyController.Key, media: Bool, location: CGPoint,
               isOnline: (CGDirectDisplayID) -> Bool = { CGDisplayIsOnline($0) != 0 }) -> Bool {
        guard key.isBrightness else { return volume }
        let online = displays.filter { isOnline($0.id) }
        let pointer = online.first(where: { $0.bounds.contains(location) })
        let selected = preferExternal && pointer?.apple != false
            ? online.first(where: { !$0.builtIn && !$0.apple }) ?? pointer : pointer
        guard let target = selected else { return false }
        return media ? !target.apple : standardKeys
    }
}

/// State belongs exclusively to the event thread, apart from replacing `routing`
/// under its owner's lock. No key is synthesized or reposted here.
struct MediaKeyTapFilter {
    var routing = MediaKeyTapRouting()
    private var consumed = Set<Int32>()
    private var fnDown = false

    mutating func consumes(_ type: CGEventType, event: CGEvent,
                          isOnline: (CGDirectDisplayID) -> Bool = { CGDisplayIsOnline($0) != 0 }) -> Bool {
        if type == .flagsChanged {
            if event.getIntegerValueField(.keyboardEventKeycode) == Int64(kVK_Function) {
                fnDown = event.flags.contains(.maskSecondaryFn)
            }
            return false
        }
        // In particular Return, letters, arrows and editing shortcuts never enter
        // AppKit or the UI queue, even if the UI thread is completely occupied.
        if type == .keyDown || type == .keyUp {
            let code = event.getIntegerValueField(.keyboardEventKeycode)
            guard code == kVK_F1 || code == kVK_F2 else { return false }
            if type == .keyUp {
                let key = code == kVK_F1 ? MediaKeyController.Key.brightnessDown : .brightnessUp
                // A modifier or setting can change while the key is held.
                return consumed.remove(key.rawValue) != nil
            }
        }
        guard let press = MediaKeyController.decode(event) else { return false }
        if !press.isKeyDown { return consumed.remove(press.key.rawValue) != nil }
        guard !(press.key.isBrightness && (fnDown || CGEventSource.keyState(.hidSystemState, key: CGKeyCode(kVK_Function)))),
              routing.takes(press.key, media: type != .keyDown, location: event.location, isOnline: isOnline) else { return false }
        consumed.insert(press.key.rawValue)
        return true
    }
}

/// A dedicated run loop answers Quartz immediately. Handled media actions are
/// queued asynchronously; ordinary typing has no dependency on the main loop.
final class MediaKeyEventTap: @unchecked Sendable {
    private let lock = NSLock()
    private var filter = MediaKeyTapFilter()
    private var stopped = false
    private var runLoop: CFRunLoop?
    private var ports: [CFMachPort] = [] // event thread only
    private let eventHandler: (CGEventType, CGEvent) -> Void
    private let activeChanged: (Bool) -> Void

    init(routing: MediaKeyTapRouting, eventHandler: @escaping (CGEventType, CGEvent) -> Void,
         activeChanged: @escaping (Bool) -> Void) {
        filter.routing = routing
        self.eventHandler = eventHandler
        self.activeChanged = activeChanged
    }

    func update(_ routing: MediaKeyTapRouting) {
        lock.lock(); filter.routing = routing; lock.unlock()
    }

    func start() {
        let thread = Thread { [self] in run() }
        thread.name = "MyStatus media-key event loop"
        thread.qualityOfService = .userInteractive
        thread.start()
    }

    func stop() {
        lock.lock(); stopped = true; let loop = runLoop; lock.unlock()
        if let loop { CFRunLoopStop(loop); CFRunLoopWakeUp(loop) }
    }

    func restore() {
        lock.lock(); let loop = stopped ? nil : runLoop; lock.unlock()
        guard let loop else { return }
        CFRunLoopPerformBlock(loop, CFRunLoopMode.commonModes.rawValue) { [weak self] in self?.enablePorts() }
        CFRunLoopWakeUp(loop)
    }

    private func enablePorts() {
        lock.lock(); let enabled = !stopped; lock.unlock()
        guard enabled else { return }
        for port in ports where !CGEvent.tapIsEnabled(tap: port) { CGEvent.tapEnable(tap: port, enable: true) }
        activeChanged(ports.contains { CGEvent.tapIsEnabled(tap: $0) })
    }

    private func run() {
        let loop = CFRunLoopGetCurrent()!
        lock.lock(); let shouldStart = !stopped; runLoop = loop; lock.unlock()
        guard shouldStart else { return }
        var sources: [CFRunLoopSource] = []
        let mask = CGEventMask(1 << 14) | CGEventMask(1 << CGEventType.keyDown.rawValue)
            | CGEventMask(1 << CGEventType.keyUp.rawValue) | CGEventMask(1 << CGEventType.flagsChanged.rawValue)
        for location in [CGEventTapLocation.cghidEventTap, .cgSessionEventTap] {
            guard let port = CGEvent.tapCreate(tap: location, place: .headInsertEventTap, options: .defaultTap,
                eventsOfInterest: mask, callback: { _, type, event, context in
                    guard let context else { return Unmanaged.passUnretained(event) }
                    return Unmanaged<MediaKeyEventTap>.fromOpaque(context).takeUnretainedValue().receive(type, event)
                }, userInfo: Unmanaged.passUnretained(self).toOpaque()) else { continue }
            guard let source = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, port, 0) else {
                CFMachPortInvalidate(port); continue
            }
            ports.append(port); sources.append(source)
            CFRunLoopAddSource(loop, source, .commonModes)
        }
        enablePorts()
        lock.lock(); let shouldRun = !stopped; lock.unlock()
        if shouldRun && !ports.isEmpty { CFRunLoopRun() }
        for port in ports { CGEvent.tapEnable(tap: port, enable: false); CFMachPortInvalidate(port) }
        for source in sources { CFRunLoopRemoveSource(loop, source, .commonModes) }
        ports.removeAll()
        lock.lock(); runLoop = nil; lock.unlock()
    }

    private func receive(_ type: CGEventType, _ event: CGEvent) -> Unmanaged<CGEvent>? {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            lock.lock()
            var replacement = MediaKeyTapFilter()
            replacement.routing = filter.routing
            filter = replacement
            lock.unlock()
            enablePorts()
            return Unmanaged.passUnretained(event)
        }
        lock.lock()
        let consume = !stopped && filter.consumes(type, event: event)
        lock.unlock()
        if consume, let copy = event.copy() { eventHandler(type, copy) }
        return consume ? nil : Unmanaged.passUnretained(event)
    }
}
