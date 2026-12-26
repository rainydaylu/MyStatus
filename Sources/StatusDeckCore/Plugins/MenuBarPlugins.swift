import AppKit
import Combine
import StatusDeckKit
import SwiftUI

// MARK: - Three-in-one icon

/// Status Trio's idea of one icon carrying three states: battery in the ring,
/// connection in the middle, volume in the dots along the bottom. This is a
/// separate, much smaller drawing than its configurable renderer.
final class TrioIconPlugin: BuiltInPlugin {
    static let id = "com.statusdeck.trioicon"
    private let item = DeckMenuBarItem()
    private var cancellables: Set<AnyCancellable> = []
    private var lastContent: TrioIconRenderer.Content?

    init(services: SharedServices) {
        super.init(manifest: PluginManifest(
            id: Self.id,
            name: "三合一状态图标",
            summary: "一个菜单栏图标同时显示电池、Wi-Fi 和音量。在图标上滚动可以调音量。",
            symbol: "circle.dashed",
            category: .menuBar,
            enabledByDefault: true,
            sortOrder: 900
        ), services: services)
    }

    override var menuBarItem: DeckMenuBarItem? { item }

    override func didActivate() {
        services.store.sampler.setInterest(owner: manifest.id, always: [.battery])
        services.wifi.poller.set(owner: manifest.id, interval: 15)
        services.audio.poller.set(owner: manifest.id, interval: 2)
        services.displays.refreshIfStale()

        item.onScroll = { [weak self] delta in
            guard let self, let next = self.services.sound.nudge(by: delta) else { return }
            self.host?.showLevel(symbol: next == 0 ? "speaker.slash.fill" : "speaker.wave.2.fill", value: next, title: self.services.audio.currentOutput?.name)
        }

        // Each source publishes before its value changes, so drawing waits a turn.
        let changes: [AnyPublisher<Void, Never>] = [
            services.store.objectWillChange.eraseToAnyPublisher(),
            services.wifi.objectWillChange.eraseToAnyPublisher(),
            services.sound.objectWillChange.eraseToAnyPublisher()
        ]
        Publishers.MergeMany(changes)
            .receive(on: DispatchQueue.main)
            .sink { [weak self] in
                MainActor.assumeIsolated { self?.redraw() }
            }
            .store(in: &cancellables)
        redraw()
    }

    override func willDeactivate() {
        cancellables.removeAll()
        lastContent = nil
        item.onScroll = nil
        services.store.sampler.removeInterest(owner: manifest.id)
        services.wifi.poller.set(owner: manifest.id, interval: nil)
        services.audio.poller.set(owner: manifest.id, interval: nil)
    }

    private func redraw() {
        let battery = services.store.snapshot.battery
        let wifi = services.wifi.state
        let content = TrioIconRenderer.Content(
            batteryPercent: battery.isPresent ? battery.percent : nil,
            isCharging: battery.isCharging,
            isPluggedIn: battery.isExternalPowerConnected,
            isLowPower: battery.isLowPowerMode,
            isWiFiOn: wifi.isPoweredOn,
            wifiBars: wifi.bars,
            volume: services.sound.volume ?? 0,
            isMuted: services.sound.isMuted
        )
        guard content != lastContent else { return }
        lastContent = content
        item.image = TrioIconRenderer.image(for: content)
    }
}

enum TrioIconRenderer {
    struct Content: Equatable {
        var batteryPercent: Int?
        var isCharging = false
        var isPluggedIn = false
        var isLowPower = false
        var isWiFiOn = false
        var wifiBars = 0
        var volume = 0.0
        var isMuted = false
    }

