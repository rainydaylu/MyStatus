import CoreAudio
import Foundation

enum VirtualAudioDevice {
    static let uid = "local.statusdeck.virtual-audio.v1"
    static let targetKey = "audio.virtual.targetUID"
    static let systemKey = "audio.virtual.systemUID"
    static func address(_ selector: AudioObjectPropertySelector) -> AudioObjectPropertyAddress {
        .init(mSelector: selector, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
    }
    static func number(_ object: AudioObjectID, _ selector: AudioObjectPropertySelector) -> UInt32? {
        var a = address(selector), value: UInt32 = 0, size = UInt32(MemoryLayout<UInt32>.size)
        guard AudioObjectGetPropertyData(object, &a, 0, nil, &size, &value) == noErr else { return nil }
        return value
    }
    static func string(_ object: AudioObjectID, _ selector: AudioObjectPropertySelector) -> String? {
        var a = address(selector), value: Unmanaged<CFString>?, size = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
        guard AudioObjectGetPropertyData(object, &a, 0, nil, &size, &value) == noErr else { return nil }
        return value?.takeRetainedValue() as String?
    }
    static func devices() -> [AudioDeviceID] {
        var a = address(kAudioHardwarePropertyDevices), size: UInt32 = 0
        guard AudioObjectGetPropertyDataSize(AudioObjectID(kAudioObjectSystemObject), &a, 0, nil, &size) == noErr else { return [] }
        var values = [AudioDeviceID](repeating: 0, count: Int(size) / MemoryLayout<AudioDeviceID>.size)
        let status = values.withUnsafeMutableBytes {
            AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &a, 0, nil, &size, $0.baseAddress!)
        }
        return status == noErr ? values : []
    }
    static func id(for uid: String) -> AudioDeviceID? { devices().first { string($0, kAudioDevicePropertyDeviceUID) == uid } }
    static func defaultUID(system: Bool = false) -> String? {
        number(AudioObjectID(kAudioObjectSystemObject), system ? kAudioHardwarePropertyDefaultSystemOutputDevice : kAudioHardwarePropertyDefaultOutputDevice)
            .flatMap { string($0, kAudioDevicePropertyDeviceUID) }
    }
    @discardableResult static func select(_ id: AudioDeviceID, system: Bool = false) -> Bool {
        var a = address(system ? kAudioHardwarePropertyDefaultSystemOutputDevice : kAudioHardwarePropertyDefaultOutputDevice), value = id
        return AudioObjectSetPropertyData(AudioObjectID(kAudioObjectSystemObject), &a, 0, nil,
                                          UInt32(MemoryLayout<AudioDeviceID>.size), &value) == noErr
    }
    static var isReady: Bool { id(for: uid) != nil }
    static var isSelected: Bool { defaultUID() == uid }
    static func restore(output: String, system: String?) {
        func fallback() -> AudioDeviceID? {
            if let target = id(for: output) { return target }
            return devices().first {
                number($0, kAudioDevicePropertyTransportType) == kAudioDeviceTransportTypeBuiltIn
                    && string($0, kAudioDevicePropertyDeviceUID)?.contains("Speaker") == true
            }
        }
        // A user selection made while we were running always wins.
        if defaultUID() == uid, let target = fallback() { select(target) }
        if defaultUID(system: true) == uid, let target = system.flatMap({ id(for: $0) }) ?? fallback() { select(target, system: true) }
    }
}
