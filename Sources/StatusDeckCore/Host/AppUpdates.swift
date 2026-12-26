import AppKit
import StatusDeckKit

/// MyStatus publishes stable GitHub Releases as vMAJOR.MINOR.PATCH.
struct AppVersion: Comparable {
    let string: String
    private let components: [Int]

    init?(_ string: String) {
        let parts = string.split(separator: ".", omittingEmptySubsequences: false)
        let values = parts.compactMap { Int($0) }
        guard parts.count == 3, values.count == 3, values.allSatisfy({ $0 >= 0 }),
              values.map(String.init).joined(separator: ".") == string else { return nil }
        self.string = string
        components = values
    }

    static func < (left: Self, right: Self) -> Bool {
        left.components.lexicographicallyPrecedes(right.components)
    }
}

struct AppRelease {
    static let repository = "rainydaylu/MyStatus"
    static let endpoint = URL(string: "https://api.github.com/repos/\(repository)/releases/latest")!
    let version: AppVersion
    let download: URL
    let size: Int
    let digest: String
    var page: URL { URL(string: "https://github.com/\(Self.repository)/releases/tag/v\(version.string)")! }

    private struct Metadata: Decodable {
        let draft, prerelease: Bool
        let tag_name: String
        let assets: [Asset]
        struct Asset: Decodable {
            let name, browser_download_url: String
            let size: Int
            let digest: String?
        }
    }

    init(data: Data) throws {
        let release = try JSONDecoder().decode(Metadata.self, from: data)
        guard !release.draft, !release.prerelease, release.tag_name.first == "v",
              let version = AppVersion(String(release.tag_name.dropFirst())) else { throw URLError(.cannotParseResponse) }
        let name = "MyStatus-\(version.string).zip"
        let expected = "https://github.com/\(Self.repository)/releases/download/\(release.tag_name)/\(name)"
        guard let asset = release.assets.first(where: { $0.name == name }),
              asset.browser_download_url == expected, let url = URL(string: expected),
              (1...256_000_000).contains(asset.size), let digest = asset.digest,
              digest.hasPrefix("sha256:"), digest.count == 71,
              digest.dropFirst(7).allSatisfy({ $0.isASCII && $0.isHexDigit }) else {
            throw URLError(.cannotParseResponse)
        }
        self.version = version
        download = url
        size = asset.size
        self.digest = String(digest.dropFirst(7)).lowercased()
    }

    static func latest() async throws -> Self {
        var request = URLRequest(url: endpoint, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 20)
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        request.setValue("MyStatus-macOS", forHTTPHeaderField: "User-Agent")
        let session = URLSession(configuration: .ephemeral)
        defer { session.finishTasksAndInvalidate() }
        let (data, response) = try await session.data(for: request)
        guard response.url == endpoint, (response as? HTTPURLResponse)?.statusCode == 200 else {
            throw URLError(.badServerResponse)
        }
        return try Self(data: data)
    }
}

struct AppUpdatePolicy {
    let defaults: UserDefaults
    let current: AppVersion
    private let lastKey = "appUpdates.lastCheck"
    private let skipKey = "appUpdates.skippedVersion"
    static let interval: TimeInterval = 24 * 60 * 60

    func delay(at now: Date) -> TimeInterval {
        guard let last = defaults.object(forKey: lastKey) as? Date, last <= now else { return 0 }
        return max(0, Self.interval - now.timeIntervalSince(last))
    }

    func recordCheck(at date: Date) { defaults.set(date, forKey: lastKey) }

    func shouldOffer(_ version: AppVersion, manual: Bool) -> Bool {
        guard version > current else { return false }
        guard !manual, let skipped = defaults.string(forKey: skipKey).flatMap(AppVersion.init) else { return true }
        return version > skipped
    }

    func skip(_ version: AppVersion) { defaults.set(version.string, forKey: skipKey) }
}

@MainActor
final class AppUpdateController: NSObject {
    private let policy: AppUpdatePolicy
    private var timer: Timer?
    private var task: Task<Void, Never>?
    private var manual = false
    private var installing = false
    private var progress: NSPanel?

    init?(bundle: Bundle = .main, defaults: UserDefaults = .standard) {
        guard bundle.bundleIdentifier == "local.statusdeck.app",
              let name = bundle.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String,
              let current = AppVersion(name) else { return nil }
        policy = AppUpdatePolicy(defaults: defaults, current: current)
    }

