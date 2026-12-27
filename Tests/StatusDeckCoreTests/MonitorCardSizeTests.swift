import AppKit
import StatusDeckKit
import SwiftUI
import Testing
@testable import StatusDeckCore

@Suite("Monitor card sizes")
struct MonitorCardSizeTests {
    private let ids = ["cpu", "memory", "disk", "network", "sensors"]

    @Test func existingWidthsKeepTheirOriginalPresentation() throws {
        let suite = "MonitorCardSizeTests." + UUID().uuidString
        let defaults = try #require(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        #expect(PanelTileLayout.threeSizeSections == Set(ids))
        let original = PanelTileLayout(defaults: defaults)
        #expect(ids.map(original.size(for:)) == [.large, .large, .medium, .large, .large])
        for id in ids {
            defaults.set(false, forKey: PanelTileLayout.fullWidthKey(id))
            #expect(PanelTileLayout(defaults: defaults).size(for: id) == .small)
            defaults.set(true, forKey: PanelTileLayout.fullWidthKey(id))
            #expect(PanelTileLayout(defaults: defaults).size(for: id) == original.size(for: id))
            #expect(defaults.object(forKey: PanelTileLayout.mediumKey(id)) == nil)
        }
    }

    @MainActor
    @Test func onlyCommittedChangesPersistAndInvalidateThePanel() throws {
        let suite = "MonitorCardSizeTests." + UUID().uuidString
        let defaults = try #require(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let host = HostController(isDryRun: true)
        let manager = PluginManager(host: host, builtIns: [],
                                    pluginsDirectory: FileManager.default.temporaryDirectory.appendingPathComponent(suite),
                                    defaults: defaults)
        for id in ids {
            for size in [PanelCardSize.small, .large, .medium, .small] {
                let before = manager.panelLayout
                let version = manager.contentVersion
                let preview = before.preview(before.interface, resizing: (id, size))
                #expect(preview.size(for: id) == size)
                #expect(manager.panelLayout == before)
                manager.setCardSize(size, for: id)
                #expect(PanelTileLayout(defaults: defaults) == preview)
                #expect(defaults.bool(forKey: PanelTileLayout.fullWidthKey(id)) == (size != .small))
                manager.setCardSize(size, for: id)
                #expect(manager.contentVersion == version + 1)
            }
            manager.setFullWidth(true, for: id)
            #expect(manager.panelLayout.size(for: id) == .medium)
        }
        let before = manager.panelLayout
        manager.setCardSize(.large, for: "wifi")
        manager.setCardSize(.medium, for: "unregistered")
        #expect(manager.panelLayout == before)
    }

    @MainActor
    @Test func twoSizeCardsReuseOnlyTheExistingWidthPreference() throws {
        let suite = "TwoCardSizes." + UUID().uuidString
        let defaults = try #require(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let host = HostController(isDryRun: true)
        let manager = PluginManager(host: host, builtIns: [],
                                    pluginsDirectory: FileManager.default.temporaryDirectory.appendingPathComponent(suite),
                                    defaults: defaults)
        for id in PanelTileLayout.flexibleSections.subtracting(ids) {
            #expect(PanelTileLayout.sizes(for: id) == [.small, .medium])
            let key = PanelTileLayout.fullWidthKey(id)
            for full in [false, true] {
                defaults.set(full, forKey: key)
                let initial = manager.panelLayout
                #expect(initial.size(for: id) == (full ? .medium : .small))
                let next = initial.nextSize(for: id)
                #expect(next == (full ? .small : .medium))
                let preview = initial.preview(initial.interface, resizing: (id, next))
                manager.setCardSize(next, for: id)
                #expect(manager.panelLayout == preview)
                #expect(defaults.bool(forKey: key) != full)
                #expect(defaults.object(forKey: PanelTileLayout.mediumKey(id)) == nil)
                manager.setCardSize(.large, for: id)
                #expect(manager.panelLayout == preview)
            }
        }
    }

    @Test func sizeCycleMatchesTheChoicesInBothPickers() {
        for id in ids {
            var layout = PanelTileLayout(fullWidth: [])
            #expect(PanelTileLayout.sizes(for: id) == [.small, .medium, .large])
            for expected in [PanelCardSize.medium, .large, .small] {
                let next = layout.nextSize(for: id)
                #expect(next == expected)
                layout = layout.preview(layout.interface, resizing: (id, next))
                #expect(layout.size(for: id) == expected)
            }
        }
        #expect(PanelTileLayout.sizes(for: "unregistered").isEmpty)
    }