    static func image(for content: Content) -> NSImage {
        let image = NSImage(size: NSSize(width: 26, height: 22), flipped: false) { rect in
            let isDark = NSAppearance.currentDrawing().bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
            let primary: NSColor = isDark ? .white : .black
            let center = NSPoint(x: rect.midX, y: rect.midY)
            let radius: CGFloat = 9.5

            drawRing(content, center: center, radius: radius, primary: primary)
            drawConnection(content, center: center, primary: primary)
            drawPower(content, center: center, primary: primary)
            drawVolume(content, center: center, radius: radius, primary: primary)
            return true
        }
        image.isTemplate = false
        image.cacheMode = .never
        return image
    }

    private static func ringColor(_ content: Content, primary: NSColor) -> NSColor {
        guard let percent = content.batteryPercent else { return primary }
        if content.isLowPower { return .systemYellow }
        if content.isCharging || content.isPluggedIn { return .systemGreen }
        return percent <= 20 ? .systemRed : primary
    }

    /// The ring runs continuously over the top; the bottom leaves room for the volume dots.
    private static func drawRing(_ content: Content, center: NSPoint, radius: CGFloat, primary: NSColor) {
        let start: CGFloat = 215
        let end: CGFloat = -35
        let sweep = start - end

        let track = NSBezierPath()
        track.appendArc(withCenter: center, radius: radius, startAngle: start, endAngle: end, clockwise: true)
        track.lineWidth = 1.8
        track.lineCapStyle = .round
        primary.withAlphaComponent(0.28).setStroke()
        track.stroke()

        let fraction = CGFloat(content.batteryPercent ?? 100) / 100
        guard fraction > 0 else { return }
        let fill = NSBezierPath()
        fill.appendArc(withCenter: center, radius: radius, startAngle: start, endAngle: start - sweep * fraction, clockwise: true)
        fill.lineWidth = 1.8
        fill.lineCapStyle = .round
        ringColor(content, primary: primary).setStroke()
        fill.stroke()
    }

    private static func drawPower(_ content: Content, center: NSPoint, primary: NSColor) {
        guard content.batteryPercent != nil, content.isCharging || content.isPluggedIn else { return }
        let name = content.isCharging || NSImage(systemSymbolName: "powerplug.portrait.fill", accessibilityDescription: nil) == nil
            ? "bolt.fill" : "powerplug.portrait.fill"
        drawSymbol(name, center: NSPoint(x: center.x, y: center.y + 6.1), pointSize: 4, color: primary)
    }

    private static func drawConnection(_ content: Content, center: NSPoint, primary: NSColor) {
        let glyphCenter = NSPoint(x: center.x, y: center.y - 0.5)
        let name = content.isWiFiOn ? "wifi" : "wifi.slash"
        let color = content.wifiBars == 0 && content.isWiFiOn ? primary.withAlphaComponent(0.4) : primary
        drawSymbol(name, center: glyphCenter, pointSize: 9, color: color, variableValue: content.isWiFiOn ? Double(max(1, content.wifiBars)) / 3 : nil)
    }

    private static func drawVolume(_ content: Content, center: NSPoint, radius: CGFloat, primary: NSColor) {
        let lit = content.isMuted ? 0 : Int((content.volume * 5).rounded(.up))
        // Five dots along the lower arc of the ring's circle.
        for index in 0..<5 {
            let angle = (235 + CGFloat(index) * 17.5) * .pi / 180
            let x = center.x + cos(angle) * radius
            let y = center.y + sin(angle) * radius
            let dot = NSBezierPath(ovalIn: NSRect(x: x - 1.1, y: y - 1.1, width: 2.2, height: 2.2))
            (index < lit ? primary : primary.withAlphaComponent(0.28)).setFill()
            dot.fill()
        }
    }

    private static func drawSymbol(_ name: String, center: NSPoint, pointSize: CGFloat, color: NSColor, variableValue: Double? = nil) {
        let configuration = NSImage.SymbolConfiguration(pointSize: pointSize, weight: .semibold)
            .applying(NSImage.SymbolConfiguration(paletteColors: [color]))
        let base = variableValue.flatMap { NSImage(systemSymbolName: name, variableValue: $0, accessibilityDescription: nil) }
            ?? NSImage(systemSymbolName: name, accessibilityDescription: nil)
        guard let symbol = base?.withSymbolConfiguration(configuration) else { return }
        let size = symbol.size
        symbol.draw(in: NSRect(x: center.x - size.width / 2, y: center.y - size.height / 2, width: size.width, height: size.height))
    }
}

