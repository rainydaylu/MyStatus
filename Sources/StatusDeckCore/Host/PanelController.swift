import AppKit
import StatusDeckKit
import SwiftUI

/// A borderless panel that can take key status without activating the app, so
/// opening it does not pull focus from whatever the user was doing. The glass draws
/// its own edge and shadow on a clear background.
final class FloatingPanel: NSPanel {
    /// What every panel shows. Set panel by panel rather than through `NSApp.appearance`,
    /// which would also reach the menu bar icons, and those have to match the menu bar.
    static var sharedAppearance: NSAppearance? {
        didSet {
            for panel in all.allObjects { panel.appearance = sharedAppearance }
        }
    }

    private static let all = NSHashTable<FloatingPanel>.weakObjects()

    init() {
        super.init(
            contentRect: NSRect(x: 0, y: 0, width: DeckTheme.panelWidth, height: 400),
            styleMask: [.borderless, .nonactivatingPanel],
            backing: .buffered,
            defer: true
        )
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        // SwiftUI's continuous hover needs mouse-moved events in this nonactivating panel.
        acceptsMouseMovedEvents = true
        level = .popUpMenu
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
        isReleasedWhenClosed = false
        hidesOnDeactivate = false
        animationBehavior = .none
        appearance = Self.sharedAppearance
        Self.all.add(self)
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
}

enum PanelAppearance: String, CaseIterable {
    /// Automatic: follows macOS, and changes when macOS does.
    case system
    case light, dark

    var isAutomatic: Bool { self == .system }

    /// Leaving automatic lands on what is showing now, so that nothing jumps.
    static func fixed(isDark: Bool) -> PanelAppearance {
        isDark ? .dark : .light
    }

    var nsAppearance: NSAppearance? {
        switch self {
        case .system: nil
        case .light: NSAppearance(named: .aqua)
        case .dark: NSAppearance(named: .darkAqua)
        }
    }

    func colorScheme(following systemScheme: ColorScheme) -> ColorScheme {
        switch self {
        case .system: systemScheme
        case .light: .light
        case .dark: .dark
        }
    }
}

@MainActor
final class PanelState: ObservableObject {
    @Published var appearance: PanelAppearance {
        didSet { UserDefaults.standard.set(appearance.rawValue, forKey: "panel.appearance") }
    }

    init() {
        appearance = PanelAppearance(rawValue: UserDefaults.standard.string(forKey: "panel.appearance") ?? "") ?? .light
    }
}

/// The native material for an individual menu control, or a detail popover.
struct MenuPanelSurface: View {
    var cornerRadius: CGFloat = DeckTheme.cardRadius
    @AppStorage(PanelBackdropBlur.key) private var blur = PanelBackdropBlur.defaultValue
    @Environment(\.deckTheme) private var theme
    @Environment(\.colorScheme) private var colorScheme
    @Environment(\.deckGlassStrength) private var translucency
    @Environment(\.deckUsesGlass) private var usesGlass
    @Environment(\.accessibilityReduceTransparency) private var reduceTransparency

    static func washGray(isDark: Bool) -> Double { isDark ? 0.12 : 0.94 }

    static func washOpacity(translucency: Double, isDark: Bool) -> Double {
        let amount = min(1, max(0, translucency))
        let midpoint = isDark ? 0.88 : 0.60
        if amount <= 0.5 {
            let start = isDark ? 0.97 : 0.79
            return start + (midpoint - start) * amount * 2
        }
        let minimum = isDark ? 0.64 : 0.34
        return midpoint + (minimum - midpoint) * (amount - 0.5) * 2
    }

    static func glassWashOpacity(translucency: Double, isDark: Bool) -> Double {
        // At 100%, show the native material without an extra painted fill.
        let amount = min(1, max(0, translucency))
        return washOpacity(translucency: amount, isDark: isDark) * (1 - amount)
    }

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
        let isDark = colorScheme == .dark
        let wash = Color(white: Self.washGray(isDark: isDark))
        let nativeGlass: Bool = {
            if #available(macOS 26.0, *) { return usesGlass }
            return false
        }()
        let washAmount = nativeGlass
            ? Self.glassWashOpacity(translucency: translucency, isDark: isDark)
            : Self.washOpacity(translucency: translucency, isDark: isDark)
        Group {
            if reduceTransparency || translucency <= 0 {
                shape.fill(theme.cardTop)
            } else {
                // Keep a tint underneath labels as more of the backdrop is revealed.
                shape.fill(wash.opacity(washAmount))
                    .background {
                        if usesGlass {
                            if #available(macOS 26.0, *) {
                                ZStack {
                                    FrostedMenuSurface(cornerRadius: cornerRadius, intensity: blur,
                                                       material: .hudWindow)
                                    NativeMenuGlass(cornerRadius: cornerRadius, isDark: isDark)
                                }
                            } else {
                                FrostedMenuSurface(cornerRadius: cornerRadius, intensity: blur)
                            }
                        }
                    }
            }
        }
        .clipShape(shape)
        .overlay(shape.strokeBorder(Color.white.opacity(isDark ? 0.18 : 0.42), lineWidth: 0.6))
        .background {
            MenuPanelShadow(cornerRadius: cornerRadius, isDark: isDark)
                .padding(-24)
        }
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

/// Draw the shadow separately so glass cannot turn it into a bright material.
private struct MenuPanelShadow: View {
    @Environment(\.deckInterface) private var interface
    let cornerRadius: CGFloat
    let isDark: Bool

    var body: some View {
        Canvas { context, size in
            let bounds = CGRect(origin: .zero, size: size).insetBy(dx: 24, dy: 24)
            guard bounds.width > 0, bounds.height > 0 else { return }
            let shape = RoundedRectangle(cornerRadius: cornerRadius, style: .continuous).path(in: bounds)
            // A shorter, lighter shadow keeps adjacent glass edges distinct.
            let opacity = isDark ? interface.spacing(0.28, minimum: 0.16) : interface.spacing(0.16, minimum: 0.085)
            context.drawLayer { layer in
                layer.addFilter(.shadow(color: .black.opacity(opacity),
                                        radius: interface.spacing(9, minimum: 3.5),
                                        x: 0, y: interface.spacing(3, minimum: 1), options: .shadowOnly))
                layer.fill(shape, with: .color(.black))
            }
            // The card's interior stays transparent, including at full translucency.
            context.blendMode = .destinationOut
            context.fill(shape, with: .color(.black))
        }
    }
}

@available(macOS 26.0, *)
private struct NativeMenuGlass: NSViewRepresentable {
    @Environment(\.deckInterface) private var interface
    let cornerRadius: CGFloat
    let isDark: Bool

    func makeNSView(context: Context) -> NSGlassEffectView {
        let view = NSGlassEffectView(frame: .zero)
        view.wantsLayer = true
        view.layer?.masksToBounds = true
        if interface.compact { view.layer?.cornerCurve = .continuous }
        view.contentView = NSView(frame: .zero)
        return view
    }

