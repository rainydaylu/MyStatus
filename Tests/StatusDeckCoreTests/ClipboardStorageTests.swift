import AppKit
import StatusDeckKit
import Testing
@testable import StatusDeckCore

@Suite("Clipboard storage and cleanup")
struct ClipboardStorageTests {
    private func folder() -> URL {
        FileManager.default.temporaryDirectory.appendingPathComponent("history-tests-" + UUID().uuidString)
    }

    private func insert(_ label: String, into store: ClipboardStore, at date: Date,
                        attachment: Bool = false) throws -> Int64 {
        var data = [(PasteboardType.plainText, Data(label.utf8))]
        if attachment { data.append((PasteboardType.html, Data(repeating: 42, count: 400_000))) }
        let payload = try #require(ClipboardPayload.make(items: [data], maxBytes: 1_000_000))
        return try #require(store.insert(payload, sourceBundleID: nil, sourceName: nil, now: date)).id
    }

    @MainActor @Test func limitsPersistWithoutChangingOlderChoicesOrAutomaticExpiry() throws {
        let suite = "ClipboardSettingsTests." + UUID().uuidString
        let defaults = try #require(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let original = ClipboardModel(preferences: defaults)
        #expect(original.maximumItems == 1000)
        #expect(ClipboardRetention.choices(current: 1000) == [100, 500, 1000, 2000, 3000, 5000])
        original.maximumItems = 200
        original.retentionDays = 90
        let restored = ClipboardModel(preferences: defaults)
        #expect(ClipboardRetention.choices(current: restored.maximumItems).contains(200))
        for limit in ClipboardRetention.limits {
            restored.maximumItems = limit
            let reopened = ClipboardModel(preferences: defaults)
            #expect(reopened.maximumItems == limit)
            #expect(reopened.retentionDays == 90)
        }
    }

    @Test func manualCleanupOnlyDeletesItemsStrictlyBeforeTheConfirmedTime() throws {
        let url = folder()
        defer { try? FileManager.default.removeItem(at: url) }
        let store = try ClipboardStore(directory: url)
        let now = Date(timeIntervalSince1970: 1_800_000_000)
        let cutoff = now.addingTimeInterval(-7 * 86_400)
        let earlier = cutoff.addingTimeInterval(-1)
        let old = try insert("old", into: store, at: earlier, attachment: true)
        let pin = try insert("pin", into: store, at: earlier, attachment: true)
        store.setPinned(pin, true)
        let boundary = try insert("boundary", into: store, at: cutoff)
        let recent = try insert("recent", into: store, at: now)
        let reused = try insert("reused", into: store, at: earlier)
        let tag = try #require(store.addTag(name: "Keep", color: .blue))
        store.setTag(tag, for: old, included: true)
        store.setTag(tag, for: pin, included: true)
        let preview = try store.cleanupPreview(days: 7, now: now)
        #expect(preview.count == 2)
        #expect(store.count() == 5)
        store.touch(reused, now: now)
        #expect(try store.clean(preview) == 1)
        #expect(Set(store.fetch().map(\.id)) == [pin, boundary, recent, reused])
        #expect(store.fetch(tagID: tag).map(\.id) == [pin])
        #expect(store.representations(of: old).isEmpty)
        #expect(store.representations(of: pin).last?.data.count == 400_000)
        #expect(try store.cleanupPreview(days: 7, now: now).count == 0)
        #expect(throws: ClipboardStore.StoreError.self) { _ = try store.cleanupPreview(days: 0) }
    }

    @Test func rollbackPreservesRecordsTagsAndFilesWhenMoreItemsBecomeEligible() throws {
        let url = folder()
        defer { try? FileManager.default.removeItem(at: url) }
        let store = try ClipboardStore(directory: url)
        let date = Date(timeIntervalSince1970: 1_600_000_000)
        let first = try insert("one", into: store, at: date, attachment: true)
        let second = try insert("two", into: store, at: date)
        store.setPinned(second, true)
        let tag = try #require(store.addTag(name: "Important", color: .red))
        store.setTag(tag, for: first, included: true)
        let preview = try store.cleanupPreview(days: 1, now: date.addingTimeInterval(90_000))
        #expect(preview.count == 1)
        store.setPinned(second, false)
        #expect(throws: ClipboardStore.StoreError.self) { _ = try store.clean(preview) }
        #expect(store.count() == 2)
        #expect(store.representations(of: first).last?.data.count == 400_000)
        #expect(store.fetch(tagID: tag).first?.id == first)
    }