// MARK: - Stats pill

final class StatsPillPlugin: BuiltInPlugin {
    static let id = "com.statusdeck.statspill"
    private let item = DeckMenuBarItem()
    private var cancellable: AnyCancellable?
    private let defaults: PluginDefaults
    private var lastContent: StatusPillRenderer.Content?
    private var selected = Set<StatsPillOption>()

    init(services: SharedServices, store: UserDefaults = .standard) {
        defaults = PluginDefaults(pluginID: Self.id, store: store)
        super.init(manifest: PluginManifest(
            id: Self.id,
            name: "菜单栏读数",
            summary: "选择在菜单栏显示的实时读数，也可以在各栏目中单独设置。",
            symbol: "gauge.with.dots.needle.33percent",
            category: .menuBar,
            enabledByDefault: true,
            sortOrder: 910
        ), services: services)
    }

    override var menuBarItem: DeckMenuBarItem? { selected.isEmpty ? nil : item }
    override func didActivate() { applyOptions() }

    override func willDeactivate() {
        cancellable = nil
        configurePollers(for: [])
        selected.removeAll()
        lastContent = nil
        item.image = nil
        services.store.sampler.removeInterest(owner: manifest.id)
    }

    func enabled(_ option: StatsPillOption) -> Bool { option.isEnabled(in: defaults) }

    func set(_ option: StatsPillOption, enabled: Bool) {
        defaults.set(enabled, forKey: option.rawValue)
        if host != nil { applyOptions() }
    }

    private func configurePollers(for next: Set<StatsPillOption>) {
        // Do not even construct an unused service. Unsubscribe each owner separately.
        let used = selected.union(next)
        if used.contains(.wifi) { services.wifi.poller.set(owner: manifest.id, interval: next.contains(.wifi) ? 15 : nil) }
        if used.contains(.bluetooth) { services.bluetooth.poller.set(owner: manifest.id, interval: next.contains(.bluetooth) ? 45 : nil) }
        if used.contains(.sound) { services.audio.poller.set(owner: manifest.id, interval: next.contains(.sound) ? 2 : nil) }
        if used.contains(.display) { services.displays.poller.set(owner: manifest.id, interval: next.contains(.display) ? 3 : nil) }
        if next.contains(.display) || next.contains(.sound) { services.displays.refreshIfStale() }
    }

    private func applyOptions() {
        cancellable = nil
        let next = Set(StatsPillOption.allCases.filter { enabled($0) })
        configurePollers(for: next)
        selected = next
        let metrics = selected.reduce(into: Metric()) { $0.formUnion($1.metric) }
        services.store.sampler.setInterest(owner: manifest.id, always: metrics)
        guard !selected.isEmpty else { lastContent = nil; item.image = nil; return }
        var updates: [AnyPublisher<Void, Never>] = []
        if !metrics.isEmpty { updates.append(services.store.$snapshot.map { _ in () }.eraseToAnyPublisher()) }
        if selected.contains(.wifi) { updates.append(services.wifi.objectWillChange.eraseToAnyPublisher()) }
        if selected.contains(.bluetooth) { updates.append(services.bluetooth.objectWillChange.eraseToAnyPublisher()) }
        if selected.contains(.inputsource) { updates.append(services.inputSources.objectWillChange.eraseToAnyPublisher()) }
        if selected.contains(.display) { updates.append(services.displays.objectWillChange.eraseToAnyPublisher()) }
        if selected.contains(.sound) { updates.append(services.sound.objectWillChange.eraseToAnyPublisher()) }
        cancellable = Publishers.MergeMany(updates).receive(on: DispatchQueue.main).sink { [weak self] _ in
            MainActor.assumeIsolated { self?.redraw() }
        }
        redraw()
    }

