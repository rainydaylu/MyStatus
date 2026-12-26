import AppKit
import Carbon
import Testing
@testable import StatusDeckCore

@Suite struct KeyboardSafetyTests {
    private func key(_ code: Int, down: Bool = true) throws -> CGEvent {
        let event = try #require(CGEvent(keyboardEventSource: nil, virtualKey: CGKeyCode(code), keyDown: down))
        event.flags = []
        event.location = CGPoint(x: 20, y: 20)
        return event
    }

    private var external: MediaKeyTapRouting.Display {
        .init(id: 20, bounds: CGRect(x: 0, y: 0, width: 100, height: 100), builtIn: false, apple: false)
    }

    @Test func returnLettersArrowsAndCommandShortcutsAlwaysPassThrough() throws {
        var filter = MediaKeyTapFilter()
        filter.routing = .init(displays: [external], volume: true)
        for code in [kVK_Return, kVK_ANSI_KeypadEnter, kVK_ANSI_A, kVK_ANSI_V, kVK_Delete, kVK_LeftArrow, kVK_Escape] {
            for down in [true, false] {
                let event = try key(code, down: down)
                let original = event.timestamp
                let consumed = filter.consumes(event.type, event: event, isOnline: { _ in true })
                #expect(!consumed)
                #expect(event.getIntegerValueField(.keyboardEventKeycode) == code)
                #expect(event.timestamp == original)
            }
        }
        let shortcut = try key(kVK_F1)
        shortcut.flags = .maskCommand
        let shortcutConsumed = filter.consumes(.keyDown, event: shortcut, isOnline: { _ in true })
        #expect(!shortcutConsumed)
    }

    @Test func disconnectedDisplayCannotConsumeFunctionKeysFromACachedRoute() throws {
        var filter = MediaKeyTapFilter()
        filter.routing.displays = [external]
        #expect(!filter.consumes(.keyDown, event: try key(kVK_F1), isOnline: { _ in false }))
        #expect(filter.consumes(.keyDown, event: try key(kVK_F1), isOnline: { _ in true }))
        // Always pair the consumed down, even when a display disappears before up.
        #expect(filter.consumes(.keyUp, event: try key(kVK_F1, down: false), isOnline: { _ in false }))
        #expect(!filter.consumes(.keyUp, event: try key(kVK_F1, down: false), isOnline: { _ in false }))
    }

    @Test func routingMatchesTheExistingExternalDisplayPreference() {
        let apple = MediaKeyTapRouting.Display(id: 10, bounds: CGRect(x: 100, y: 0, width: 100, height: 100), builtIn: false, apple: true)
        var route = MediaKeyTapRouting(displays: [apple, external], preferExternal: true)
        #expect(route.takes(.brightnessDown, media: true, location: CGPoint(x: 120, y: 20), isOnline: { _ in true }))
        route.preferExternal = false
        #expect(!route.takes(.brightnessDown, media: true, location: CGPoint(x: 120, y: 20), isOnline: { _ in true }))
        #expect(route.takes(.brightnessDown, media: false, location: CGPoint(x: 120, y: 20), isOnline: { _ in true }))
        route.standardKeys = false
        #expect(!route.takes(.brightnessDown, media: false, location: CGPoint(x: 20, y: 20), isOnline: { _ in true }))
        #expect(!route.takes(.soundUp, media: true, location: .zero))
        route.volume = true
        #expect(route.takes(.soundDown, media: true, location: .zero))
    }

    @Test func consumedFunctionKeyReleaseIsPairedEvenIfModifiersChange() throws {
        var filter = MediaKeyTapFilter()
        filter.routing.displays = [external]
        let down = filter.consumes(.keyDown, event: try key(kVK_F1), isOnline: { _ in true })
        let up = try key(kVK_F1, down: false)
        up.flags = .maskCommand
        let release = filter.consumes(.keyUp, event: up, isOnline: { _ in true })
        #expect(down && release)
    }

    @Test func defaultBrightnessRoutingFollowsThePointerInsteadOfPreferringAnExternalDisplay() {
        let builtIn = MediaKeyTapRouting.Display(id: 10, bounds: CGRect(x: 100, y: 0, width: 100, height: 100), builtIn: true, apple: true)
        let route = MediaKeyTapRouting(displays: [builtIn, external])
        // On the built-in display, its native media brightness key stays native.
        #expect(!route.takes(.brightnessDown, media: true, location: CGPoint(x: 120, y: 20), isOnline: { _ in true }))
        // Move to the external screen: the same key now controls that screen.
        #expect(route.takes(.brightnessDown, media: true, location: CGPoint(x: 20, y: 20), isOnline: { _ in true }))
        #expect(!route.takes(.brightnessDown, media: true, location: CGPoint(x: 20, y: 20), isOnline: { $0 == 10 }))
    }

    @MainActor @Test func ordinaryTypingCanBeAnsweredWhileTheMainActorIsOccupied() throws {
        let finished = DispatchSemaphore(value: 0)
        DispatchQueue.global(qos: .userInteractive).async {
            guard let event = CGEvent(keyboardEventSource: nil, virtualKey: CGKeyCode(kVK_Return), keyDown: true) else { return }
            var filter = MediaKeyTapFilter()
            if !filter.consumes(.keyDown, event: event) { finished.signal() }
        }
        // Blocking this actor deliberately: an event callback that syncs back to
        // it would deadlock or time out here instead of passing Return through.
        #expect(finished.wait(timeout: .now() + 1) == .success)
    }

    @Test func renamedLegacyPreviewIsRecognizedAndFuturePreviewsAreReadOnly() {
        #expect(AppInstanceIdentity.belongsToMyStatus(bundleID: "local.statusdeck.marketing-preview", executableName: "mystatus-render"))
        #expect(AppInstanceIdentity.belongsToMyStatus(bundleID: nil, executableName: "mystatus-render"))
        #expect(!AppInstanceIdentity.belongsToMyStatus(bundleID: "com.apple.finder", executableName: "Finder"))
        #expect(AppInstanceIdentity.isPreview(bundleID: "local.statusdeck.marketing-preview", declaredPreview: false))
        #expect(AppInstanceIdentity.isPreview(bundleID: "local.statusdeck.app", declaredPreview: true))
        #expect(!AppInstanceIdentity.isPreview(bundleID: "local.statusdeck.app", declaredPreview: false))
    }
}