    func updateNSView(_ view: NSGlassEffectView, context: Context) {
        view.appearance = NSAppearance(named: isDark ? .darkAqua : .aqua)
        // Clear glass supplies refraction and highlights; the separate native
        // backdrop supplies frosting without an opaque regular-glass fill.
        view.style = .clear
        view.cornerRadius = cornerRadius
        view.layer?.cornerRadius = cornerRadius
        view.alphaValue = 1
    }
}

private struct FrostedMenuSurface: NSViewRepresentable {
    @Environment(\.deckInterface) private var interface
    let cornerRadius: CGFloat
    let intensity: Double
    var material: NSVisualEffectView.Material = .popover
    @Environment(\.colorScheme) private var colorScheme
    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.material = material
        view.blendingMode = .behindWindow
        view.state = .active
        view.wantsLayer = true
        view.layer?.cornerRadius = cornerRadius
        view.layer?.masksToBounds = true
        if interface.compact { view.layer?.cornerCurve = .continuous }
        return view
    }

    func updateNSView(_ view: NSVisualEffectView, context: Context) {
        view.appearance = NSAppearance(named: colorScheme == .dark ? .darkAqua : .aqua)
        if interface.compact { view.layer?.cornerRadius = cornerRadius }
        view.alphaValue = min(1, max(0, intensity))
    }
}

struct MenuPanelPalette: ViewModifier {
    @Environment(\.deckTheme) private var theme
    @Environment(\.deckGlassStrength) private var translucency
    @Environment(\.deckUsesGlass) private var usesGlass
    @Environment(\.accessibilityReduceTransparency) private var reduceTransparency
    @Environment(\.colorScheme) private var colorScheme

    func body(content: Content) -> some View {
        // Like Control Center, clear controls use light labels and a dark native
        // material. Preferences retain the user's chosen light/dark appearance.
        let clearControls = DeckGlass.isSupported && usesGlass && !reduceTransparency && translucency >= 0.85
        content
            .environment(\.deckTheme, theme.isDark || clearControls ? .controlCenter : .controlCenterLight)
            .environment(\.colorScheme, clearControls ? .dark : colorScheme)
    }
}

// MARK: - Geometry

/// Where things go, in plain numbers. The panel and its detail share one window, so
/// that the two never take turns at being key: a window that is not key shows grey
/// glass and grey controls. Inside the window, coordinates have y going down, as in
/// SwiftUI. On screen, y goes up, as in AppKit.
enum PanelGeometry {
    /// Clear space around the cards, for their shadows.
    static let margin: CGFloat = 12
    static let verticalPadding: CGFloat = 6
    static let footerShadowRoom: CGFloat = 42
    static let backdropSideSpread: CGFloat = 50
    static let backdropBottomSpread: CGFloat = 76
    /// Between the panel's cards and the detail's.
    static let gap: CGFloat = 8
    /// The least distance from the edge of the screen.
    private static let screenInset: CGFloat = 4
    static let coordinateSpace = "statusdeck.panel"

    struct Layout: Equatable {
        let tiles: PanelTileLayout
        /// The window, on screen. It has room for the flyouts and the screen's full
        /// height, and lets clicks through wherever there is no card.
        var window: CGRect
        var canvas: CGSize { tiles.interface.canvasSize(window.size) }

        /// Left edges of the two columns of cards, inside the window.
        var panelX: CGFloat
        var flyoutX: CGFloat
        var leftFlyoutX: CGFloat?
        var rightFlyoutX: CGFloat?
        var backdropSpread: CGFloat
        var screenRange: ClosedRange<CGFloat>

        func flyoutPosition(for row: CGRect) -> CGFloat {
            guard row.width < tiles.width - 1 else { return flyoutX }
            let isRightColumn = row.midX > panelX + tiles.width / 2
            return (isRightColumn ? rightFlyoutX : leftFlyoutX) ?? flyoutX
        }

        func drilldownPosition(beside detailX: CGFloat) -> CGFloat? {
            let width = DeckTheme.flyoutWidth
            let outward = detailX < panelX ? detailX - width - PanelGeometry.gap : detailX + width + PanelGeometry.gap
            if screenRange.contains(outward), screenRange.contains(outward + width) { return outward }
            // If there is no room beyond the detail, try the free side of the main panel.
            let opposite = detailX < panelX ? rightFlyoutX : leftFlyoutX
            guard let opposite, abs(opposite - detailX) >= width + PanelGeometry.gap else { return nil }
            return opposite
        }

        func backdropFrame(contentHeight: CGFloat) -> CGRect {
            CGRect(x: panelX - backdropSpread, y: 0, width: tiles.width + 2 * backdropSpread,
                          height: min(canvas.height, contentHeight + PanelGeometry.backdropBottomSpread))
        }

        func backdropFeather(contentHeight: CGFloat) -> PanelBackdropMask.Feather {
            let horizontal = backdropSpread + 44
            let bottom = backdropFrame(contentHeight: contentHeight).height - contentHeight + 36
            return .init(left: horizontal, right: horizontal, top: 28, bottom: bottom)
        }
    }

    /// Under the menu bar icon, with the detail on the side with more of the screen.
    static func layout(anchor: CGRect, visible: CGRect, tiles: PanelTileLayout = PanelTileLayout()) -> Layout {
        // Do all placement in one coordinate space, including on a display
        // to the left of the primary one. Only the NSPanel frame uses screen units.
        let visible = tiles.interface.canvasRect(visible)
        let anchor = tiles.interface.canvasRect(anchor)
        let panelWidth = tiles.width
        let flyoutWidth = DeckTheme.flyoutWidth
        let panelLeft = max(visible.minX + screenInset, min(anchor.midX - panelWidth / 2, visible.maxX - panelWidth - screenInset))
        let panelRight = panelLeft + panelWidth

        let opensLeft = panelLeft - visible.minX > visible.maxX - panelRight
        var flyoutLeft = opensLeft ? panelLeft - gap - flyoutWidth : panelRight + gap
        // A screen too narrow for both overlaps them rather than losing the detail.
        flyoutLeft = max(visible.minX + screenInset, min(flyoutLeft, visible.maxX - flyoutWidth - screenInset))

        let leftCandidate = panelLeft - gap - flyoutWidth
        let rightCandidate = panelRight + gap
        let left = leftCandidate >= visible.minX + screenInset ? leftCandidate : nil
        let right = rightCandidate + flyoutWidth <= visible.maxX - screenInset ? rightCandidate : nil
        let outerLeft = left.flatMap { start -> CGFloat? in
            let x = start - gap - flyoutWidth
            return x >= visible.minX + screenInset ? x : nil
        }
        let outerRight = right.flatMap { start -> CGFloat? in
            let x = start + gap + 2 * flyoutWidth
            return x <= visible.maxX - screenInset ? x : nil
        }
        let minX = min(max(visible.minX - margin, panelLeft - backdropSideSpread), (outerLeft ?? left ?? flyoutLeft) - margin)
        let maxX = max(min(visible.maxX + margin, panelRight + backdropSideSpread),
                       (outerRight ?? ((right ?? flyoutLeft) + flyoutWidth)) + margin)
        let top = min(anchor.minY, visible.maxY)
        return Layout(
            tiles: tiles,
            window: tiles.interface.screenRect(CGRect(x: minX, y: visible.minY,
                                                       width: maxX - minX, height: top - visible.minY)),
            panelX: panelLeft - minX,
            flyoutX: flyoutLeft - minX,
            leftFlyoutX: left.map { $0 - minX },
            rightFlyoutX: right.map { $0 - minX },
            backdropSpread: max(0, min(backdropSideSpread, panelLeft - visible.minX, visible.maxX - panelRight)),
            screenRange: (visible.minX + screenInset - minX)...(max(visible.minX + screenInset, visible.maxX - screenInset) - minX)
        )
    }

