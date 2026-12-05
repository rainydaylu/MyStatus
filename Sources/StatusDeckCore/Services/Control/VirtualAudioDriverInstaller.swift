import Combine
import CPrivateAPI
import CryptoKit
import Darwin
import Foundation
import StatusDeckKit

@MainActor
final class VirtualAudioDriverInstaller: ObservableObject {
    @Published private(set) var isInstalling = false
    @Published private(set) var error: String?
    @Published private(set) var isReady = VirtualAudioDriverInstaller.isUsable
    private var installID = UUID()

    private static var isUsable: Bool {
        // An application update can carry a newer driver. Do not treat an old
        // registered device as ready and hide the update/install action.
        guard let bundled = Bundle.main.url(forResource: "MyStatusAudio", withExtension: "driver"),
              let expected = try? Data(contentsOf: bundled.appendingPathComponent("Contents/MacOS/MyStatusAudio")),
              let installed = try? Data(contentsOf: URL(fileURLWithPath: "/Library/Audio/Plug-Ins/HAL/MyStatusAudio.driver/Contents/MacOS/MyStatusAudio")),
              SHA256.hash(data: expected) == SHA256.hash(data: installed) else { return false }
        guard VirtualAudioDevice.isReady, let memory = sd_audio_open(getuid(), 0) else { return false }
        sd_audio_close(memory)
        return true
    }
    func refresh() { isReady = Self.isUsable }
    func install() {
        guard !isInstalling,
              let driver = Bundle.main.url(forResource: "MyStatusAudio", withExtension: "driver"),
              let binary = try? Data(contentsOf: driver.appendingPathComponent("Contents/MacOS/MyStatusAudio")) else {
            error = DeckL("当前应用缺少虚拟声卡安装文件。", "The virtual audio driver is missing from this build.")
            return
        }
        let digest = SHA256.hash(data: binary).map { String(format: "%02x", $0) }.joined()
        let destination = "/Library/Audio/Plug-Ins/HAL/MyStatusAudio.driver"
        let quote: (String) -> String = { "'" + $0.replacingOccurrences(of: "'", with: "'\\''") + "'" }
        let command = """
        set -eu
        /usr/bin/codesign --verify --deep --strict \(quote(driver.path))
        checksum=$(/usr/bin/shasum -a 256 \(quote(driver.appendingPathComponent("Contents/MacOS/MyStatusAudio").path)))
        test "${checksum%% *}" = '\(digest)'
        /usr/bin/install -d -o root -g wheel -m 0755 /Library/Audio/Plug-Ins/HAL
        staging=$(/usr/bin/mktemp -d /Library/Audio/Plug-Ins/HAL/.MyStatusAudio.XXXXXX)
        trap '/bin/rm -rf "$staging"' 0
        /usr/bin/ditto --norsrc --noextattr \(quote(driver.path)) "$staging/MyStatusAudio.driver"
        /usr/sbin/chown -R root:wheel "$staging/MyStatusAudio.driver"
        /bin/chmod -R go-w "$staging/MyStatusAudio.driver"
        /usr/bin/codesign --verify --deep --strict "$staging/MyStatusAudio.driver"
        "$staging/MyStatusAudio.driver/Contents/Resources/mystatus-audio-prepare" \(getuid())
        if test -e \(quote(destination)); then
            /bin/mv \(quote(destination)) "$staging/previous.driver"
        fi
        /bin/mv "$staging/MyStatusAudio.driver" \(quote(destination))
        /usr/bin/install -d -o root -g wheel -m 0755 /Library/LaunchDaemons
        /bin/launchctl bootout system/local.statusdeck.audio.memory.\(getuid()) 2>/dev/null || true
        /usr/bin/install -o root -g wheel -m 0644 \(quote(destination + "/Contents/Resources/prepare-launchd.plist")) /Library/LaunchDaemons/local.statusdeck.audio.memory.\(getuid()).plist
        /usr/libexec/PlistBuddy -c 'Set :Label local.statusdeck.audio.memory.\(getuid())' /Library/LaunchDaemons/local.statusdeck.audio.memory.\(getuid()).plist
        /usr/libexec/PlistBuddy -c 'Set :ProgramArguments:1 \(getuid())' /Library/LaunchDaemons/local.statusdeck.audio.memory.\(getuid()).plist
        /bin/launchctl bootstrap system /Library/LaunchDaemons/local.statusdeck.audio.memory.\(getuid()).plist
        /usr/bin/killall -TERM coreaudiod || true
        """
        let script = "on run argv\n do shell script (item 1 of argv) with administrator privileges\nend run"
        isInstalling = true; error = nil
        let attempt = UUID(); installID = attempt
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let result = Self.runInstaller(script: script, command: command)
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    guard let self else { return }
                    self.isInstalling = false
                    if result.status != 0 {
                        self.error = result.output.contains("(-128)")
                            ? DeckL("安装已取消。", "Installation was cancelled.")
                            : DeckL("驱动安装失败：", "Driver installation failed: ") + String(result.output.suffix(700))
                    }
                    self.refresh()
                    for delay in [1.0, 3, 6, 10] {
                        DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in
                            guard let self, self.installID == attempt else { return }
                            self.refresh()
                            if delay == 10 && result.status == 0 && !self.isReady {
                                self.error = DeckL("驱动文件已安装，但音频设备尚未就绪。请重新打开 MyStatus 后重试。", "Driver files were installed, but the audio device is not ready. Reopen MyStatus and try again.")
                            }
                        }
                    }
                }
            }
        }
    }

    nonisolated private static func runInstaller(script: String, command: String) -> (status: Int32, output: String) {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
        process.arguments = ["-e", script, "--", command]
        let pipe = Pipe()
        process.standardOutput = pipe; process.standardError = pipe
        let timeout = DispatchWorkItem { if process.isRunning { process.terminate() } }
        do {
            try process.run()
            DispatchQueue.global(qos: .utility).asyncAfter(deadline: .now() + 180, execute: timeout)
            let bytes = pipe.fileHandleForReading.readDataToEndOfFile()
            process.waitUntilExit(); timeout.cancel()
            let output = String(decoding: bytes, as: UTF8.self)
            let folder = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
                .appendingPathComponent("StatusDeck", isDirectory: true)
            try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            try? "exit=\(process.terminationStatus)\n\(output)".write(to: folder.appendingPathComponent("audio-driver-install.log"), atomically: true, encoding: .utf8)
            return (process.terminationStatus, output)
        } catch { timeout.cancel(); return (-1, error.localizedDescription) }
    }
}