    @Test func networkUsesVisibleHistoryAndSeparateUploadAndDownloadRanges() {
        var history = History()
        history.upload = [10_000_000, 50_000, 80_000]
        history.download = [0, 10_000_000, 20_000_000]
        let short = history.networkBars(capacity: 2)
        #expect(short.upload == [0.5, 0.8])
        #expect(short.download == [0.5, 1.0])
        let long = history.networkBars(capacity: History.capacity)
        #expect(long.upload == [1.0, 0.005, 0.008])
        #expect(long.download == [0, 0.5, 1.0])
        history.upload = [.infinity, -1, .nan, 0]
        #expect(history.networkBars(capacity: 4).upload == [0, 0, 0, 0])
    }

    @Test func sensorCardUsesAvailableTemperaturesWithoutMislabelingThem() {
        var snapshot = SystemSnapshot()
        #expect(snapshot.panelTemperatures.isEmpty)
        snapshot.sensors.temperatures = [
            .init(name: "CPU 1", group: .cpu, celsius: 44),
            .init(name: "CPU 2", group: .cpu, celsius: 46),
            .init(name: "SSD", group: .storage, celsius: 37)
        ]
        snapshot.battery.temperatureCelsius = 30
        #expect(snapshot.panelTemperatures.map(\.group) == [.cpu, .storage, .battery])
        #expect(snapshot.panelTemperatures.map(\.celsius) == [45, 37, 30])
        snapshot.sensors.fans = [.init(id: 0, rpm: 0, minimumRPM: nil, maximumRPM: nil)]
        #expect(snapshot.panelTemperatures.map(\.group) == [.cpu, .storage])
        snapshot.sensors.temperatures.append(.init(name: "GPU", group: .gpu, celsius: 42))
        #expect(snapshot.panelTemperatures.map(\.group) == [.cpu, .gpu])
    }

    @Test func resizeGripUsesTheInitialSizeAndTheDominantAxis() {
        func resize(_ size: PanelCardSize, _ x: CGFloat, _ y: CGFloat) -> PanelCardSize {
            PanelEditorGrid.resized(size: size, translation: CGSize(width: x, height: y))
        }
        #expect(resize(.large, -14, -3) == .large)
        #expect(resize(.large, 2, -40) == .medium)
        #expect(resize(.large, -110, 12) == .small)
        #expect(resize(.medium, -25, 2) == .small)
        #expect(resize(.medium, -2, 40) == .large)
        #expect(resize(.small, 35, 0) == .medium)
        #expect(resize(.small, 0, 110) == .large)
        #expect(resize(.small, -110, 0) == .small)
        #expect(resize(.large, 110, 0) == .large)
    }

    @MainActor
    @Test func onlyAdjacentSmallCardsShareRows() {
        let sections = ids.map { DeckSection(id: $0, title: $0) { EmptyView() } }
        let variants = PanelCardSize.allCases
        let combinations = ids.reduce([PanelTileLayout()]) { layouts, id in
            layouts.flatMap { layout in
                variants.map { layout.preview(layout.interface, resizing: (id, $0)) }
            }
        }
        #expect(combinations.count == 243)
        for layout in combinations {
            let rows = PanelTileLayout.rows(sections, fullWidth: layout.fullWidth)
            #expect(rows.flatMap { $0.map(\.id) } == ids)
            var index = 0
            for row in rows {
                let paired = layout.size(for: ids[index]) == .small && index + 1 < ids.count
                    && layout.size(for: ids[index + 1]) == .small
                #expect(row.count == (paired ? 2 : 1))
                index += row.count
            }
        }
    }

    @MainActor
    @Test func realTilesUseTheDiskHeightAcrossDensities() throws {
        let host = HostController(isDryRun: true)
        for id in ids {
            let entry = try #require(host.manager.panelEntries.first { $0.sectionID == id })
            let section = try #require(entry.plugin?.sections.first { $0.id == id })
            for density in [50, 75, 100] {
                let interface = DeckInterface(densityPercent: density)
                let base = PanelTileLayout(interface)
                func measure(_ size: PanelCardSize) -> CGSize {
                    let layout = base.preview(interface, resizing: (id, size))
                    let row = MeasuredRow(section: section, layout: layout)
                        .environment(\.deckInterface, interface)
                    return NSHostingView(rootView: row).fittingSize
                }
                let small = measure(.small)
                let medium = measure(.medium)
                let large = measure(.large)
                #expect(abs(small.width - base.halfWidth) < 1)
                #expect(abs(small.height - base.halfHeight) < 1)
                #expect(medium.width == base.width && large.width == base.width)
                #expect(abs(medium.height - (38 + 2 * base.verticalInset)) < 1)
                #expect(large.height > medium.height)
            }
        }
    }

    private struct MeasuredRow: View {
        let section: DeckSection
        let layout: PanelTileLayout
        @Namespace var selection
        var body: some View {
            PanelRow(section: section, tiles: layout, hover: PanelHoverModel(), selection: selection, onOpenDetail: {})
                .fixedSize()
        }
    }
}
