import Foundation
import Testing
@testable import StatusDeckCore

@Suite struct LaunchSafetyTests {
    @Test func debugAndBundledCopiesCannotBothOwnTheSameLease() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let path = folder.appendingPathComponent("app-instance.lock")
        var owner: SingleInstanceLock? = try SingleInstanceLock(url: path)
        withExtendedLifetime(owner) {
            #expect(throws: (any Error).self) { try SingleInstanceLock(url: path) }
        }
        owner = nil
        let next = try SingleInstanceLock(url: path)
        withExtendedLifetime(next) { #expect(FileManager.default.fileExists(atPath: path.path)) }
    }

    @Test func instanceLeaseDoesNotFollowASymbolicLink() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let original = folder.appendingPathComponent("original")
        try Data("preserved".utf8).write(to: original)
        let link = folder.appendingPathComponent("lock")
        try FileManager.default.createSymbolicLink(at: link, withDestinationURL: original)
        #expect(throws: (any Error).self) { try SingleInstanceLock(url: link) }
        #expect(try String(contentsOf: original, encoding: .utf8) == "preserved")
    }

    @Test func debuggerSafetyLeavesNormalLaunchesAloneAndAllowsExplicitKeyTesting() {
        #expect(!KeyboardDebugSafety.shouldPause(debuggerAttached: false, arguments: []))
        #expect(KeyboardDebugSafety.shouldPause(debuggerAttached: true, arguments: []))
        #expect(!KeyboardDebugSafety.shouldPause(debuggerAttached: true, arguments: ["--allow-debug-key-events"]))
    }
}
