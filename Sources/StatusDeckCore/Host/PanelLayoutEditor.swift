import AppKit
import StatusDeckKit
import SwiftUI

/// Only borrow space from the screen while the editor is open. On small
/// screens the editor takes over the detail column and keeps the sidebar.
@MainActor
final class PanelEditorWindow: NSObject, ObservableObject {
    static let width: CGFloat = DeckTheme.panelWidth + 49
    @Published private(set) var isPresented = false
    @Published private(set) var transitionWidth: CGFloat?
    var detailWidth: CGFloat = 0
    private var transitionID = 0
    private var originalFrame: NSRect?
    private var expandedFrame: NSRect?
    weak var window: NSWindow? {
        didSet {
            guard window !== oldValue else { return }
            NotificationCenter.default.removeObserver(self, name: NSWindow.willCloseNotification, object: oldValue)
            if let window {
                NotificationCenter.default.addObserver(self, selector: #selector(windowWillClose),
                                                       name: NSWindow.willCloseNotification, object: window)
            }
        }
    }

    func toggle(reduceMotion: Bool) {
        guard transitionWidth == nil else { return }
        if isPresented { close(animated: !reduceMotion); return }
        let animated = !reduceMotion
        if let window, let screen = window.screen?.visibleFrame, !window.styleMask.contains(.fullScreen),
           window.frame.width < SettingsWindowSize.minimum.width + Self.width {
            let frame = window.frame
            var larger = frame
            larger.size.width = min(frame.width + Self.width, screen.width)
            larger.origin.x = max(screen.minX, min(frame.minX, screen.maxX - larger.width))
            if larger.width > frame.width && larger.width >= SettingsWindowSize.minimum.width + Self.width {
                originalFrame = frame
                expandedFrame = larger
                resize(window, to: larger, opening: true, animated: animated)
                return
            }
        }
        withAnimation(animated ? .easeInOut(duration: 0.23) : nil) { isPresented = true }
    }

    @objc private func windowWillClose() {
        transitionID += 1
        transitionWidth = nil
        close(animated: false)
    }

    private func close(animated: Bool) {
        defer {
            originalFrame = nil
            expandedFrame = nil
        }
        if let window, let originalFrame, let expandedFrame, window.frame.size == expandedFrame.size {
            let restored = originalFrame.offsetBy(dx: window.frame.minX - expandedFrame.minX,
                                                  dy: window.frame.minY - expandedFrame.minY)
            resize(window, to: window.constrainFrameRect(restored, to: window.screen), opening: false, animated: animated)
        } else {
            withAnimation(animated ? .easeInOut(duration: 0.21) : nil) { isPresented = false }
        }
    }

    /// Lay out both columns once and reveal them by moving the window edge.
    /// Reflowing the form on every frame would briefly hide the middle column.
    private func resize(_ window: NSWindow, to target: NSRect, opening: Bool, animated: Bool) {
        guard animated, detailWidth > 0 else {
            window.setFrame(target, display: true)
            isPresented = opening
            return
        }
        transitionID += 1
        let request = transitionID
        transitionWidth = detailWidth + max(0, target.width - window.frame.width)
        if opening { isPresented = true }
        NSAnimationContext.runAnimationGroup { context in
            context.duration = opening ? 0.26 : 0.22
            context.timingFunction = CAMediaTimingFunction(name: .easeInEaseOut)
            window.animator().setFrame(target, display: true)
        } completionHandler: { [weak self] in
            MainActor.assumeIsolated {
                guard let self, self.transitionID == request else { return }
                self.isPresented = opening
                self.transitionWidth = nil
            }
        }
    }
}

struct PanelEditorWindowReader: NSViewRepresentable {
    let editor: PanelEditorWindow
    final class Reader: NSView {
        weak var editor: PanelEditorWindow?
        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            editor?.window = window
        }
    }
    func makeNSView(context: Context) -> Reader {
        let view = Reader()
        view.editor = editor
        return view
    }
    func updateNSView(_ nsView: Reader, context: Context) {}
}

enum PanelEditorGrid {
    // Prefer the row under the pointer even when the neighbouring row has
    // a much smaller height. The empty half of a row is a drop target too.
    static func target(at point: CGPoint, frames: [String: CGRect]) -> String? {
        func distance(_ frame: CGRect) -> CGFloat {
            max(0, frame.minY - point.y, point.y - frame.maxY)
        }
        return frames.min {
            let a = distance($0.value), b = distance($1.value)
            if a != b { return a < b }
            return abs($0.value.midX - point.x) < abs($1.value.midX - point.x)
        }?.key
    }

