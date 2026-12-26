import AppKit
import StatusDeckKit
import SwiftUI
import Testing
@testable import StatusDeckCore

@Suite("Interface preferences")
struct InterfaceTests {
    @Test func defaultsMatchExistingLayoutAndOutOfRangeSizesAreBounded() {
        let standard = DeckInterface()
        #expect(standard.points(13) == 13)
        #expect(!standard.compact)
        #expect(standard.cardSpacing == DeckTheme.cardSpacing)
        let tiles = PanelTileLayout(standard)
        #expect(tiles.width == 300)
        #expect(tiles.halfWidth == 144)
        #expect(tiles.halfHeight == 65)
        #expect(tiles.spacing == 12)
        #expect(tiles.verticalInset == 13)
        #expect(DeckInterface(scalePercent: Int.min).scalePercent == 50)
        #expect(DeckInterface(scalePercent: Int.max).scalePercent == 125)
    }

    @Test func standardDensityKeepsTheOriginalCornersAndIconPlacementAtEveryZoom() {
        for zoom in stride(from: 50, through: 125, by: 5) {
            let interface = DeckInterface(scalePercent: zoom, densityPercent: 100)
            let icon = PanelTileIconMetrics(interface)
            #expect(icon.diameter == 36 && icon.symbolSize == 17)
            #expect(icon.inset == 12 && icon.labelGap == 9)
            #expect(icon.buttonInset == 8 && icon.buttonGap == 5)
            for widths in [PanelTileLayout.defaultFullWidth, PanelTileLayout.flexibleSections] {
                let tiles = PanelTileLayout(interface, fullWidth: widths)
                #expect(tiles.horizontalInset == 15 && tiles.verticalInset == 13)
                #expect(tiles.spacing == 12 && tiles.halfHeight == 65)
                for id in ["wifi", "bluetooth", "inputsource", "battery"] {
                    #expect(tiles.cornerRadius(for: id) == 32.5)
                }
                for id in ["host.uptime", "clipboard", "cpu", "display"] {
                    #expect(tiles.cornerRadius(for: id) == 24)
                }
            }
        }
    }

    @Test func tightestLayoutUsesTheFormerSeventyPercentMeasurementsWithRounderCorners() {
        let tight = DeckInterface(densityPercent: 50)
        let tiles = PanelTileLayout(tight)
        let icon = PanelTileIconMetrics(tight)
        #expect(abs(tiles.spacing - 7.2) < 0.001)
        #expect(abs(tiles.halfWidth - 146.4) < 0.001)
        #expect(abs(tiles.halfHeight - 52.4) < 0.001)
        #expect(abs(tiles.horizontalInset - 12.6) < 0.001)
        #expect(abs(tiles.verticalInset - 8.2) < 0.001)
        #expect(abs(icon.diameter - 32.4) < 0.001)
        #expect(abs(tight.spacing(56, minimum: 38) - 45.2) < 0.001)
        for id in ["cpu", "display", "wifi", "battery", "bluetooth", "inputsource"] {
            #expect(tiles.cornerRadius(for: id) == 20)
        }
        for id in ["host.uptime", "clipboard"] {
            #expect(tiles.cornerRadius(for: id) == 14)
        }
        let middle = PanelTileLayout(DeckInterface(densityPercent: 75))
        #expect(abs(middle.spacing - 9.6) < 0.001)
        #expect(abs(middle.halfHeight - 58.7) < 0.001)
    }

    @Test func compactCornersFollowCardHeightAndBothIconColumnsLineUp() {
        var last = [String: CGFloat]()
        for density in stride(from: 50, through: 100, by: 5) {
            let interface = DeckInterface(densityPercent: density)
            let tiles = PanelTileLayout(interface)
            let icon = PanelTileIconMetrics(interface)
            #expect(icon.buttonInset >= 0 && icon.buttonGap >= 0)
            #expect(icon.hitWidth == 44)
            #expect(abs(icon.buttonInset + icon.hitWidth / 2 - (icon.inset + icon.diameter / 2)) < 0.001)
            #expect(abs(icon.buttonInset + icon.hitWidth + icon.buttonGap - (icon.inset + icon.diameter + icon.labelGap)) < 0.001)
            #expect(tiles.halfHeight - icon.diameter >= 14)
            #expect(tiles.cornerRadius(for: "wifi") <= tiles.halfHeight / 2)
            for id in ["host.uptime", "wifi", "battery", "cpu"] {
                let radius = tiles.cornerRadius(for: id)
                #expect(radius > last[id, default: 0])
                last[id] = radius
            }
            if density == 50 {
                #expect(tiles.cornerRadius(for: "wifi") == tiles.cornerRadius(for: "cpu"))
                #expect(tiles.cornerRadius(for: "host.uptime") < tiles.cornerRadius(for: "cpu"))
            }
        }
    }