    private func redraw() {
        guard !selected.isEmpty else { return }
        let snapshot = services.store.snapshot
        let extras = StatsPillOption.allCases.filter { selected.contains($0) }.compactMap { column($0, snapshot) }
        let content = StatusPillRenderer.Content(
            upload: selected.contains(.network) ? Format.speed(snapshot.network.uploadBytesPerSecond) : nil,
            download: selected.contains(.network) ? Format.speed(snapshot.network.downloadBytesPerSecond) : nil,
            cpu: selected.contains(.cpu) ? Format.percent(snapshot.cpu.total) : nil,
            memory: selected.contains(.memory) ? Format.percent(snapshot.memory.usedFraction) : nil,
            extras: extras
        )
        guard content != lastContent else { return }
        lastContent = content
        item.image = StatusPillRenderer.image(for: content)
    }

    private func column(_ option: StatsPillOption, _ snapshot: SystemSnapshot) -> StatusPillRenderer.Column? {
        switch option {
        case .network, .cpu, .memory: return nil
        case .wifi:
            let wifi = services.wifi.state
            return .init("Wi-Fi", !wifi.isPoweredOn ? "OFF" : (wifi.isAssociated ? "\(wifi.bars)/3" : "—"))
        case .bluetooth:
            let radio = services.bluetooth
            switch radio.power {
            case .on: return .init("BT", "\(radio.connected.count)")
            case .off: return .init("BT", "OFF")
            default: return .init("BT", "—")
            }
        case .inputsource:
            let name = services.inputSources.sources.first(where: \.isCurrent)?.name ?? "—"
            return .init("IME", String(name.prefix(3)), width: 34)
        case .battery:
            return .init("BAT", snapshot.battery.isPresent ? "\(snapshot.battery.percent)%" : "—")
        case .display:
            let display = services.displays.brightnessKeyTarget() ?? services.displays.displays.first
            return .init("DISP", display.map { Format.percent($0.brightness) } ?? "—")
        case .sound:
            let sound = services.sound
            return .init("VOL", sound.isMuted ? "0%" : (sound.volume.map { Format.percent($0) } ?? "—"))
        case .disk: return .init("DISK", snapshot.disk.root.map { Format.percent($0.usedFraction) } ?? "—")
        case .sensors:
            let value = snapshot.sensors.average(.cpu).map { String(format: "%.0f°", $0) } ?? "—"
            return .init("TEMP", value)
        case .uptime:
            let minutes = Int(snapshot.uptime / 60)
            return .init("UP", minutes < 60 ? "\(minutes)m" : "\(minutes / 60)h", width: 34)
        }
    }
}

enum StatsPillOption: String, CaseIterable, Identifiable {
    case network, cpu, memory, wifi, bluetooth, inputsource, battery, display, sound, disk, sensors, uptime

    var id: String { rawValue }

    var title: String {
        switch self {
        case .network: DeckL("网络速度")
        case .cpu: DeckL("CPU 占用", "CPU usage")
        case .memory: DeckL("内存占用", "Memory usage")
        case .wifi: DeckL("Wi-Fi 信号", "Wi-Fi signal")
        case .bluetooth: DeckL("蓝牙连接数", "Connected Bluetooth devices")
        case .inputsource: DeckL("输入法")
        case .battery: DeckL("电池电量", "Battery level")
        case .display: DeckL("显示器亮度", "Display brightness")
        case .sound: DeckL("音量", "Volume")
        case .disk: DeckL("系统盘占用", "System disk usage")
        case .sensors: DeckL("CPU 温度", "CPU temperature")
        case .uptime: DeckL("电脑开启时间")
        }
    }