    /// Measure from mouse-down, even while the card beneath the grip animates.
    /// A short drag changes one level. A longer drag can cross both levels.
    static func resized(size: PanelCardSize, translation: CGSize) -> PanelCardSize {
        let motion = abs(translation.height) > abs(translation.width) ? translation.height : translation.width
        guard abs(motion) > 14 else { return size }
        let steps = abs(motion) >= 90 ? 2 : 1
        let next = size.rawValue + (motion > 0 ? steps : -steps)
        return PanelCardSize(rawValue: next) ?? (motion > 0 ? .large : .small)
    }

    static func resized(full: Bool, translation: CGFloat) -> Bool {
        if translation > 14 { return true }
        if translation < -14 { return false }
        return full
    }
}

/// A single ForEach keeps card and pointer identities alive when two halves
/// become separate rows. The row grouping still comes from the live panel.
private struct EditorCardLayout: Layout {
    let tiles: PanelTileLayout
    let rows: [[String]]

    init(tiles: PanelTileLayout, sections: [DeckSection]) {
        self.tiles = tiles
        rows = PanelTileLayout.rows(sections, fullWidth: tiles.fullWidth).map { $0.map(\.id) }
    }

    private func arrange(_ subviews: Subviews, at origin: CGPoint?) -> CGFloat {
        var y: CGFloat = 0
        var index = 0
        for row in rows {
            var height: CGFloat = 0
            if index > 0 { y += tiles.spacing }
            for (column, id) in row.enumerated() {
                guard index < subviews.count else { return y }
                let width = tiles.usesHalfWidth(id) ? tiles.halfWidth : tiles.width
                let proposal = ProposedViewSize(width: width, height: nil)
                let view = subviews[index]
                height = max(height, view.sizeThatFits(proposal).height)
                if let origin {
                    let x = CGFloat(column) * (tiles.halfWidth + tiles.spacing)
                    view.place(at: CGPoint(x: origin.x + x, y: origin.y + y), anchor: .topLeading, proposal: proposal)
                }
                index += 1
            }
            y += height
        }
        return y
    }

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        CGSize(width: tiles.width, height: arrange(subviews, at: nil))
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        _ = arrange(subviews, at: bounds.origin)
    }
}

/// Keep the incoming labels at their intrinsic width while the surface
/// resizes. The container moves with the other cards, including on reorder.
struct EditorRowTransition: ViewModifier {
    let editorSelected: Bool?
    let size: PanelCardSize
    let tiles: PanelTileLayout
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func body(content: Content) -> some View {
        if let editorSelected, !reduceMotion {
            let width = size == .small ? tiles.halfWidth : tiles.width
            ZStack(alignment: .leading) {
                content
                    .frame(width: width, alignment: .leading)
                    .transaction { transaction in
                        // Keep position animations on neighbouring cards.
                        if editorSelected { transaction.animation = nil }
                    }
                    .id(size)
                    .transition(.asymmetric(insertion: .opacity.animation(.easeOut(duration: 0.14).delay(0.06)),
                                            removal: .opacity.animation(.easeOut(duration: 0.06))))
            }
            .frame(width: width, alignment: .leading)
            .clipped()
        } else {
            content
        }
    }
}

/// Using a Shape keeps the edge on the animated bounds even between layouts.
private struct EditorSelectionRing: Shape {
    var radius: CGFloat
    var line: CGFloat
    var animatableData: CGFloat {
        get { radius }
        set { radius = newValue }
    }

    func path(in rect: CGRect) -> Path {
        var path = RoundedRectangle(cornerRadius: radius, style: .continuous).path(in: rect)
        let inside = RoundedRectangle(cornerRadius: max(0, radius - line), style: .continuous)
        path.addPath(inside.path(in: rect.insetBy(dx: line, dy: line)))
        return path
    }
}

