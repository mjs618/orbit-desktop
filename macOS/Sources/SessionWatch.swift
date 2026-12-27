import Foundation
import CoreServices

// A write only marks the existing reader dirty. Never accept paths from event payloads.
final class SessionWatch {
    private var stream: FSEventStreamRef?
    private let changed: () -> Void

    init(home: URL, changed: @escaping () -> Void) {
        self.changed = changed
        let root = home.resolvingSymlinksInPath().appendingPathComponent("sessions")
        var context = FSEventStreamContext(version: 0, info: Unmanaged.passUnretained(self).toOpaque(),
                                           retain: nil, release: nil, copyDescription: nil)
        guard let source = FSEventStreamCreate(nil, { _, info, _, _, _, _ in
            if let info { Unmanaged<SessionWatch>.fromOpaque(info).takeUnretainedValue().changed() }
        }, &context, [root.path] as CFArray, FSEventStreamEventId(kFSEventStreamEventIdSinceNow),
            0.4, FSEventStreamCreateFlags(kFSEventStreamCreateFlagFileEvents)) else { return }
        FSEventStreamSetDispatchQueue(source, .main)
        if FSEventStreamStart(source) { stream = source }
        else {
            FSEventStreamInvalidate(source)
            FSEventStreamRelease(source)
        }
    }

    deinit {
        if let stream {
            FSEventStreamStop(stream)
            FSEventStreamInvalidate(stream)
            FSEventStreamRelease(stream)
        }
    }
}
