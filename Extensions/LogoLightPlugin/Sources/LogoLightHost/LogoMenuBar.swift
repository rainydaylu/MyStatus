import AppKit
import Combine
import StatusDeckKit

/// The host places this model beside its main icon and readouts. Only changes to
/// configuration or connection state redraw it; light animation never does.
@MainActor final class LogoMenuBarController: NSObject {
    let item = DeckMenuBarItem()
    private weak var runtime: LogoRuntime?
    private var changes: AnyCancellable?
    var isVisible: Bool { changes != nil && runtime?.settings.showMenuBar == true }

    init(runtime: LogoRuntime) {
        self.runtime = runtime
        super.init()
        item.menuProvider = { [weak self] in self?.makeMenu() ?? NSMenu() }
        changes = runtime.$settings.combineLatest(runtime.$active, runtime.$supported)
            .receive(on: DispatchQueue.main)
            .sink { [weak self] _ in self?.sync() }
        sync()
    }

    func stop() {
        changes = nil
        item.menuProvider = nil
    }

    private func sync() {
        guard let runtime else { return }
        let on = runtime.settings.enabled && runtime.active
        item.image = LogoMenuBarIcon.image(on: on, mode: runtime.settings.mode)
        let state = runtime.settings.enabled ? DeckL("已开启", "On") : DeckL("已关闭", "Off")
        item.accessibilityLabel = DeckL("标志灯光 · ", "Logo light · ") + state + " · " + runtime.settings.mode.title
    }

    func makeMenu() -> NSMenu {
        let menu = NSMenu(title: DeckL("标志灯光", "Logo light"))
        menu.autoenablesItems = false
        guard let runtime else { return menu }
        let power = NSMenuItem(title: DeckL("开启标志灯光", "Enable logo light"), action: #selector(togglePower), keyEquivalent: "")
        power.target = self
        power.state = runtime.settings.enabled ? .on : .off
        power.isEnabled = runtime.active
        menu.addItem(power)
        menu.addItem(.separator())
        for mode in LogoMode.allCases {
            let item = NSMenuItem(title: mode.title, action: #selector(selectMode(_:)), keyEquivalent: "")
            item.target = self
            item.representedObject = mode.rawValue
            item.state = runtime.settings.mode == mode ? .on : .off
            item.isEnabled = runtime.active
            item.image = NSImage(systemSymbolName: mode.symbol, accessibilityDescription: nil)
            item.image?.size = NSSize(width: 16, height: 16)
            menu.addItem(item)
        }
        menu.addItem(.separator())
        let settings = NSMenuItem(title: DeckL("详细设置…", "Detailed settings…"), action: #selector(openSettings), keyEquivalent: "")
        settings.target = self
        menu.addItem(settings)
        return menu
    }

    @objc private func togglePower() { runtime?.settings.enabled.toggle() }

    @objc private func selectMode(_ sender: NSMenuItem) {
        guard let raw = sender.representedObject as? String, let mode = LogoMode(rawValue: raw), let runtime else { return }
        var settings = runtime.settings
        settings.mode = mode
        settings.enabled = true
        runtime.settings = settings
    }

    @objc private func openSettings() { runtime?.openSettings() }
}

@MainActor enum LogoMenuBarIcon {
    static func image(on: Bool, mode: LogoMode) -> NSImage {
        let bulb = NSImage(systemSymbolName: on ? "lightbulb.fill" : "lightbulb", accessibilityDescription: nil)?
            .withSymbolConfiguration(.init(pointSize: 14, weight: .medium))
        let name: String
        switch mode {
        case .steady: name = "sun.max.fill"
        case .music: name = "music.note"
        case .agents: name = "terminal.fill"
        case .trackpad: name = "hand.point.up.left.fill"
        case .typing: name = "keyboard.fill"
        default: name = mode.symbol
        }
        let badge = NSImage(systemSymbolName: name, accessibilityDescription: nil)?
            .withSymbolConfiguration(.init(pointSize: 7, weight: .semibold))
        bulb?.cacheMode = .never; badge?.cacheMode = .never
        let size = NSSize(width: 22, height: 22)
        let result = NSImage(size: size)
        result.cacheMode = .never
        for scale in [1, 2, 3] {
            guard let bitmap = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: 22 * scale, pixelsHigh: 22 * scale,
                bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0) else { continue }
            bitmap.size = size
            guard let context = NSGraphicsContext(bitmapImageRep: bitmap) else { continue }
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = context
            context.cgContext.clear(NSRect(origin: .zero, size: size))
            bulb?.draw(at: NSPoint(x: 1, y: 1), from: .zero, operation: .sourceOver, fraction: on ? 1 : 0.65)
            if let badge {
                let origin = NSPoint(x: 9, y: (6 - badge.size.height / 2).rounded())
                let halo = NSRect(origin: origin, size: badge.size).insetBy(dx: -1, dy: -1)
                let radius: CGFloat = mode == .steady ? halo.height / 2 : 2
                NSColor.black.setFill()
                NSGraphicsContext.saveGraphicsState()
                context.cgContext.setBlendMode(.destinationOut)
                NSBezierPath(roundedRect: halo, xRadius: radius, yRadius: radius).fill()
                NSGraphicsContext.restoreGraphicsState()
                badge.draw(at: origin, from: .zero, operation: .sourceOver, fraction: 1)
            }
            NSGraphicsContext.restoreGraphicsState()
            result.addRepresentation(bitmap)
        }
        result.isTemplate = true
        return result
    }
}