    /// The top of the detail's column: its first card lines up with the row it belongs
    /// to, as far as the window allows.
    static func flyoutY(rowTop: CGFloat, height: CGFloat, windowHeight: CGFloat) -> CGFloat {
        max(0, min(rowTop - verticalPadding, windowHeight - height))
    }

    static func localPoint(_ pointer: CGPoint, window: CGRect) -> CGPoint {
        CGPoint(x: pointer.x - window.minX, y: window.maxY - pointer.y)
    }

    static func row(at point: CGPoint, frames: [String: CGRect]) -> String? {
        frames.first { $0.value.contains(point) }?.key
    }
}

/// Decides which row the pointer means. Without this, moving diagonally from a row
/// toward its open window would cross other rows and swap the window away.
struct HoverIntent {
    private(set) var activeID: String?
    private var pendingID: String?
    private var pendingSince: TimeInterval = 0

    /// A first window opens on a short rest; a further one sooner, as the user is
    /// already browsing; and much later while the pointer is on its way to the window.
    static let openDelay: TimeInterval = 0.045
    static let switchDelay: TimeInterval = 0.025
    static let headingDelay: TimeInterval = 0.2

    /// Returns a row to open now, if there is one. A nil `rowID` (the pointer is over
    /// the open window, or between rows) leaves the current window alone.
    mutating func update(rowID: String?, isHeadingToFlyout: Bool, now: TimeInterval) -> String? {
        guard let rowID, rowID != activeID else {
            pendingID = nil
            return nil
        }
        if rowID != pendingID {
            pendingID = rowID
            pendingSince = now
        }
        let delay = activeID == nil ? Self.openDelay : (isHeadingToFlyout ? Self.headingDelay : Self.switchDelay)
        guard now - pendingSince >= delay else { return nil }
        activeID = rowID
        pendingID = nil
        return rowID
    }

    mutating func force(_ id: String?) {
        activeID = id
        pendingID = nil
    }

    /// Whether the move stays inside the triangle from where the pointer was to the
    /// near edge of the window: the usual test for a pointer aiming at a submenu.
    static func isHeading(from start: CGPoint, to end: CGPoint, toward flyout: CGRect) -> Bool {
        guard start != end else { return false }
        let nearX = flyout.midX < start.x ? flyout.maxX : flyout.minX
        let top = CGPoint(x: nearX, y: flyout.maxY)
        let bottom = CGPoint(x: nearX, y: flyout.minY)

        func side(_ a: CGPoint, _ b: CGPoint, _ p: CGPoint) -> CGFloat {
            (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x)
        }
        let d1 = side(start, top, end)
        let d2 = side(top, bottom, end)
        let d3 = side(bottom, start, end)
        let hasNegative = d1 < 0 || d2 < 0 || d3 < 0
        let hasPositive = d1 > 0 || d2 > 0 || d3 > 0
        return !(hasNegative && hasPositive)
    }
}

// MARK: - Views

/// The row the pointer rests on, and where everything is. Frames change while
/// scrolling and are only read by the tracker, so they do not redraw anything.
@MainActor
final class PanelHoverModel: ObservableObject {
    struct Active {
        let section: DeckSection
        let rowTop: CGFloat
        let flyoutX: CGFloat
    }

    @Published var active: Active?
    @Published var drilldown: PanelDrilldown?
    var rowFrames: [String: CGRect] = [:]
    var panelFrame = CGRect.zero
    var flyoutFrame: CGRect?
    var drilldownFrame: CGRect?
    var drilldownTargets: [String: PanelDrilldownTarget] = [:]
    private var drilldownIntent = HoverIntent()
    private var clickGate = PointerSelectionGate()
    private var dismissedTrigger: (id: String, frame: CGRect)?

    func reset() {
        clickGate.reset()
        active = nil
        rowFrames = [:]
        panelFrame = .zero
        flyoutFrame = nil
        resetDrilldown()
    }

    func closeDrilldown() {
        if let drilldown, let anchor = drilldownTargets[drilldown.id]?.frame ?? drilldown.anchor {
            dismissedTrigger = (drilldown.id, anchor)
        }
        drilldownIntent.force(nil)
        drilldownFrame = nil
        drilldown = nil
    }

    func resetDrilldown() {
        closeDrilldown()
        dismissedTrigger = nil
        drilldownTargets.removeAll()
    }

    func openDrilldown(_ next: PanelDrilldown) {
        clickGate.hold(at: NSEvent.mouseLocation)
        openDrilldown(next, fromHover: false)
    }

    private func openDrilldown(_ next: PanelDrilldown, fromHover: Bool) {
        guard drilldown?.id != next.id else { return }
        dismissedTrigger = nil
        drilldownIntent.force(next.id)
        drilldownFrame = nil
        drilldown = next
    }

    func trackDrilldown(at point: CGPoint, from previous: CGPoint, now: TimeInterval) {
        guard clickGate.permitsHover(at: NSEvent.mouseLocation) else { return }
        if let dismissed = dismissedTrigger {
            let frame = drilldownTargets[dismissed.id]?.frame ?? dismissed.frame
            if frame.contains(point) { return }
            dismissedTrigger = nil
        }
        let isOverSecond = flyoutFrame?.contains(point) == true && drilldownFrame?.contains(point) != true
        let row = isOverSecond ? drilldownTargets.first(where: { $0.value.frame.contains(point) })?.key : nil
        let heading = drilldownFrame.map { HoverIntent.isHeading(from: previous, to: point, toward: $0) } ?? false
        if let next = drilldownIntent.update(rowID: row, isHeadingToFlyout: heading, now: now),
           let target = drilldownTargets[next] {
            openDrilldown(target.make(), fromHover: true)
        }
    }
}

struct RowFramesKey: PreferenceKey {
    static let defaultValue: [String: CGRect] = [:]
    static func reduce(value: inout [String: CGRect], nextValue: () -> [String: CGRect]) {
        value.merge(nextValue()) { $1 }
    }
}

private struct ContentHeightKey: PreferenceKey {
    static let defaultValue: CGFloat = 0
    static func reduce(value: inout CGFloat, nextValue: () -> CGFloat) { value = max(value, nextValue()) }
}

private extension View {
    func reportsContentHeight() -> some View {
        background(GeometryReader { proxy in
            Color.clear.preference(key: ContentHeightKey.self, value: proxy.size.height)
        })
    }
}

private struct PanelRoot: View {
    let layout: PanelGeometry.Layout
    let manager: PluginManager
    @ObservedObject var state: PanelState
    @ObservedObject var hover: PanelHoverModel
    let onOpenSettings: (String?) -> Void
    let onOpenDetail: (String) -> Void
    @Environment(\.colorScheme) private var colorScheme
    @State private var panelHeight: CGFloat = 0