    @Test func bothDensitiesFitTheGridAtEveryScale() {
        for percent in stride(from: 50, through: 125, by: 5) {
            let regular = DeckInterface(scalePercent: percent)
            let compact = DeckInterface(scalePercent: percent, compact: true)
            let full = PanelTileLayout(regular)
            let tight = PanelTileLayout(compact)
            #expect(regular.points(13) == compact.points(13))
            #expect(full.width == tight.width)
            #expect(tight.spacing < full.spacing)
            #expect(tight.verticalInset < full.verticalInset)
            #expect(tight.halfHeight < full.halfHeight)
            #expect(tight.halfHeight >= 42)
            #expect(compact.cardSpacing < regular.cardSpacing)
            for tiles in [full, tight] {
                #expect(tiles.halfWidth * 2 + tiles.spacing == tiles.width)
            }
        }
    }

    @Test func screenPlacementAndPointerMatchAtAllScales() {
        let visible = CGRect(x: -1440, y: -300, width: 1440, height: 900)
        for percent in stride(from: 50, through: 125, by: 5) {
            let interface = DeckInterface(scalePercent: percent)
            let tiles = PanelTileLayout(interface)
            #expect(interface.points(tiles.width) == CGFloat(percent) * 3)
            for x in [visible.minX, visible.midX, visible.maxX - 20] {
                let anchor = CGRect(x: x, y: visible.maxY, width: 20, height: 24)
                let layout = PanelGeometry.layout(anchor: anchor, visible: visible, tiles: tiles)
                let left = layout.panelX
                let right = left + tiles.width
                #expect(layout.window.minX + interface.points(left) >= visible.minX)
                #expect(layout.window.minX + interface.points(right) <= visible.maxX)
                #expect(abs(layout.window.maxY - visible.maxY) < 0.001)
                #expect(abs(layout.canvas.height * interface.scale - visible.height) < 0.001)
                #expect(abs(layout.backdropFrame(contentHeight: 430).midX - (left + right) / 2) < 0.001)
                let row = CGRect(x: right - tiles.halfWidth, y: 240, width: tiles.halfWidth, height: tiles.halfHeight)
                let pointer = CGPoint(x: layout.window.minX + interface.points(row.midX),
                                      y: layout.window.maxY - interface.points(row.midY))
                let local = interface.canvasPoint(PanelGeometry.localPoint(pointer, window: layout.window))
                #expect(PanelGeometry.row(at: local, frames: ["wifi": row]) == "wifi")
                let detail = layout.flyoutPosition(for: row)
                let gap = max(detail - right, left - detail - DeckTheme.flyoutWidth)
                #expect(abs(gap - PanelGeometry.gap) < 0.001)
                #expect(detail >= 0)
                #expect(detail + DeckTheme.flyoutWidth <= layout.canvas.width + 0.001)
                if let next = layout.drilldownPosition(beside: detail) {
                    #expect(next >= 0)
                    #expect(next + DeckTheme.flyoutWidth <= layout.canvas.width + 0.001)
                }
            }
        }
    }

