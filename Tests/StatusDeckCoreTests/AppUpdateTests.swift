import Foundation
import Testing
@testable import StatusDeckCore

@Suite("MyStatus app updates")
struct AppUpdateTests {
    private func metadata(name: String = "MyStatus-1.10.0.zip", tag: String = "v1.10.0",
                          origin: String = "https://github.com/rainydaylu/MyStatus",
                          draft: Bool = false, prerelease: Bool = false,
                          digest: String = "sha256:" + String(repeating: "e", count: 64)) throws -> Data {
        try JSONSerialization.data(withJSONObject: [
            "tag_name": tag, "draft": draft, "prerelease": prerelease, "assets": [
                ["name": name, "size": 12, "digest": digest,
                 "browser_download_url": "\(origin)/releases/download/\(tag)/\(name)"]
            ]
        ] as [String: Any])
    }

    @Test func strictStableVersionsAndOfficialZip() throws {
        let release = try AppRelease(data: metadata())
        #expect(release.version > (try #require(AppVersion("1.9.99"))))
        #expect(release.digest.count == 64)
        #expect(release.page.absoluteString == "https://github.com/rainydaylu/MyStatus/releases/tag/v1.10.0")
        for invalid in ["1.0", "1.2.0-beta", "0.2.a", "1.-1.0", "1.0.0.1", "1..2", "1.02.4"] {
            #expect(AppVersion(invalid) == nil)
        }
        let rejected = try [
            metadata(name: "MyStatus-1.10.0-source.zip"), metadata(tag: "v1.10.0-rc"),
            metadata(origin: "https://example.com"), metadata(draft: true),
            metadata(prerelease: true), metadata(digest: "sha256:wrong")
        ]
        for data in rejected {
            #expect(throws: (any Error).self) { _ = try AppRelease(data: data) }
        }
    }

    @Test func dailyCheckAndSkipSurviveRelaunchWithoutHidingLaterVersions() throws {
        let suite = "UpdateTests." + UUID().uuidString
        let defaults = try #require(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let current = try #require(AppVersion("1.4.8"))
        let new = try #require(AppVersion("1.4.9"))
        let next = try #require(AppVersion("1.4.10"))
        let now = Date(timeIntervalSince1970: 1_800_000_000)
        let policy = AppUpdatePolicy(defaults: defaults, current: current)
        #expect(policy.delay(at: now) == 0)
        policy.recordCheck(at: now)
        #expect(!policy.shouldOffer(current, manual: true))
        #expect(policy.shouldOffer(new, manual: false))
        policy.skip(new)
        let restarted = AppUpdatePolicy(defaults: try #require(UserDefaults(suiteName: suite)), current: current)
        #expect(restarted.delay(at: now.addingTimeInterval(86_399)) == 1)
        #expect(restarted.delay(at: now.addingTimeInterval(86_400)) == 0)
        #expect(restarted.delay(at: now.addingTimeInterval(-1)) == 0)
        #expect(!restarted.shouldOffer(new, manual: false))
        #expect(restarted.shouldOffer(new, manual: true))
        #expect(!restarted.shouldOffer(new, manual: false))
        #expect(restarted.shouldOffer(next, manual: false))
        #expect(!AppUpdatePolicy(defaults: defaults, current: next).shouldOffer(new, manual: true))
    }

    @Test func invalidDownloadIsRejectedBeforeExtraction() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let file = folder.appendingPathComponent("wrong.zip")
        try Data(repeating: 42, count: 12).write(to: file)
        let release = try AppRelease(data: metadata())
        #expect(throws: AppUpdateInstaller.Failure.self) {
            _ = try AppUpdateInstaller.unpack(file, for: release, in: folder)
        }
        #expect(try FileManager.default.contentsOfDirectory(atPath: folder.path) == ["wrong.zip"])
    }

    @Test func failureToStartRestoresPreviousInstallation() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let target = folder.appendingPathComponent("installed")
        let prepared = folder.appendingPathComponent("staged")
        try Data([1]).write(to: target)
        try Data([2]).write(to: prepared)
        #expect(throws: CocoaError.self) {
            try AppUpdateInstaller.replace(target, with: prepared) {
                #expect(try Data(contentsOf: target) == Data([2]))
                throw CocoaError(.userCancelled)
            }
        }
        #expect(try Data(contentsOf: target) == Data([1]))
        #expect(try Data(contentsOf: prepared) == Data([2]))
        try AppUpdateInstaller.replace(target, with: prepared) {}
        #expect(try Data(contentsOf: target) == Data([2]))
    }
}