    var body: some View {
        let shown = min(panelHeight, layout.canvas.height)
        let backdrop = layout.backdropFrame(contentHeight: shown)
        DeckThemeRoot {
            ZStack(alignment: .topLeading) {
                PanelColumn(layout: layout, manager: manager, hover: hover,
                            onOpenSettings: onOpenSettings, onOpenDetail: onOpenDetail, height: $panelHeight)
                if let active = hover.active {
                    let side = layout.drilldownPosition(beside: active.flyoutX)
                    let replacesDetail = side == nil && hover.drilldown != nil
                    FlyoutColumn(x: active.flyoutX, rowTop: active.rowTop, windowHeight: layout.canvas.height,
                                 onFrame: { hover.flyoutFrame = $0 }) {
                        if let drilldown = hover.drilldown, replacesDetail {
                            drilldownContent(drilldown, isInline: true)
                        } else {
                            active.section.detail
                                .environment(\.panelDrilldowns, PanelDrilldownActions(
                                    selected: hover.drilldown?.id,
                                    open: hover.openDrilldown,
                                    track: { id, target in
                                        guard hover.active?.section.id == active.section.id else { return }
                                        hover.drilldownTargets[id] = target
                                        if target == nil, side != nil, hover.drilldown?.id == id {
                                            hover.closeDrilldown()
                                        }
                                    }
                                ))
                        }
                    }
                        .id(active.section.id)
                        .transition(.opacity.combined(with: .offset(x: active.flyoutX < layout.panelX ? 5 : -5)))
                    if let side, let drilldown = hover.drilldown {
                        FlyoutColumn(x: side, rowTop: drilldown.anchor?.minY ?? active.rowTop, windowHeight: layout.canvas.height,
                                     onFrame: { hover.drilldownFrame = $0 }) {
                            drilldownContent(drilldown, isInline: false)
                        }
                        .id(drilldown.id)
                    }
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .background(alignment: .topLeading) {
                if shown > 0 {
                    PanelBackdrop(feather: layout.backdropFeather(contentHeight: shown))
                        .frame(width: backdrop.width, height: backdrop.height)
                        .offset(x: backdrop.minX, y: backdrop.minY)
                }
            }
            .coordinateSpace(name: PanelGeometry.coordinateSpace)
            .modifier(MenuPanelPalette())
        }
        .environment(\.colorScheme, state.appearance.colorScheme(following: colorScheme))
        .scaledWindow(layout.tiles.interface, size: layout.window.size)
    }

    private func drilldownContent(_ drilldown: PanelDrilldown, isInline: Bool) -> some View {
        PanelCardStack {
            DeckCard {
                HStack {
                    DeckTitle(drilldown.title)
                    Spacer()
                    Button(action: hover.closeDrilldown) {
                        Image(systemName: isInline ? "chevron.backward" : "xmark")
                            .padding(5)
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(isInline ? DeckL("返回", "Back") : DeckL("关闭", "Close"))
                }
            }
            drilldown.content
        }
    }
}

/// Individually rounded controls over a soft menu backdrop.
private struct PanelColumn: View {
    let layout: PanelGeometry.Layout
    @ObservedObject var manager: PluginManager
    let hover: PanelHoverModel
    let onOpenSettings: (String?) -> Void
    let onOpenDetail: (String) -> Void
    @Binding var height: CGFloat

    var body: some View {
        let columnWidth = layout.tiles.width + PanelGeometry.margin * 2
        let shown = height == 0 ? 0 : min(height + PanelGeometry.footerShadowRoom, layout.canvas.height)
        ScrollView(.vertical, showsIndicators: false) {
            PanelTileGrid(tiles: layout.tiles, sections: manager.activePlugins.flatMap(\.sections), hover: hover,
                          onOpenSettings: { onOpenSettings(PluginSettingsSelection.general) }, onOpenDetail: onOpenDetail)
            .padding(.horizontal, PanelGeometry.margin)
            .padding(.vertical, PanelGeometry.verticalPadding)
            .frame(width: columnWidth)
            .padding(.leading, layout.panelX - PanelGeometry.margin)
            .frame(width: layout.canvas.width, alignment: .leading)
            .reportsContentHeight()
            .padding(.bottom, PanelGeometry.footerShadowRoom)
        }
        // Keep vertical scrolling clipped, but let the glass render to the sides
        // of the cards without meeting the scroll boundary at the card margin.
        .scrollContentBackground(.hidden)
        .frame(width: layout.canvas.width, height: shown)
        .onPreferenceChange(RowFramesKey.self) { frames in
            MainActor.assumeIsolated { hover.rowFrames = frames }
        }
        .onPreferenceChange(ContentHeightKey.self) { value in
            MainActor.assumeIsolated {
                height = value
                hover.panelFrame = CGRect(x: layout.panelX, y: 0, width: layout.tiles.width, height: min(value, layout.canvas.height))
            }
        }
    }
}

enum PanelCardSize: Int, CaseIterable {
    case small, medium, large

    var title: String {
        switch self {
        case .small: DeckL("小", "Small")
        case .medium: DeckL("中", "Medium")
        case .large: DeckL("大", "Large")
        }
    }
}

struct PanelTileLayout: Equatable {
    let interface: DeckInterface
    let fullWidth: Set<String>
    let mediumSections: Set<String>
    // The original single-disk gauge is 38 pt high, plus the regular card insets.
    static let mediumContentHeight: CGFloat = 38
    let width = DeckTheme.panelWidth
    let spacing: CGFloat
    let halfHeight: CGFloat
    let horizontalInset: CGFloat
    let verticalInset: CGFloat
    let radius: CGFloat
    var halfWidth: CGFloat { (width - spacing) / 2 }

    // AppKit places the window before SwiftUI lays out its rows. Take one
    // measurement for the window, tiles, backdrop and hit regions at open.
    init(defaults: UserDefaults) {
        let expanded = Self.flexibleSections.filter { id in
            let key = Self.fullWidthKey(id)
            return defaults.object(forKey: key) == nil ? Self.defaultFullWidth.contains(id) : defaults.bool(forKey: key)
        }
        let medium = Self.threeSizeSections.filter { id in
            let key = Self.mediumKey(id)
            return defaults.object(forKey: key) == nil ? Self.defaultMedium.contains(id) : defaults.bool(forKey: key)
        }
        self.init(DeckInterface(defaults: defaults), fullWidth: expanded, mediumSections: medium)
    }

    init(_ interface: DeckInterface = DeckInterface(), fullWidth: Set<String> = defaultFullWidth,
         mediumSections: Set<String> = defaultMedium) {
        self.interface = interface
        self.fullWidth = fullWidth
        self.mediumSections = mediumSections.intersection(Self.threeSizeSections)
        spacing = interface.spacing(12, minimum: 4)
        // Sizes here are in the panel's logical coordinate space.
        halfHeight = interface.spacing(65, minimum: 44)
        horizontalInset = interface.spacing(15, minimum: 11)
        verticalInset = interface.spacing(13, minimum: 5)
        radius = 20 + 4 * interface.densityProgress
    }

    func cornerRadius(for id: String) -> CGFloat {
        let iconTile = usesIconTile(id)
        // The original 100% control shapes are independent of window zoom.
        guard interface.compact else { return iconTile ? halfHeight / 2 : radius }
        // Keep the compact controls aligned with the larger cards. Short rows
        // start with tighter corners and round out more slowly as they grow.
        let progress = interface.densityProgress
        if iconTile { return radius + (halfHeight / 2 - radius) * progress }
        if id == "uptime" || id == "clipboard" { return 14 + 10 * progress * progress }
        return radius
    }

    private static let alwaysIconTiles: Set<String> = ["wifi", "bluetooth", "inputsource", "battery"]
    static let defaultFullWidth: Set<String> = [
        "uptime", "display", "sound", "mediakeys", "cpu", "memory", "disk", "network", "sensors", "clipboard"
    ]
    static let flexibleSections = alwaysIconTiles.union(defaultFullWidth)
    static let threeSizeSections: Set<String> = ["cpu", "memory", "disk", "network", "sensors"]

    static func sizes(for id: String) -> [PanelCardSize] {
        guard flexibleSections.contains(id) else { return [] }
        return threeSizeSections.contains(id) ? PanelCardSize.allCases : [.small, .medium]
    }

    // Older installations only record width. Their full disk row was already
    // medium, and the other monitors showed the large variant.
    static let defaultMedium: Set<String> = ["disk"]
    static func mediumKey(_ id: String) -> String { "panel.medium.\(id)" }
    func size(for id: String) -> PanelCardSize {
        if usesHalfWidth(id) { return .small }
        if Self.threeSizeSections.contains(id) { return mediumSections.contains(id) ? .medium : .large }
        return Self.flexibleSections.contains(id) ? .medium : .large
    }

    func nextSize(for id: String) -> PanelCardSize {
        let current = size(for: id)
        let choices = Self.sizes(for: id)
        guard let index = choices.firstIndex(of: current) else { return current }
        return choices[(index + 1) % choices.count]
    }

    func preview(_ interface: DeckInterface, resizing: (id: String, size: PanelCardSize)?) -> Self {
        var wide = fullWidth
        var medium = mediumSections
        if let (id, size) = resizing, Self.sizes(for: id).contains(size) {
            if size == .small {
                wide.remove(id)
            } else {
                wide.insert(id)
                if size == .medium { medium.insert(id) } else { medium.remove(id) }
            }
        }
        return Self(interface, fullWidth: wide, mediumSections: medium)
    }

    static func fullWidthKey(_ id: String) -> String { "panel.fullWidth.\(id)" }

    static func isHalfWidth(_ sectionID: String, fullWidth: Set<String> = defaultFullWidth) -> Bool {
        flexibleSections.contains(sectionID) && !fullWidth.contains(sectionID)
    }
    func usesHalfWidth(_ id: String) -> Bool { Self.isHalfWidth(id, fullWidth: fullWidth) }
    // Larger cards retain their original rows when they span both columns.
    func usesIconTile(_ id: String) -> Bool { Self.alwaysIconTiles.contains(id) || usesHalfWidth(id) }

    /// Budget for the tallest form of each built-in card before live data arrives.
    /// Leave room for uptime, Edit Controls, and the outer panel margins.
    static func initialHiddenModules(_ orderedIDs: [String], screenHeight: CGFloat) -> Set<String> {
        let heights: [String: CGFloat] = [
            "display": 90, "sound": 90, "mediakeys": 68, "cpu": 190,
            "memory": 138, "disk": 68, "network": 124, "sensors": 200, "clipboard": 52
        ]
        let layout = PanelTileLayout()
        var remaining = max(0, screenHeight - 130)
        var hasHalfRow = false
        var hidden: Set<String> = []
        for id in orderedIDs where id.hasPrefix("com.statusdeck.") {
            let section = String(id.dropFirst("com.statusdeck.".count))
            let halfWidth = isHalfWidth(section)
            guard let height = halfWidth ? layout.halfHeight : heights[section] else { continue }
            let cost = halfWidth && hasHalfRow ? 0 : height + layout.spacing
            if cost <= remaining {
                remaining -= cost
                hasHalfRow = halfWidth && !hasHalfRow
            } else {
                hidden.insert(id)
            }
        }
        return hidden
    }

    static func rows(_ sections: [DeckSection], fullWidth: Set<String> = defaultFullWidth) -> [[DeckSection]] {
        var rows: [[DeckSection]] = []
        for section in sections {
            if isHalfWidth(section.id, fullWidth: fullWidth), let last = rows.last, last.count == 1,
               isHalfWidth(last[0].id, fullWidth: fullWidth) {
                rows[rows.count - 1].append(section)
            } else {
                rows.append([section])
            }
        }
        return rows
    }
}

/// The live panel and its editor use the same row views and measure their
/// natural heights. Report geometry outside any transient drag offsets.
struct PanelCardRows<Card: View>: View {
    let tiles: PanelTileLayout
    let sections: [DeckSection]
    var dragging: String? = nil
    @ViewBuilder let card: (DeckSection) -> Card

    var body: some View {
        VStack(spacing: tiles.spacing) {
            ForEach(PanelTileLayout.rows(sections, fullWidth: tiles.fullWidth), id: \.first?.id) { row in
                HStack(alignment: .top, spacing: tiles.spacing) {
                    ForEach(row) { section in
                        card(section)
                            .background(GeometryReader { proxy in
                                Color.clear.preference(key: RowFramesKey.self, value: [
                                    section.id: proxy.frame(in: .named(PanelGeometry.coordinateSpace))
                                ])
                            })
                            .zIndex(section.id == dragging ? 1 : 0)
                    }
                    if row.count == 1, let first = row.first, tiles.usesHalfWidth(first.id) {
                        Spacer(minLength: 0)
                    }
                }
                .zIndex(row.contains(where: { $0.id == dragging }) ? 1 : 0)
            }
        }
        .frame(width: tiles.width)
    }
}

struct PanelTileGrid: View {
    @Environment(\.deckInterface) private var interface
    let tiles: PanelTileLayout
    let sections: [DeckSection]
    let hover: PanelHoverModel
    let onOpenSettings: () -> Void
    let onOpenDetail: (String) -> Void
    @Namespace private var selection
    @Environment(\.deckTheme) private var theme

    var body: some View {
        VStack(spacing: tiles.spacing) {
            if !sections.isEmpty {
                PanelCardRows(tiles: tiles, sections: sections) { section in
                    PanelRow(section: section, tiles: tiles, hover: hover, selection: selection) { onOpenDetail(section.id) }
                }
            }
            if sections.isEmpty {
                Text(DeckL("所有插件都已关闭。点击「编辑控制」开启。", "All plugins are off. Choose Edit Controls to enable them."))
                    .deckFont(size: 12)
                    .foregroundStyle(theme.secondary)
                    .padding(interface.spacing(14, minimum: 9))
                    .frame(maxWidth: .infinity)
                    .background(MenuPanelSurface())
            }
            PanelFooter(onOpenSettings: onOpenSettings)
        }
        .frame(width: tiles.width)
    }
}

// Align the two tile types without shrinking the separate 44-point toggle.
struct PanelTileIconMetrics {
    let diameter: CGFloat
    let symbolSize: CGFloat
    let inset: CGFloat
    let labelGap: CGFloat
    let hitWidth: CGFloat = 44
    private var overhang: CGFloat { (hitWidth - diameter) / 2 }
    var buttonInset: CGFloat { inset - overhang }
    var buttonGap: CGFloat { labelGap - overhang }

    init(_ interface: DeckInterface) {
        diameter = interface.spacing(36, minimum: 30)
        symbolSize = interface.spacing(17, minimum: 15)
        inset = interface.spacing(12, minimum: 7)
        labelGap = interface.spacing(9, minimum: 8)
    }
}

struct PanelTileLabel: View {
    @Environment(\.deckInterface) private var interface
    let title: String
    let value: String?
    let symbol: String
    var isActive = true
    @Environment(\.deckTheme) private var theme

    var body: some View {
        let icon = PanelTileIconMetrics(interface)
        HStack(spacing: icon.labelGap) {
            Image(systemName: symbol)
                .font(.system(size: icon.symbolSize, weight: .semibold))
                .foregroundStyle(isActive ? theme.accent : theme.roundGlyph)
                .frame(width: icon.diameter, height: icon.diameter)
                .background(isActive ? Color.white : theme.roundFill, in: Circle())
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 2) {
                Text(title).deckFont(size: 13, weight: .semibold).foregroundStyle(theme.primary)
                if let value {
                    Text(value).deckFont(size: 11.5, weight: .medium).foregroundStyle(theme.secondary)
                }
            }
            .lineLimit(1)
            .minimumScaleFactor(0.85)
            .help([title, value].compactMap { $0 }.joined(separator: " · "))
        }
    }
}

/// Keep the small on/off icon independent from the large details touch target.
struct PanelSplitTile: View {
    @Environment(\.deckInterface) private var interface
    let title: String
    let value: String
    let symbol: String
    let isActive: Bool
    var isEnabled = true
    let toggleHelp: String
    let onToggle: () -> Void
    let onDetails: () -> Void
    @Environment(\.deckTheme) private var theme

    var body: some View {
        let icon = PanelTileIconMetrics(interface)
        HStack(spacing: icon.buttonGap) {
            Button(action: onToggle) {
                Image(systemName: symbol).font(.system(size: icon.symbolSize, weight: .semibold))
                    .foregroundStyle(isActive ? theme.accent : theme.roundGlyph)
                    .frame(width: icon.diameter, height: icon.diameter)
                    .background(isActive ? Color.white : theme.roundFill, in: Circle())
                    .frame(width: icon.hitWidth, height: interface.spacing(50, minimum: 42)).contentShape(Rectangle())
            }
            .buttonStyle(.plain).disabled(!isEnabled).help(toggleHelp).accessibilityLabel(toggleHelp)
            Button(action: onDetails) {
                VStack(alignment: .leading, spacing: 2) {
                    Text(title).deckFont(size: 13, weight: .semibold).foregroundStyle(theme.primary)
                    Text(value).deckFont(size: 11.5, weight: .medium).foregroundStyle(theme.secondary)
                }
                .lineLimit(1).minimumScaleFactor(0.8)
                .frame(maxWidth: .infinity, minHeight: interface.spacing(50, minimum: 42), alignment: .leading).contentShape(Rectangle())
            }
            .buttonStyle(.plain).accessibilityLabel(title + " · " + DeckL("显示详情", "Show details"))
            .accessibilityValue(value)
            .help(value)
        }
        .padding(.leading, icon.buttonInset).padding(.trailing, 10)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

private struct PanelFooter: View {
    let onOpenSettings: () -> Void
    @Environment(\.deckTheme) private var theme

    var body: some View {
        Button(action: onOpenSettings) {
            Text(DeckL("编辑控制", "Edit Controls"))
                .deckFont(size: 12, weight: .semibold)
                .foregroundStyle(theme.primary)
                .padding(.horizontal, 14)
                .padding(.vertical, 6)
                .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .background(MenuPanelSurface(cornerRadius: 16))
        .padding(.vertical, 2)
    }
}

private struct PanelCardSizeKey: EnvironmentKey {
    static let defaultValue = PanelCardSize.large
}

private struct OpenPanelDetailKey: EnvironmentKey {
    static let defaultValue: (() -> Void)? = nil
}

extension EnvironmentValues {
    var panelCardSize: PanelCardSize {
        get { self[PanelCardSizeKey.self] }
        set { self[PanelCardSizeKey.self] = newValue }
    }

    var isHalfWidthPanelTile: Bool { panelCardSize == .small }

    var openPanelDetail: (() -> Void)? {
        get { self[OpenPanelDetailKey.self] }
        set { self[OpenPanelDetailKey.self] = newValue }
    }
}

struct PanelRow: View {
    let section: DeckSection
    let tiles: PanelTileLayout
    @ObservedObject var hover: PanelHoverModel
    let selection: Namespace.ID
    var editorSelected: Bool? = nil
    let onOpenDetail: () -> Void
    @Environment(\.deckTheme) private var theme

    var body: some View {
        let size = tiles.size(for: section.id)
        let halfWidth = size == .small
        // Two-size controls keep their original full-width content height.
        let mediumMonitor = size == .medium && PanelTileLayout.threeSizeSections.contains(section.id)
        let iconTile = tiles.usesIconTile(section.id)
        let split = section.id == "wifi" || section.id == "battery"
            || (halfWidth && ["display", "sound", "mediakeys"].contains(section.id))
        // Read-only rows have one click target across their full scaled bounds.
        // Rows containing sliders, switches or third-party controls keep their own gestures.
        let readOnly = ["uptime", "cpu", "memory", "disk", "network", "sensors", "clipboard"].contains(section.id)
        let wholeRowButton = section.detail != nil && (readOnly || (iconTile && !split))
        let radius = tiles.cornerRadius(for: section.id)
        let shape = RoundedRectangle(cornerRadius: radius, style: .continuous)
        Group {
            if split {
                section.row
                    .padding(.horizontal, ["sound", "display"].contains(section.id) ? tiles.horizontalInset : 0)
                    .frame(width: halfWidth ? tiles.halfWidth : tiles.width, height: tiles.halfHeight)
            } else if wholeRowButton {
                Button(action: onOpenDetail) {
                    section.row
                        .frame(height: mediumMonitor ? PanelTileLayout.mediumContentHeight : nil)
                        .padding(.horizontal, iconTile ? PanelTileIconMetrics(tiles.interface).inset : tiles.horizontalInset)
                        .padding(.vertical, iconTile ? 0 : tiles.verticalInset)
                        .frame(width: halfWidth ? tiles.halfWidth : tiles.width,
                               height: iconTile ? tiles.halfHeight : nil, alignment: .leading)
                        .contentShape(shape)
                }
                .buttonStyle(.plain)
            } else {
                section.row
                    .padding(.horizontal, tiles.horizontalInset)
                    .padding(.vertical, tiles.verticalInset)
            }
        }
            .environment(\.panelCardSize, size)
            .environment(\.openPanelDetail, section.detail == nil ? nil : onOpenDetail)
            .modifier(EditorRowTransition(editorSelected: editorSelected, size: size, tiles: tiles))
            .frame(maxWidth: halfWidth ? tiles.halfWidth : .infinity, alignment: .leading)
            .contentShape(shape)
            .onTapGesture {
                if !wholeRowButton, section.detail != nil { onOpenDetail() }
            }
            .accessibilityAction(named: Text(DeckL("显示详情", "Show details"))) {
                if section.detail != nil { onOpenDetail() }
            }
            .deckPointerGlow(cornerRadius: radius)
            .background {
                ZStack {
                    MenuPanelSurface(cornerRadius: radius)
                    if hover.active?.section.id == section.id {
                        shape
                            .fill(theme.rowHover)
                            .matchedGeometryEffect(id: "selection", in: selection)
                    }
                }
            }
    }
}

/// Resolve spacing inside DeckThemeRoot, including for lazily opened details.
struct PanelCardStack<Content: View>: View {
    @Environment(\.deckInterface) private var interface
    @ViewBuilder let content: () -> Content

    var body: some View {
        VStack(spacing: interface.cardSpacing, content: content)
    }
}

/// The floating cards beside the panel. Scrolls only when a screen cannot fit them.
struct FlyoutColumn<Content: View>: View {
    let x: CGFloat
    let rowTop: CGFloat
    let windowHeight: CGFloat
    let onFrame: (CGRect) -> Void
    @ViewBuilder let content: () -> Content
    @State private var height: CGFloat = 0

    var body: some View {
        let columnWidth = DeckTheme.flyoutWidth + PanelGeometry.margin * 2
        let shown = min(height, windowHeight)
        ScrollView(.vertical, showsIndicators: false) {
            content()
                .padding(.horizontal, PanelGeometry.margin)
                .padding(.vertical, PanelGeometry.verticalPadding)
                .frame(width: columnWidth)
                .reportsContentHeight()
        }
        .frame(width: columnWidth, height: shown)
        .environment(\.deckUsesSharedSurface, true)
        .deckPointerGlow(insets: EdgeInsets(top: PanelGeometry.verticalPadding, leading: PanelGeometry.margin,
                                          bottom: PanelGeometry.verticalPadding, trailing: PanelGeometry.margin))
        .mask {
            RoundedRectangle(cornerRadius: DeckTheme.cardRadius, style: .continuous)
                .padding(.horizontal, PanelGeometry.margin)
                .padding(.vertical, PanelGeometry.verticalPadding)
        }
        .background {
            MenuPanelSurface()
                .padding(.horizontal, PanelGeometry.margin)
                .padding(.vertical, PanelGeometry.verticalPadding)
        }
        .padding(.leading, x - PanelGeometry.margin)
        .padding(.top, PanelGeometry.flyoutY(rowTop: rowTop, height: shown, windowHeight: windowHeight))
        // Nothing until it knows its size, so that it never appears in the wrong place.
        .opacity(height == 0 ? 0 : 1)
        .onPreferenceChange(ContentHeightKey.self) { value in
            MainActor.assumeIsolated {
                height = value
                let shown = min(value, windowHeight)
                let top = PanelGeometry.flyoutY(rowTop: rowTop, height: shown, windowHeight: windowHeight)
                onFrame(CGRect(
                    x: x,
                    y: top + PanelGeometry.verticalPadding,
                    width: DeckTheme.flyoutWidth,
                    height: max(0, shown - PanelGeometry.verticalPadding * 2)
                ))
            }
        }
    }
}

// MARK: - Panel

@MainActor
final class PanelController {
    private let manager: PluginManager
    private let store: SystemStore
    private let state: PanelState
    private let hover = PanelHoverModel()
    private let panel = FloatingPanel()
    private var currentLayout: PanelGeometry.Layout?
    private let onOpenSettings: (String?) -> Void
    private let onVisibilityChange: (Bool) -> Void
    private var clickMonitor: Any?
    private var keyMonitor: Any?
    private var localClickMonitor: Any?
    private var directTouchTap: DirectTouchTapTarget?
    private var clickGate = PointerSelectionGate()
    private var observers: [(center: NotificationCenter, token: NSObjectProtocol)] = []
    private weak var anchorButton: NSStatusBarButton?

    private var hoverTimer: Timer?
    private var intent = HoverIntent()
    private var trail: (point: CGPoint, time: TimeInterval)?
    private var sectionToShow: String?

    private(set) var isOpen = false

    init(
        manager: PluginManager,
        store: SystemStore,
        state: PanelState,
        onOpenSettings: @escaping (String?) -> Void,
        onVisibilityChange: @escaping (Bool) -> Void
    ) {
        self.manager = manager
        self.store = store
        self.state = state
        self.onOpenSettings = onOpenSettings
        self.onVisibilityChange = onVisibilityChange
    }

    func toggle(from button: NSStatusBarButton?) {
        if isOpen, anchorButton === button {
            close()
        } else {
            open(from: button)
        }
    }

    func open(from button: NSStatusBarButton?, showing sectionID: String? = nil) {
        anchorButton?.isHighlighted = false
        anchorButton = button
        button?.isHighlighted = true
        sectionToShow = sectionID

        if !isOpen {
            isOpen = true
            onVisibilityChange(true)
        }

        hover.reset()
        store.processTransfers.show(nil)
        intent = HoverIntent()
        clickGate.reset()

        let buttonWindow = button?.window
        let screen = buttonWindow?.screen ?? NSScreen.main
        let visible = screen?.visibleFrame ?? .zero
        let tiles = manager.panelLayout
        let width = tiles.interface.points(tiles.width)
        let anchor = buttonWindow?.frame ?? NSRect(x: visible.maxX - width, y: visible.maxY, width: width, height: 0)
        let layout = PanelGeometry.layout(anchor: anchor, visible: visible, tiles: tiles)
        currentLayout = layout

        panel.setFrame(layout.window, display: false)
        let hosting = NSHostingView(rootView: PanelRoot(
            layout: layout,
            manager: manager,
            state: state,
            hover: hover,
            onOpenSettings: onOpenSettings,
            onOpenDetail: { [weak self] id in
                self?.openDetailFromClick(id)
            }
        ))
        hosting.sizingOptions = []
        directTouchTap = DirectTouchTapTarget(view: hosting) { [weak self] point in
            guard let self else { return }
            let location = tiles.interface.canvasPoint(point)
            if let id = PanelGeometry.row(at: location, frames: self.hover.rowFrames) {
                self.openDetailFromClick(id)
            }
        }
        panel.contentView = hosting
        panel.ignoresMouseEvents = false
        panel.makeKeyAndOrderFront(nil)
        installMonitors()
        startTracking()
    }

    func close() {
        guard isOpen else { return }
        isOpen = false
        anchorButton?.isHighlighted = false
        stopTracking()
        hover.reset()
        store.processTransfers.show(nil)
        panel.orderOut(nil)
        removeMonitors()
        onVisibilityChange(false)
        // Dropping the hosting view stops all SwiftUI work while closed. This can be
        // running inside a button of that very view, so it waits for the event to
        // finish, and leaves alone a panel reopened in the meantime.
        DispatchQueue.main.async { [weak self] in
            MainActor.assumeIsolated {
                guard let self, !self.isOpen else { return }
                self.panel.contentView = nil
            }
        }
    }

    // MARK: Pointer

    private func startTracking() {
        hoverTimer?.invalidate()
        trail = nil
        // Common modes, so that a scroll in progress does not freeze it.
        let timer = Timer(timeInterval: 1.0 / 60, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.trackPointer() }
        }
        RunLoop.main.add(timer, forMode: .common)
        hoverTimer = timer
    }

    private func stopTracking() {
        hoverTimer?.invalidate()
        hoverTimer = nil
    }

    private func trackPointer() {
        // A drag on a slider or an open menu may cross other rows and must not switch.
        if NSEvent.pressedMouseButtons != 0 || RunLoop.current.currentMode == .eventTracking { return }

        if let id = sectionToShow, hover.rowFrames[id] != nil {
            sectionToShow = nil
            intent.force(id)
            show(id)
            return
        }

        guard clickGate.permitsHover(at: NSEvent.mouseLocation) else { return }

        guard let interface = currentLayout?.tiles.interface else { return }
        let point = interface.canvasPoint(PanelGeometry.localPoint(NSEvent.mouseLocation, window: panel.frame))
        let now = ProcessInfo.processInfo.systemUptime
        let previous = trail?.point ?? point
        if hover.drilldown == nil || hover.active.flatMap({ currentLayout?.drilldownPosition(beside: $0.flyoutX) }) != nil {
            hover.trackDrilldown(at: point, from: previous, now: now)
        }
        let flyouts = [hover.flyoutFrame, hover.drilldownFrame].compactMap { $0 }
        let isOverFlyout = flyouts.contains { $0.contains(point) }
        let isOverPanel = hover.panelFrame.contains(point)

        // Keep touch/click input enabled even while the mouse is elsewhere.
        // The local click monitor dismisses blank parts of this composite window.

        let rowID = !isOverFlyout && isOverPanel ? PanelGeometry.row(at: point, frames: hover.rowFrames) : nil
        let isHeading = flyouts.contains { flyout in
            HoverIntent.isHeading(from: previous, to: point, toward: flyout)
        }

        if let next = intent.update(rowID: rowID, isHeadingToFlyout: isHeading, now: now) {
            show(next)
        }

        if trail == nil || now - (trail?.time ?? 0) > 0.1 {
            trail = (point, now)
        }
    }

    private func openDetailFromClick(_ id: String) {
        clickGate.hold(at: NSEvent.mouseLocation)
        intent.force(id)
        show(id)
    }

    private func show(_ id: String) {
        let section = manager.activePlugins.flatMap(\.sections).first { $0.id == id }
        let displaysDetail = section?.detail != nil && hover.rowFrames[id] != nil && currentLayout != nil
        let transferSource: TransferSource? = switch id {
        case "disk": .disk
        case "network": .network
        default: nil
        }
        store.processTransfers.show(displaysDetail ? transferSource : nil)
        withAnimation(.spring(response: 0.13, dampingFraction: 0.92)) {
            hover.resetDrilldown()
            if let section, section.detail != nil, let frame = hover.rowFrames[id], let currentLayout {
                hover.flyoutFrame = nil
                hover.active = PanelHoverModel.Active(section: section, rowTop: frame.minY,
                                                     flyoutX: currentLayout.flyoutPosition(for: frame))
            } else {
                hover.active = nil
                hover.flyoutFrame = nil
            }
        }
    }

    // MARK: Closing

    private func installMonitors() {
        // `--pin-panel` keeps it open while other things are used, for checking the interface.
        guard clickMonitor == nil, !CommandLine.arguments.contains("--pin-panel") else { return }
        clickMonitor = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] _ in
            MainActor.assumeIsolated { self?.close() }
        }
        localClickMonitor = NSEvent.addLocalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] event in
            guard let self, event.window === self.panel else { return event }
            guard let interface = self.currentLayout?.tiles.interface else { return event }
            let point = interface.canvasPoint(CGPoint(x: event.locationInWindow.x,
                                                       y: self.panel.frame.height - event.locationInWindow.y))
            let frames = [self.hover.panelFrame, self.hover.flyoutFrame, self.hover.drilldownFrame].compactMap { $0 }
            if !frames.contains(where: { $0.contains(point) }) { self.close(); return nil }
            return event
        }
        keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            if event.keyCode == 53, let self, event.window === self.panel { // Esc
                MainActor.assumeIsolated {
                    if self.hover.drilldown != nil { self.hover.closeDrilldown() } else { self.close() }
                }
                return nil
            }
            return event
        }
        let closeOn: (NotificationCenter, Notification.Name, AnyObject?) -> Void = { [weak self] center, name, object in
            let token = center.addObserver(forName: name, object: object, queue: .main) { _ in
                MainActor.assumeIsolated { self?.close() }
            }
            self?.observers.append((center, token))
        }
        closeOn(NSWorkspace.shared.notificationCenter, NSWorkspace.activeSpaceDidChangeNotification, nil)
        // Another app took the keyboard, as with ⌘Tab. Glass without focus would turn grey.
        closeOn(NotificationCenter.default, NSWindow.didResignKeyNotification, panel)
        // Undocking can leave a nonactivating key panel on a removed screen.
        // Dismiss it so Return and other typing return to the underlying app.
        closeOn(NotificationCenter.default, NSApplication.didChangeScreenParametersNotification, nil)
        closeOn(NSWorkspace.shared.notificationCenter, NSWorkspace.didWakeNotification, nil)
    }

    private func removeMonitors() {
        if let clickMonitor { NSEvent.removeMonitor(clickMonitor) }
        if let keyMonitor { NSEvent.removeMonitor(keyMonitor) }
        if let localClickMonitor { NSEvent.removeMonitor(localClickMonitor) }
        for observer in observers { observer.center.removeObserver(observer.token) }
        clickMonitor = nil
        keyMonitor = nil
        localClickMonitor = nil
        observers = []
    }
}