    @MainActor
    @Test func savedZoomChangesTheWholePanelButNeverTheSharedSettingsTheme() throws {
        let suite = "InterfaceTests.\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        func measure<V: View>(_ view: V) throws -> CGSize {
            let root = DeckThemeRoot { view }
                .environment(\.deckUsesGlass, false)
                .defaultAppStorage(defaults)
            let image = try #require(ImageRenderer(content: root).cgImage)
            return CGSize(width: image.width, height: image.height)
        }
        let caption = Text("Preferences").deckFont(.caption)
        let card = DeckCard { DeckTitleRow("MyStatus", value: "100%") }.frame(width: 300)
        let original = try measure(caption)
        let standard = try measure(card)
        #expect(PanelTileLayout(defaults: defaults) == PanelTileLayout())
        for percent in [50, 75, 100, 125] {
            defaults.set(percent, forKey: "ui.fontPercent")
            let interface = DeckInterface(defaults: defaults)
            #expect(interface.scalePercent == percent)
            #expect(try measure(caption) == original)
            #expect(try measure(card) == standard)
            let size = CGSize(width: interface.points(300), height: interface.points(120))
            let window = card.frame(width: 300, height: 120).scaledWindow(interface, size: size)
            #expect(try measure(window) == size)
            let hud = HUDController.windowSize(interface)
            #expect(hud.width == interface.points(314))
            #expect(hud.height == interface.points(86))
        }
        defaults.set(true, forKey: DeckInterface.compactKey)
        #expect(try measure(card).height < standard.height)
        #expect(PanelTileLayout(defaults: defaults) == PanelTileLayout(DeckInterface(scalePercent: 125, compact: true)))
        defaults.set(DeckInterface.defaultPercent, forKey: DeckInterface.scaleKey)
        #expect(try measure(caption) == original)
        #expect(defaults.bool(forKey: DeckInterface.compactKey))
    }

    @Test func clipboardScalesBothColumnsAndKeepsTheShelfOnScreen() {
        let visible = CGRect(x: -1728, y: -120, width: 1728, height: 1060)
        for percent in [50, 75, 100, 125] {
            let interface = DeckInterface(scalePercent: percent)
            let frame = ClipboardWindowPlacement.shelfFrame(visible: visible, interface: interface)
            let placement = ClipboardWindowPlacement(interface: interface, shelf: frame)
            #expect(frame.width == interface.points(400))
            #expect(visible.contains(frame))
            #expect(abs(placement.localFrame(frame).width - 400) < 0.001)
            let preview = placement.previewFrame(visible: visible)
            #expect(visible.contains(preview))
            #expect(!frame.intersects(preview))
            #expect(abs(preview.width - interface.points(560 * sqrt(0.70))) < 0.001)
        }
    }

    @Test func densityIsContinuousAndIndependentOfWindowZoom() throws {
        let name = "Density.\(UUID().uuidString)"
        let store = try #require(UserDefaults(suiteName: name))
        defer { store.removePersistentDomain(forName: name) }
        #expect(DeckInterface(defaults: store).densityPercent == 100)
        store.set(true, forKey: DeckInterface.compactKey)
        #expect(DeckInterface(defaults: store).densityPercent == 50)
        store.set(50, forKey: DeckInterface.scaleKey)
        var previous = CGFloat.zero
        for density in stride(from: 50, through: 100, by: 5) {
            store.set(density, forKey: DeckInterface.densityKey)
            let layout = PanelTileLayout(defaults: store)
            #expect(layout.interface.scale == 0.5)
            #expect(layout.interface.densityPercent == density)
            #expect(layout.spacing > previous)
            #expect(layout.interface.points(layout.width) == 150)
            previous = layout.spacing
        }
        #expect(PanelTileLayout(defaults: store).spacing == PanelTileLayout().spacing)
        #expect(DeckInterface(densityPercent: -10).densityPercent == 50)
        #expect(DeckInterface(densityPercent: 130).densityPercent == 100)
    }

    @MainActor
    @Test func clipboardKeepsItsOriginalRowUnlessHalfWidthIsExplicitlySelected() throws {
        let suite = "ClipboardWidth.\(UUID().uuidString)"
        let store = try #require(UserDefaults(suiteName: suite))
        defer { store.removePersistentDomain(forName: suite) }
        let key = PanelTileLayout.fullWidthKey("clipboard")
        let sections = ["battery", "clipboard"].map { DeckSection(id: $0, title: $0) { EmptyView() } }
        #expect(PanelTileLayout.rows(sections).count == 2)
        #expect(PanelTileLayout(defaults: store) == PanelTileLayout())
        #expect(store.object(forKey: key) == nil)
        for density in stride(from: 50, through: 100, by: 5) {
            store.set(density, forKey: DeckInterface.densityKey)
            store.set(false, forKey: key)
            let half = PanelTileLayout(defaults: store)
            #expect(half.usesHalfWidth("clipboard"))
            #expect(half.usesIconTile("clipboard"))
            #expect(half.cornerRadius(for: "clipboard") == half.cornerRadius(for: "battery"))
            #expect(PanelTileLayout.rows(sections, fullWidth: half.fullWidth).count == 1)
            store.set(true, forKey: key)
            let full = PanelTileLayout(defaults: store)
            #expect(!full.usesHalfWidth("clipboard"))
            #expect(!full.usesIconTile("clipboard"))
            #expect(full.cornerRadius(for: "clipboard") == full.cornerRadius(for: "host.uptime"))
            #expect(PanelTileLayout.rows(sections, fullWidth: full.fullWidth).count == 2)
        }
    }

    @MainActor
    @Test func flexibleTileChoicesAreIndependentAndNeverReorderSections() throws {
        let suite = "Widths.\(UUID().uuidString)"
        let store = try #require(UserDefaults(suiteName: suite))
        defer { store.removePersistentDomain(forName: suite) }
        let ids = ["wifi","bluetooth","inputsource","battery","clipboard","cpu"]
        let sections = ids.map { DeckSection(id: $0, title: $0) { EmptyView() } }
        for mask in 0..<(1 << (ids.count - 1)) {
            for (i, id) in ids.dropLast().enumerated() {
                store.set((mask & (1 << i)) != 0, forKey: PanelTileLayout.fullWidthKey(id))
            }
            let layout = PanelTileLayout(defaults: store)
            let rows = PanelTileLayout.rows(sections, fullWidth: layout.fullWidth)
            #expect(rows.flatMap { $0.map(\.id) } == ids)
            for row in rows {
                #expect(row.count <= 2)
                if row.count == 2 { #expect(row.allSatisfy { layout.usesHalfWidth($0.id) }) }
            }
            for (i,id) in ids.dropLast().enumerated() {
                #expect(layout.usesHalfWidth(id) == ((mask & (1 << i)) == 0))
            }
            #expect(!layout.usesHalfWidth("cpu"))
        }
    }
}