    func start() {
        NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(schedule),
                                                        name: NSWorkspace.didWakeNotification, object: nil)
        schedule()
    }

    func stop() {
        NSWorkspace.shared.notificationCenter.removeObserver(self)
        timer?.invalidate()
        task?.cancel()
        endProgress()
    }

    @objc private func schedule() {
        timer?.invalidate()
        let delay = max(8, policy.delay(at: Date()))
        timer = Timer.scheduledTimer(withTimeInterval: delay, repeats: false) { [weak self] _ in
            MainActor.assumeIsolated { self?.check(manually: false) }
        }
        timer?.tolerance = min(60, delay * 0.05)
    }

    func menuItem() -> NSMenuItem {
        let title = installing ? DeckL("正在更新…", "Updating…") :
            task != nil ? DeckL("正在检查更新…", "Checking for Updates…") : DeckL("检查更新…", "Check for Updates…")
        let item = NSMenuItem(title: title, action: installing ? nil : #selector(checkNow), keyEquivalent: "")
        item.target = self
        return item
    }

    @objc private func checkNow() { check(manually: true) }

    private func check(manually requested: Bool) {
        guard !installing else { return }
        if requested {
            manual = true
            showProgress(DeckL("正在检查更新…", "Checking for updates…"))
        }
        guard task == nil else { return }
        let now = Date()
        guard requested || policy.delay(at: now) == 0 else { schedule(); return }
        timer?.invalidate()
        if !requested { policy.recordCheck(at: now) }
        task = Task { [weak self] in
            guard let self else { return }
            defer {
                endProgress()
                task = nil
                manual = false
                installing = false
                if !Task.isCancelled { schedule() }
            }
            do {
                let release = try await AppRelease.latest()
                try Task.checkCancellation()
                endProgress()
                if manual { policy.recordCheck(at: Date()) }
                if policy.shouldOffer(release.version, manual: manual) {
                    await offer(release)
                } else if manual {
                    inform(DeckL("已是最新版本", "You’re up to date"),
                           DeckLF("当前版本为 MyStatus %@。", "You’re running MyStatus %@.", policy.current.string))
                }
            } catch {
                endProgress()
                if manual && !Task.isCancelled {
                    inform(DeckL("无法检查更新", "Couldn’t check for updates"),
                           DeckL("暂时无法获取 GitHub 正式版信息，请稍后再试。", "Unable to read the latest GitHub release. Please try again later."))
                }
            }
        }
    }

    private func showProgress(_ title: String) {
        endProgress()
        let frame = NSRect(x: 0, y: 0, width: 314, height: 70)
        let panel = NSPanel(contentRect: frame, styleMask: [.titled], backing: .buffered, defer: false)
        panel.title = "MyStatus"
        panel.isReleasedWhenClosed = false
        let spinner = NSProgressIndicator(frame: NSRect(x: 20, y: 23, width: 24, height: 24))
        spinner.style = .spinning
        spinner.startAnimation(nil)
        let label = NSTextField(labelWithString: title)
        label.frame = NSRect(x: 56, y: 25, width: 250, height: 20)
        panel.contentView?.addSubview(spinner)
        panel.contentView?.addSubview(label)
        panel.center()
        panel.orderFrontRegardless()
        progress = panel
    }

    private func endProgress() {
        progress?.orderOut(nil)
        progress = nil
    }

    private func inform(_ title: String, _ body: String) {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = body
        alert.addButton(withTitle: DeckL("好", "OK"))
        NSApp.activate(ignoringOtherApps: true)
        alert.runModal()
    }

    func prompt(for release: AppRelease) -> NSAlert {
        let alert = NSAlert()
        alert.messageText = DeckLF("发现新版本 MyStatus %@", "MyStatus %@ is available", release.version.string)
        alert.informativeText = DeckLF(
            "当前版本为 %@。更新后会自动重新打开 MyStatus。选择「暂不」后，直到有更新的版本才会再次提醒。",
            "You’re using %@. MyStatus will reopen after updating. Choose Not Now to skip reminders until the next version.",
            policy.current.string)
        alert.addButton(withTitle: DeckL("立即更新", "Update Now"))
        alert.addButton(withTitle: DeckL("暂不", "Not Now")).keyEquivalent = "\u{1b}"
        return alert
    }

    private func offer(_ release: AppRelease) async {
        NSApp.activate(ignoringOtherApps: true)
        let answer = prompt(for: release).runModal()
        guard answer == .alertFirstButtonReturn else {
            if answer == .alertSecondButtonReturn { policy.skip(release.version) }
            return
        }
        installing = true
        showProgress(DeckL("正在下载并验证更新…", "Downloading and verifying update…"))
        do {
            try await AppUpdateInstaller.install(release, current: policy.current, at: Bundle.main.bundleURL)
        } catch {
            endProgress()
            guard !Task.isCancelled else { return }
            let alert = NSAlert()
            alert.messageText = DeckL("更新未完成", "Update could not be completed")
            alert.informativeText = DeckL("请检查网络和应用所在目录的写入权限，或从 GitHub 正式版页面下载。", "Check your connection and app folder permissions, or download the release from GitHub.")
            alert.addButton(withTitle: DeckL("打开下载页", "Open download page"))
            alert.addButton(withTitle: DeckL("关闭", "Close"))
            if alert.runModal() == .alertFirstButtonReturn { NSWorkspace.shared.open(release.page) }
        }
    }
}
