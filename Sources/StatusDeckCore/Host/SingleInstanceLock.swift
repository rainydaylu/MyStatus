import Darwin
import Foundation

enum AppInstanceIdentity {
    static func isPreview(bundleID: String?, declaredPreview: Bool) -> Bool {
        declaredPreview || bundleID == "local.statusdeck.marketing-preview"
    }

    static func belongsToMyStatus(bundleID: String?, executableName: String?) -> Bool {
        ["local.statusdeck.app", "local.statusdeck.marketing-preview"].contains(bundleID ?? "")
            || ["mystatus", "StatusDeck", "mystatus-render"].contains(executableName ?? "")
    }

    static var isPreview: Bool {
        isPreview(bundleID: Bundle.main.bundleIdentifier,
                  declaredPreview: Bundle.main.object(forInfoDictionaryKey: "StatusDeckPreview") as? Bool ?? false)
    }
}

/// One lease for bundled and SwiftPM launches alike. Never unlink the lock file:
/// replacing its inode would let two processes each hold a different lock.
final class SingleInstanceLock {
    private let descriptor: Int32

    init(url: URL) throws {
        let fd = open(url.path, O_CREAT | O_RDWR | O_CLOEXEC | O_NOFOLLOW, 0o600)
        guard fd >= 0 else { throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO) }
        guard flock(fd, LOCK_EX | LOCK_NB) == 0 else {
            let code = errno; close(fd)
            throw POSIXError(POSIXErrorCode(rawValue: code) ?? .EIO)
        }
        descriptor = fd
    }

    deinit { close(descriptor) }
}

enum KeyboardDebugSafety {
    static var debuggerAttached: Bool {
        var info = kinfo_proc(), size = MemoryLayout<kinfo_proc>.size
        var query: [Int32] = [CTL_KERN, KERN_PROC, KERN_PROC_PID, getpid()]
        let result = query.withUnsafeMutableBufferPointer {
            sysctl($0.baseAddress, u_int($0.count), &info, &size, nil, 0)
        }
        return result == 0 && (info.kp_proc.p_flag & P_TRACED) != 0
    }

    static func shouldPause(debuggerAttached: Bool, arguments: [String]) -> Bool {
        debuggerAttached && !arguments.contains("--allow-debug-key-events")
    }

    static var shouldPause: Bool {
        shouldPause(debuggerAttached: debuggerAttached, arguments: CommandLine.arguments)
    }
}