// MARK: - HUD

/// The level shown when a key or scroll changes something with no visible control:
/// a sheet of glass at the top right, where macOS 26 shows its own. Drawn here rather
/// than through Apple's private OSD framework, which MonitorControl uses, so it cannot
/// break with a system update.
@MainActor
final class HUDController {
    private final class Levels: ObservableObject {
        @Published var interface = DeckInterface()
        @Published var symbol = "sun.max.fill"
        @Published var value = 0.0
        @Published var title: String?
    }

    private struct HUDView: View {
        @ObservedObject var levels: Levels
        @Environment(\.deckTheme) private var theme

        var body: some View {
            HStack(spacing: 11) {
                Image(systemName: levels.symbol)
                    .font(.system(size: 18, weight: .medium))
                    .foregroundStyle(theme.primary)
                    .frame(width: 26)
                VStack(alignment: .leading, spacing: 6) {
                    if let title = levels.title {
                        Text(title)
                            .deckFont(size: 12, weight: .medium)
                            .foregroundStyle(theme.primary)
                            .lineLimit(1)
                    }
                    DeckBar(value: levels.value, height: 6)
                }
                Text(Format.percent(levels.value))
                    .deckFont(size: 12)
                    .monospacedDigit()
                    .foregroundStyle(theme.secondary)
                    .fixedSize(horizontal: true, vertical: false)
                    .frame(minWidth: 36, alignment: .trailing)
            }
            .padding(.horizontal, 16)
            .frame(width: HUDController.size.width, height: HUDController.size.height)
            .background(DeckCardBackground())
            .padding(PanelGeometry.margin)
            .scaledWindow(levels.interface, size: HUDController.windowSize(levels.interface))
        }
    }