    @Test func sameCountCannotSubstituteAnUnconfirmedItem() throws {
        let url = folder()
        defer { try? FileManager.default.removeItem(at: url) }
        let store = try ClipboardStore(directory: url)
        let old = Date().addingTimeInterval(-10 * 86_400)
        let first = try insert("first", into: store, at: old)
        let second = try insert("second", into: store, at: old)
        store.setPinned(second, true)
        let preview = try store.cleanupPreview(days: 7)
        store.touch(first)
        store.setPinned(second, false)
        #expect(preview.count == 1)
        #expect(try store.cleanupPreview(days: 7).count == preview.count)
        #expect(throws: ClipboardStore.StoreError.self) { _ = try store.clean(preview) }
        #expect(store.count() == 2)
    }

    @Test func measuredUsageTracksDatabaseAndBlobsWithoutFollowingFileReferences() throws {
        let url = folder()
        defer { try? FileManager.default.removeItem(at: url) }
        let store = try ClipboardStore(directory: url)
        let original = url.appendingPathComponent("Document.txt")
        try Data(repeating: 8, count: 500_000).write(to: original)
        let before = try ClipboardStore.diskUsage(in: url)
        #expect(before.database > 0)
        #expect(before.attachments == 0)
        let old = Date(timeIntervalSince1970: 1_600_000_000)
        let payload = try #require(ClipboardPayload.make(items: [[
            (PasteboardType.fileURL, Data(original.absoluteString.utf8))
        ]], maxBytes: 1_000_000))
        store.insert(payload, sourceBundleID: nil, sourceName: nil, now: old)
        _ = try insert("attachment", into: store, at: old, attachment: true)
        let usage = try ClipboardStore.diskUsage(in: url)
        #expect(usage.attachments > 0 && usage.total == usage.attachments + usage.database)
        let preview = try store.cleanupPreview(days: 3, now: old.addingTimeInterval(4 * 86_400))
        #expect(try store.clean(preview) == 2)
        #expect(try ClipboardStore.diskUsage(in: url).attachments == 0)
        #expect(try Data(contentsOf: original).count == 500_000)
    }

    @Test func itemLimitsKeepNewestItemsAndExcludePinsEvenWhenTimestampsTie() throws {
        let url = folder()
        defer { try? FileManager.default.removeItem(at: url) }
        let store = try ClipboardStore(directory: url)
        let now = Date()
        let pin = try insert("pinned", into: store, at: now)
        store.setPinned(pin, true)
        for index in 0..<5002 { _ = try insert("row-\(index)", into: store, at: now) }
        var before = 5002
        for limit in ClipboardRetention.limits.reversed() {
            #expect(store.purge(maximumItems: limit, maximumAge: nil) == before - limit)
            #expect(store.summary().unpinned == limit)
            #expect(store.count() == limit + 1)
            before = limit
        }
        #expect(store.fetch().last?.preview == "row-4902")
        #expect(store.fetch().first?.id == pin)
    }

    @MainActor @Test func pagingAndCleanupRefreshTheShelfWithoutChangingSavedLimits() async throws {
        let suite = "ClipboardShelfTests." + UUID().uuidString
        let defaults = try #require(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let host = HostController(isDryRun: true)
        let model = ClipboardModel(preferences: defaults)
        model.start(host: host, pluginID: "test.clipboard")
        let directory = try #require(model.storageDirectory)
        defer { model.stop(); try? FileManager.default.removeItem(at: directory) }
        let store = try ClipboardStore(directory: directory)
        let old = Date().addingTimeInterval(-100 * 86_400)
        for index in 0..<206 { _ = try insert("page-\(index)", into: store, at: old) }
        model.query = "page-"
        for _ in 0..<150 where !model.hasMoreItems { try await Task.sleep(nanoseconds: 10_000_000) }
        #expect(model.items.count == 200)
        #expect(model.hasMoreItems)
        model.loadMore()
        for _ in 0..<150 where model.items.count < 206 { try await Task.sleep(nanoseconds: 10_000_000) }
        #expect(model.items.count == 206 && !model.hasMoreItems)
        let preview = try await model.previewCleanup(days: 90)
        #expect(preview.count == 206)
        #expect(try await model.clean(preview) == 206)
        for _ in 0..<150 where !model.items.isEmpty { try await Task.sleep(nanoseconds: 10_000_000) }
        #expect(model.items.isEmpty)
        #expect(model.selectedID == nil)
        #expect(model.totalCount == 5 && model.unpinnedCount == 4)
        #expect(model.maximumItems == 1000 && model.retentionDays == 30)
    }
}