struct PanelLayoutEditor: View {
    @ObservedObject var manager: PluginManager
    @Binding var selection: String?
    let close: () -> Void
    @StateObject private var hover = PanelHoverModel()
    @Namespace private var highlight
    @State private var frames: [String: CGRect] = [:]
    @State private var moving: (id: String, offset: CGSize, point: CGPoint)?
    @State private var resizing: (id: String, size: PanelCardSize)?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.deckInterface) private var interface

    var body: some View {
        let entries = manager.panelEntries.filter(\.isEnabled)
        let sections = entries.flatMap { $0.plugin?.sections ?? [] }
        let saved = manager.panelLayout
        let tiles = saved.preview(interface, resizing: resizing)
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text(DeckL("面板排序", "Arrange cards")).font(.headline)
                Spacer()
                if let id = entries.first(where: { $0.id == selection })?.sectionID,
                   PanelTileLayout.flexibleSections.contains(id) {
                    CardSizePicker(id: id, selection: Binding(
                        get: { tiles.size(for: id) },
                        set: { manager.setCardSize($0, for: id) }
                    ))
                    .labelsHidden()
                    .controlSize(.small)
                    .frame(maxWidth: 184, alignment: .trailing)
                    .accessibilityIdentifier("layout.size.\(id)")
                }
                Button(action: close) {
                    Image(systemName: "xmark.circle.fill").foregroundStyle(.secondary).font(.title3)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(DeckL("收起排序", "Close editor"))
            }
            .frame(minHeight: 22)
            .padding(.horizontal, 20).padding(.top, 16)
            Text(DeckL("拖动卡片排序。选中后，拖动右下角调整大小。",
                       "Drag to reorder. Select a card, then drag its lower-right corner to resize."))
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                .padding(.horizontal, 20).padding(.top, 8).padding(.bottom, 14)
            Divider()
            ScrollViewReader { scroll in
                ScrollView(.vertical, showsIndicators: true) {
                    if sections.isEmpty {
                        Text(DeckL("在左侧开启栏目后，即可在这里排序。", "Turn on a section in the sidebar to arrange it here."))
                            .font(.callout).foregroundStyle(.secondary).padding()
                    } else {
                        EditorCardLayout(tiles: tiles, sections: sections) {
                            ForEach(sections) { section in
                                if let entry = entries.first(where: { $0.sectionID == section.id }) {
                                    card(section, entry: entry, tiles: tiles, entries: entries,
                                         savedSize: saved.size(for: section.id))
                                        .background(GeometryReader { proxy in
                                            Color.clear.preference(key: RowFramesKey.self, value: [
                                                section.id: proxy.frame(in: .named(PanelGeometry.coordinateSpace))
                                            ])
                                        })
                                        .zIndex(moving?.id == section.id || resizing?.id == section.id ? 1 : 0)
                                        .id(entry.id)
                                }
                            }
                        }
                        .animation(cardMotion, value: tiles.fullWidth)
                        .animation(cardMotion, value: tiles.mediumSections)
                        .animation(cardMotion, value: sections.map(\.id))
                        .coordinateSpace(name: PanelGeometry.coordinateSpace)
                        .onPreferenceChange(RowFramesKey.self) { newFrames in
                            MainActor.assumeIsolated { frames = newFrames }
                        }
                        .modifier(MenuPanelPalette())
                        .padding(.vertical, 20)
                        .frame(maxWidth: .infinity)
                    }
                }
                .onChange(of: selection) { id in
                    guard let id, entries.contains(where: { $0.id == id }) else { return }
                    scroll.scrollTo(id)
                }
            }
        }
        .background(.thinMaterial)
        .onAppear { manager.editorVisibilityChanged(true) }
        .onDisappear { manager.editorVisibilityChanged(false) }
    }

    private var cardMotion: Animation? {
        reduceMotion ? nil : .interactiveSpring(response: 0.32, dampingFraction: 0.9, blendDuration: 0.1)
    }

    private func card(_ section: DeckSection, entry: PluginManager.Entry,
                      tiles: PanelTileLayout, entries: [PluginManager.Entry], savedSize: PanelCardSize) -> some View {
        let id = section.id
        let selected = selection == entry.id
        let size = tiles.size(for: id)
        let full = size != .small
        let threeSizes = PanelTileLayout.threeSizeSections.contains(id)
        let radius = tiles.cornerRadius(for: id)
        let shape = RoundedRectangle(cornerRadius: radius, style: .continuous)
        let active = moving?.id == id
        let target = moving.map { PanelEditorGrid.target(at: $0.point, frames: frames) == id } == true && !active
        let resize = selected && PanelTileLayout.flexibleSections.contains(id)
        return PanelRow(section: section, tiles: tiles, hover: hover, selection: highlight, editorSelected: selected, onOpenDetail: {})
            // Keep the actual labels and sliders bright, but never send input
            // to a live system control from the layout editor.
            .allowsHitTesting(false)
            .accessibilityHidden(true)
            .overlay {
                if target || selected || active {
                    EditorSelectionRing(radius: radius, line: target ? 2.5 : 1.8)
                        .fill(Color.accentColor, style: FillStyle(eoFill: true))
                        .background(shape.fill(Color.accentColor.opacity(target ? 0.14 : 0.025)))
                }
            }
            .overlay(alignment: .bottomTrailing) {
                if resize {
                    Image(systemName: threeSizes ? "arrow.up.left.and.arrow.down.right" : "arrow.left.and.right")
                        .font(.system(size: 10, weight: .bold)).foregroundStyle(.white)
                        .frame(width: 18, height: 18)
                        .background(Color.accentColor, in: Circle())
                        .overlay(Circle().strokeBorder(.white.opacity(0.9), lineWidth: 1.4))
                        .shadow(color: .black.opacity(0.18), radius: 2, y: 1)
                        .offset(x: 7, y: 6)
                        .accessibilityHidden(true)
                }
            }
            .overlay {
                CardPointer(resizable: resize) { resize, delta, start, ended in
                    if ended {
                        moving = nil
                        resizing = nil
                        selection = entry.id
                    }
                    guard abs(delta.width) > 3 || abs(delta.height) > 3 else { return }
                    if resize {
                        let proposed: PanelCardSize
                        if threeSizes {
                            proposed = PanelEditorGrid.resized(size: savedSize, translation: delta)
                        } else {
                            let wide = PanelEditorGrid.resized(full: savedSize != .small, translation: delta.width)
                            proposed = wide ? .medium : .small
                        }
                        if ended {
                            manager.setCardSize(proposed, for: id)
                        } else if resizing?.id != id || resizing?.size != proposed {
                            resizing = (id, proposed)
                        }
                    } else if let frame = frames[id] {
                        let point = CGPoint(x: frame.minX + start.x + delta.width, y: frame.minY + start.y + delta.height)
                        if !ended {
                            moving = (id, delta, point)
                        } else if let destination = PanelEditorGrid.target(at: point, frames: frames),
                                  let other = entries.first(where: { $0.sectionID == destination }) {
                            withAnimation(cardMotion) {
                                // Dropping into the empty right slot always places
                                // this half after its neighbour, from either direction.
                                let rightSlot = !full && tiles.usesHalfWidth(destination)
                                    && point.x > (frames[destination]?.maxX ?? tiles.width)
                                manager.movePanelEntry(entry.id, onto: other.id, after: rightSlot ? true : nil)
                            }
                        }
                    }
                }
                .padding(.trailing, resize ? -7 : 0)
                .padding(.bottom, resize ? -6 : 0)
                .accessibilityElement(children: .ignore)
                .accessibilityIdentifier("layout.card.\(id)")
                .accessibilityLabel(section.title)
                .accessibilityValue(size.title)
                .accessibilityAction { selection = entry.id }
                .accessibilityAction(named: Text(DeckL("卡片大小", "Card size"))) {
                    manager.setCardSize(tiles.nextSize(for: id), for: id)
                }
                .accessibilityAdjustableAction { direction in
                    guard let index = entries.firstIndex(where: { $0.id == entry.id }) else { return }
                    let destination = index + (direction == .increment ? 1 : -1)
                    if entries.indices.contains(destination) {
                        manager.movePanelEntry(entry.id, onto: entries[destination].id)
                    }
                }
            }
            .offset(active ? moving?.offset ?? .zero : .zero)
    }
}