    var metric: Metric {
        switch self {
        case .network: .network
        case .cpu: .cpu
        case .memory: .memory
        case .disk: .disk
        case .sensors: .sensors
        case .battery: .battery
        case .uptime: .system
        default: []
        }
    }

    func isEnabled(in defaults: PluginDefaults) -> Bool {
        defaults.bool(rawValue, default: self == .network)
    }
}

/// Compact two-line readouts drawn directly on the system menu bar.
enum StatusPillRenderer {
    struct Column: Equatable {
        let title: String
        let text: String
        let width: CGFloat

        init(_ title: String, _ text: String, width: CGFloat = 30) {
            self.title = title
            self.text = text
            self.width = width
        }
    }

    struct Content: Equatable {
        var upload: String?
        var download: String?
        var cpu: String?
        var memory: String?
        var extras: [Column] = []
    }

    static func image(for content: Content) -> NSImage {
        let height: CGFloat = 22
        let speedWidth: CGFloat = content.upload == nil ? 0 : 52
        let cpuWidth: CGFloat = content.cpu == nil ? 0 : 26
        let memoryWidth: CGFloat = content.memory == nil ? 0 : 26
        let columns = [speedWidth, cpuWidth, memoryWidth].filter { $0 > 0 } + content.extras.map(\.width)
        let width = columns.reduce(0, +) + CGFloat(max(0, columns.count - 1)) * 5 + 14

        let size = NSSize(width: width, height: height)
        let drawing: (NSRect) -> Bool = { rect in
            let small = NSFont.systemFont(ofSize: 7.5, weight: .semibold)
            let digits = NSFont.monospacedDigitSystemFont(ofSize: 9.5, weight: .medium)
            let value = NSFont.monospacedDigitSystemFont(ofSize: 10, weight: .semibold)

            var x: CGFloat = 7
            if let upload = content.upload, let download = content.download {
                draw("↑", at: NSPoint(x: x, y: 11), font: digits)
                draw("↓", at: NSPoint(x: x, y: 1.5), font: digits)
                drawRight(upload, right: x + speedWidth, y: 11, font: digits)
                drawRight(download, right: x + speedWidth, y: 1.5, font: digits)
                x += speedWidth + 5
            }
            if let cpu = content.cpu {
                drawCentered("CPU", center: x + cpuWidth / 2, y: 12, font: small)
                drawCentered(cpu, center: x + cpuWidth / 2, y: 1.5, font: value)
                x += cpuWidth + 5
            }
            if let memory = content.memory {
                drawCentered("MEM", center: x + memoryWidth / 2, y: 12, font: small)
                drawCentered(memory, center: x + memoryWidth / 2, y: 1.5, font: value)
                x += memoryWidth + 5
            }
            for extra in content.extras {
                let center = x + extra.width / 2
                drawCentered(extra.title, center: center, y: 12, font: small)
                drawCentered(extra.text, center: center, y: 1.5, font: value)
                x += extra.width + 5
            }
            return true
        }
        let image = MenuBarRaster.image(size: size, drawing: drawing)
            ?? NSImage(size: size, flipped: false) { drawing($0) }
        image.isTemplate = true
        return image
    }

    private static func attributes(_ font: NSFont) -> [NSAttributedString.Key: Any] {
        [.font: font, .foregroundColor: NSColor.black]
    }

    private static func draw(_ text: String, at point: NSPoint, font: NSFont) {
        (text as NSString).draw(at: point, withAttributes: attributes(font))
    }

    private static func drawRight(_ text: String, right: CGFloat, y: CGFloat, font: NSFont) {
        let size = (text as NSString).size(withAttributes: attributes(font))
        draw(text, at: NSPoint(x: right - size.width, y: y), font: font)
    }

    private static func drawCentered(_ text: String, center: CGFloat, y: CGFloat, font: NSFont) {
        let size = (text as NSString).size(withAttributes: attributes(font))
        draw(text, at: NSPoint(x: center - size.width / 2, y: y), font: font)
    }
}
