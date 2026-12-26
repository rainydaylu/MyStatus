import StatusDeckKit
import SwiftUI
import Testing
@testable import StatusDeckCore

@Suite("Panel disks")
struct DiskTileTests {
    private let root = VolumeStats(path: "/", name: "Macintosh HD", total: 1000, available: 600, isRoot: true)
    private let drive = VolumeStats(path: "/Volumes/Data", name: "Data", total: 500, available: 290, isRoot: false, isExternal: true)

    @Test func distinguishLocalExternalDrivesFromImagesNetworkAndInternalVolumes() {
        #expect(DiskReader.isExternal(isRoot: false, isLocal: true, isInternal: false, transport: "USB"))
        #expect(DiskReader.isExternal(isRoot: false, isLocal: true, isInternal: false, transport: "Thunderbolt"))
        #expect(!DiskReader.isExternal(isRoot: true, isLocal: true, isInternal: false, transport: "USB"))
        #expect(!DiskReader.isExternal(isRoot: false, isLocal: true, isInternal: true, transport: "Apple Fabric"))
        #expect(!DiskReader.isExternal(isRoot: false, isLocal: true, isInternal: false, transport: "Disk Image"))
        #expect(!DiskReader.isExternal(isRoot: false, isLocal: false, isInternal: false, transport: nil))
    }

    @Test func showOnlyTheSystemAndFirstExternalWithoutChangingDetails() {
        let extra = VolumeStats(path: "/Volumes/Extra", name: "Extra", total: 1000, available: 1400, isRoot: false, isExternal: true)
        let partition = VolumeStats(path: "/Volumes/Other", name: "Other", total: 1000, available: 1, isRoot: false)
        var disk = DiskStats(volumes: [partition, root])
        #expect(disk.panelVolumes == [root])
        disk.volumes = [partition, drive, root, extra]
        #expect(disk.panelVolumes == [root, drive])
        #expect(disk.volumes.count == 4)
        #expect(extra.usedFraction == 0)
        disk.volumes = [drive]
        #expect(disk.root == nil)
        #expect(disk.panelVolumes == [drive])
        #expect(DiskStats().panelVolumes.isEmpty)
    }

    @MainActor @Test func diskWidthIsIndependentAndDefaultsToFull() throws {
        let name = "DiskLayout." + UUID().uuidString
        let defaults = try #require(UserDefaults(suiteName: name))
        defer { defaults.removePersistentDomain(forName: name) }
        let sections = ["disk", "clipboard"].map { DeckSection(id: $0, title: $0) { EmptyView() } }
        let initial = PanelTileLayout(defaults: defaults)
        #expect(!initial.usesHalfWidth("disk"))
        #expect(!initial.usesIconTile("disk"))
        #expect(initial.cornerRadius(for: "disk") == 24)
        defaults.set(false, forKey: PanelTileLayout.fullWidthKey("disk"))
        #expect(!PanelTileLayout(defaults: defaults).usesHalfWidth("clipboard"))
        defaults.set(false, forKey: PanelTileLayout.fullWidthKey("clipboard"))
        for density in [50, 75, 100] {
            defaults.set(density, forKey: DeckInterface.densityKey)
            let tiles = PanelTileLayout(defaults: defaults)
            #expect(tiles.usesHalfWidth("disk"))
            #expect(tiles.cornerRadius(for: "disk") == tiles.cornerRadius(for: "clipboard"))
            #expect(PanelTileLayout.rows(sections, fullWidth: tiles.fullWidth).count == 1)
        }
    }
}