    fileprivate static let size = CGSize(width: 290, height: 62)

    static func windowSize(_ interface: DeckInterface) -> CGSize {
        CGSize(width: interface.points(size.width + 2 * PanelGeometry.margin),
               height: interface.points(size.height + 2 * PanelGeometry.margin))
    }

    private let levels = Levels()
    private lazy var panel: NSPanel = {
        let panel = FloatingPanel()
        panel.ignoresMouseEvents = true
        let hosting = NSHostingView(rootView: DeckThemeRoot { HUDView(levels: levels) })
        hosting.sizingOptions = []
        panel.contentView = hosting
        return panel
    }()
    private var hideWork: DispatchWorkItem?

    func show(symbol: String, value: Double, title: String?) {
        levels.symbol = symbol
        levels.value = value
        levels.title = title

        // On the screen in use, which for a key press is the one with the pointer.
        let screen = NSScreen.screens.first { NSMouseInRect(NSEvent.mouseLocation, $0.frame, false) } ?? NSScreen.main
        let visible = screen?.visibleFrame ?? .zero
        let interface = DeckInterface(defaults: .standard)
        if levels.interface != interface { levels.interface = interface }
        let size = Self.windowSize(interface)
        let origin = CGPoint(x: visible.maxX - size.width - 2, y: visible.maxY - size.height - 2)
        panel.setFrame(NSRect(origin: origin, size: size), display: true)
        panel.orderFrontRegardless()

        hideWork?.cancel()
        let work = DispatchWorkItem { [weak self] in
            MainActor.assumeIsolated { self?.panel.orderOut(nil) }
        }
        hideWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.4, execute: work)
    }
}
