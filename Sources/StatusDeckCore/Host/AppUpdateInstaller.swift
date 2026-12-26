import Darwin
import Foundation

enum AppUpdateInstaller {
    enum Failure: Error { case invalidDownload, invalidApp, command, exchange, restore(URL) }

    static func install(_ release: AppRelease, current: AppVersion, at target: URL) async throws {
        guard release.version > current else { throw Failure.invalidApp }
        try validateApp(at: target, version: current)
        let files = FileManager.default
        let directory = try files.url(for: .itemReplacementDirectory, in: .userDomainMask,
                                      appropriateFor: target, create: true)
        var keepBackup = false
        defer { if !keepBackup { try? files.removeItem(at: directory) } }
        let newApp = try await prepare(release, in: directory)
        try Task.checkCancellation()
        // The user might have moved or replaced the running app during the download.
        try validateApp(at: target, version: current)
        do {
            try replace(target, with: newApp) {
                try run("/usr/bin/open", ["-g", "-n", target.path, "--args", "--replace-running-instance"])
            }
        } catch Failure.restore(let backup) {
            keepBackup = true
            throw Failure.restore(backup)
        }
    }

    static func prepare(_ release: AppRelease, in directory: URL) async throws -> URL {
        let session = URLSession(configuration: .ephemeral)
        defer { session.finishTasksAndInvalidate() }
        let request = URLRequest(url: release.download, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 90)
        let (archive, response) = try await session.download(for: request)
        defer { try? FileManager.default.removeItem(at: archive) }
        guard (response as? HTTPURLResponse)?.statusCode == 200, response.url?.scheme == "https",
              let host = response.url?.host, host == "github.com" || host.hasSuffix(".githubusercontent.com") else {
            throw Failure.invalidDownload
        }
        return try unpack(archive, for: release, in: directory)
    }

    static func unpack(_ archive: URL, for release: AppRelease, in directory: URL) throws -> URL {
        guard try archive.resourceValues(forKeys: [.fileSizeKey]).fileSize == release.size,
              ExternalPluginLoader.fingerprint(of: archive) == release.digest else { throw Failure.invalidDownload }
        try run("/usr/bin/ditto", ["-x", "-k", archive.path, directory.path])
        let app = directory.appendingPathComponent("MyStatus.app", isDirectory: true)
        try validateApp(at: app, version: release.version)
        try run("/usr/bin/codesign", ["--verify", "--deep", "--strict", app.path])
        return app
    }

    static func validateApp(at app: URL, version: AppVersion) throws {
        let contents = app.appendingPathComponent("Contents")
        let executable = contents.appendingPathComponent("MacOS/mystatus")
        let info = try Data(contentsOf: contents.appendingPathComponent("Info.plist"))
        guard app.pathExtension == "app",
              executable.standardizedFileURL == executable.resolvingSymlinksInPath().standardizedFileURL,
              FileManager.default.isExecutableFile(atPath: executable.path),
              let plist = try PropertyListSerialization.propertyList(from: info, format: nil) as? [String: Any],
              plist["CFBundleIdentifier"] as? String == "local.statusdeck.app",
              plist["CFBundleExecutable"] as? String == "mystatus",
              plist["CFBundleShortVersionString"] as? String == version.string,
              let minimum = plist["LSMinimumSystemVersion"] as? String else { throw Failure.invalidApp }
        let os = ProcessInfo.processInfo.operatingSystemVersion
        let current = "\(os.majorVersion).\(os.minorVersion).\(os.patchVersion)"
        guard current.compare(minimum, options: .numeric) != .orderedAscending else { throw Failure.invalidApp }
    }

    /// Both bundles are on the same volume. There is no point where the app
    /// path disappears, even if the process exits during the exchange.
    static func replace(_ target: URL, with staged: URL, launch: () throws -> Void) throws {
        func exchange() -> Bool { renamex_np(staged.path, target.path, UInt32(RENAME_SWAP)) == 0 }
        guard exchange() else { throw Failure.exchange }
        do { try launch() }
        catch {
            guard exchange() else { throw Failure.restore(staged) }
            throw error
        }
    }

    private static func run(_ path: String, _ arguments: [String]) throws {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: path)
        process.arguments = arguments
        try process.run()
        process.waitUntilExit()
        guard process.terminationReason == .exit, process.terminationStatus == 0 else { throw Failure.command }
    }
}
