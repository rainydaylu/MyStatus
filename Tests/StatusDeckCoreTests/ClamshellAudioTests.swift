import CoreAudio
import Testing
@testable import StatusDeckCore

@Suite struct ClamshellAudioTests {
    private let docked = ClamshellAudioEnvironment(isLidClosed: true, externalDisplays: [10])
    private func speaker(_ source: AudioOutputDataSource? = .internalSpeaker) -> AudioOutputDevice {
        AudioOutputDevice(id: 1, name: "MacBook Speakers", isCurrent: true, transport: .builtIn, dataSource: source)
    }
    private func device(_ id: AudioDeviceID, _ transport: AudioOutputTransport, current: Bool = false) -> AudioOutputDevice {
        AudioOutputDevice(id: id, name: "External", isCurrent: current, transport: transport)
    }

    @Test func closedDockedMacUsesTheDisplayBeforeOtherConnectedAudio() {
        var policy = ClamshellAudioPolicy()
        #expect(policy.target(in: docked, outputs: [speaker(), device(2, .bluetooth), device(3, .usb), device(4, .displayPort)]) == 4)
    }

    @Test func openLidUnknownLidAndNoDisplayDoNotChangeAudio() {
        for state in [ClamshellAudioEnvironment(isLidClosed: false, externalDisplays: [10]),
                      ClamshellAudioEnvironment(isLidClosed: nil, externalDisplays: [10]),
                      ClamshellAudioEnvironment(isLidClosed: true, externalDisplays: [])] {
            var policy = ClamshellAudioPolicy()
            #expect(policy.target(in: state, outputs: [speaker(), device(2, .hdmi)]) == nil)
        }
    }

    @Test func selectedHeadphonesAndOtherExternalOutputsAreKept() {
        for output in [speaker(.headphones), speaker(.externalSpeaker), device(2, .bluetooth, current: true),
                       device(2, .usb, current: true), device(2, .virtual, current: true)] {
            var policy = ClamshellAudioPolicy()
            #expect(policy.target(in: docked, outputs: [output, device(3, .hdmi)]) == nil)
        }
    }

    @Test func noPhysicalOutputDoesNotSelectALoopbackOrInventAnOutput() {
        var policy = ClamshellAudioPolicy()
        #expect(policy.target(in: docked, outputs: [speaker(), device(2, .virtual), device(3, .aggregate), device(4, .airPlay)]) == nil)
        #expect(policy.target(in: docked, outputs: [speaker()]) == nil)
        #expect(policy.target(in: docked, outputs: [device(2, .hdmi)]) == nil)
    }

    @Test func usbAndBluetoothAreFallbacksForDisplaysWithoutAudio() {
        var policy = ClamshellAudioPolicy()
        #expect(policy.target(in: docked, outputs: [speaker(), device(2, .bluetooth), device(3, .usb)]) == 3)
        #expect(policy.target(in: docked, outputs: [speaker(), device(2, .bluetooth)]) == 2)
    }

    @Test func displayCanArriveBeforeItsAudioDevice() {
        var policy = ClamshellAudioPolicy()
        #expect(policy.target(in: docked, outputs: [speaker()]) == nil)
        #expect(policy.target(in: docked, outputs: [speaker(), device(2, .hdmi)]) == 2)
    }

    @Test func manualChoiceInMyStatusLastsUntilTheNextDockingTransition() {
        var policy = ClamshellAudioPolicy()
        let outputs = [speaker(), device(2, .hdmi)]
        policy.userSelectedOutput(in: docked)
        #expect(policy.target(in: docked, outputs: outputs) == nil)
        let open = ClamshellAudioEnvironment(isLidClosed: false, externalDisplays: [10])
        #expect(policy.target(in: open, outputs: outputs) == nil)
        #expect(policy.target(in: docked, outputs: outputs) == 2)
        policy.userSelectedOutput(in: docked)
        #expect(policy.target(in: .init(isLidClosed: true, externalDisplays: [11]), outputs: outputs) == 2)
    }

    @Test func successfulSwitchDoesNotFightAUserSwitchBackInMacOS() {
        var policy = ClamshellAudioPolicy()
        let outputs = [speaker(), device(2, .hdmi)]
        #expect(policy.target(in: docked, outputs: outputs) == 2)
        policy.didSelectAutomatically(2)
        #expect(policy.target(in: docked, outputs: outputs) == nil)
        #expect(policy.target(in: .init(isLidClosed: true, externalDisplays: []), outputs: outputs) == nil)
        #expect(policy.target(in: docked, outputs: outputs) == 2)
    }

    @Test func removedAutomaticTargetCanFallBackToAnotherExternalDevice() {
        var policy = ClamshellAudioPolicy()
        _ = policy.target(in: docked, outputs: [speaker(), device(2, .hdmi)])
        policy.didSelectAutomatically(2)
        #expect(policy.target(in: docked, outputs: [speaker(), device(3, .usb)]) == 3)
    }

    @Test func wakeCanRepairAMacOSFallbackToTheBuiltInOutput() {
        var policy = ClamshellAudioPolicy()
        let outputs = [speaker(), device(2, .hdmi)]
        _ = policy.target(in: docked, outputs: outputs)
        policy.didSelectAutomatically(2)
        policy.systemDidWake()
        #expect(policy.target(in: docked, outputs: outputs) == 2)
    }

    @Test func wakeKeepsAnExplicitChoiceMadeInMyStatus() {
        var policy = ClamshellAudioPolicy()
        policy.userSelectedOutput(in: docked)
        policy.systemDidWake()
        #expect(policy.target(in: docked, outputs: [speaker(), device(2, .hdmi)]) == nil)
    }
}