/// Track the entire press in one view. Crossing a neighbour or moving the
/// card underneath the pointer must never turn resizing into a reorder.
private struct CardPointer: NSViewRepresentable {
    let resizable: Bool
    let handle: (Bool, CGSize, CGPoint, Bool) -> Void
    @Environment(\.isEnabled) private var enabled

    final class Surface: NSView {
        var handler: ((Bool, CGSize, CGPoint, Bool) -> Void)?
        var resizable = false
        private var start: (window: NSPoint, local: NSPoint, resize: Bool)?
        override var isFlipped: Bool { true }
        override var mouseDownCanMoveWindow: Bool { false }
        override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
        private var grip: NSRect { NSRect(x: bounds.maxX - 32, y: bounds.maxY - 30, width: 32, height: 30) }

        override func resetCursorRects() {
            addCursorRect(bounds, cursor: .openHand)
            if resizable { addCursorRect(grip, cursor: .resizeLeftRight) }
        }

        override func mouseDown(with event: NSEvent) {
            let local = convert(event.locationInWindow, from: nil)
            start = (event.locationInWindow, local, resizable && grip.contains(local))
        }
        override func mouseDragged(with event: NSEvent) { track(event, ended: false) }
        override func mouseUp(with event: NSEvent) {
            track(event, ended: true)
            start = nil
        }

        private func track(_ event: NSEvent, ended: Bool) {
            guard var start else { return }
            if !ended && !start.resize, let clip = enclosingScrollView?.contentView {
                let origin = clip.bounds.origin
                _ = autoscroll(with: event)
                start.window.y += clip.isFlipped ? clip.bounds.minY - origin.y : origin.y - clip.bounds.minY
                self.start = start
            }
            let delta = CGSize(width: event.locationInWindow.x - start.window.x,
                               height: start.window.y - event.locationInWindow.y)
            handler?(start.resize, delta, start.local, ended)
        }
    }

    func makeNSView(context: Context) -> Surface { Surface() }
    func updateNSView(_ view: Surface, context: Context) {
        view.handler = enabled ? handle : nil
        if resizable != view.resizable {
            view.resizable = resizable
            view.window?.invalidateCursorRects(for: view)
        }
    }
}
