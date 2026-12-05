import Darwin
import Foundation

// Sleeps in the kernel until the parent exits; no audio IO or polling timer.
let args = CommandLine.arguments
guard args.count == 4, let parent = Int32(args[1]), parent > 1 else { exit(64) }
let output = args[2]
let system = args[3].isEmpty ? nil : args[3]
let queue = kqueue()
guard queue >= 0 else { exit(1) }
var event = kevent(ident: UInt(parent), filter: Int16(EVFILT_PROC), flags: UInt16(EV_ADD | EV_ENABLE | EV_ONESHOT),
                   fflags: UInt32(NOTE_EXIT), data: 0, udata: nil)
if kevent(queue, &event, 1, nil, 0, nil) == 0 {
    var result = kevent()
    _ = kevent(queue, nil, 0, &result, 1, nil)
}
VirtualAudioDevice.restore(output: output, system: system)
close(queue)
