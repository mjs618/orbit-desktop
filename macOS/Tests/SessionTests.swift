import Foundation

func runSessionTests() throws {
    let manager = FileManager.default
    let home = manager.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
    try manager.createDirectory(at: home, withIntermediateDirectories: false)
    defer { try? manager.removeItem(at: home) }
    let reader = SessionReader(home: home)
    let now = Date(timeIntervalSince1970: floor(Date().timeIntervalSince1970))
    let formatter = DateFormatter()
    formatter.locale = Locale(identifier: "en_US_POSIX")
    formatter.calendar = Calendar(identifier: .gregorian)
    formatter.dateFormat = "yyyy/MM/dd"
    let folder = home.appendingPathComponent("sessions/" + formatter.string(from: now))
    try manager.createDirectory(at: folder, withIntermediateDirectories: true)
    let stamp = ISO8601DateFormatter().string(from: now)
    let id = UUID()
    let file = folder.appendingPathComponent("rollout-demo.jsonl")
    let meta = #"{"type":"session_meta","payload":{"id":"\#(id)","source":"vscode","cwd":"/demo/读书会"}}"#
    func event(_ kind: String, _ message: String = "") -> String {
        #"{"timestamp":"\#(stamp)","type":"event_msg","payload":{"type":"\#(kind)","last_agent_message":"\#(message)"}}"#
    }
    func read(_ events: [String]) throws -> [OrbitSession] {
        let lines = ([meta] + events).joined(separator: "\n") + "\n"
        try Data(lines.utf8).write(to: file)
        try manager.setAttributes([.modificationDate: now], ofItemAtPath: file.path)
        return try reader.read(now: now)
    }
    let done = event("task_complete", "书目已整理")
    let index = home.appendingPathComponent("session_index.jsonl")
    let title = #"{"id":"\#(id)","thread_name":" 秋季\n书单 "}"#
    try Data(("bad\n" + title + "\n").utf8).write(to: index)
    let first = try read([done, event("token_count")])
    if first.isEmpty {
        let base = home.standardizedFileURL.resolvingSymlinksInPath()
        let day = base.appendingPathComponent("sessions", isDirectory: true)
            .appendingPathComponent(formatter.string(from: now), isDirectory: true)
        let files = try manager.contentsOfDirectory(at: day, includingPropertiesForKeys: nil)
        print("Fixture directory canonical:", day.resolvingSymlinksInPath().path == day.path, "entries:", files.count)
        for url in files {
            let props = try url.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey, .contentModificationDateKey])
            print("Fixture file canonical:", url.resolvingSymlinksInPath().path == url.path,
                  "regular:", props.isRegularFile == true, "nonlink:", props.isSymbolicLink == false,
                  "seconds from test clock:", props.contentModificationDate?.timeIntervalSince(now) ?? .nan)
        }
    }
    precondition(first.count == 1, "A valid main session must be listed")
    precondition(first[0].title == "秋季书单", "Index title must be normalized")
    precondition(first[0].project == "读书会", "Project name must be extracted")
    precondition(first[0].id == id && first[0].state == .completed && first[0].reply == "书目已整理")

    try manager.removeItem(at: index)
    let active = try read([done, event("task_started"), event("user_message"), event("agent_message")])
    precondition(active.first?.state == .running && active.first?.reply == nil)
    for (newest, state) in [(event("task_started"), SessionState.running), (event("turn_aborted"), .stopped),
                            (event("user_message"), .updated), ("{", .updated),
                            (event("task_complete", String(repeating: "x", count: 65537)), .completed),
                            (event("task_complete", String(repeating: "x", count: 300000)), .updated)] {
        let rows = try read([done, newest])
        precondition(rows.count == 1 && rows[0].title == "读书会" && rows[0].state == state && rows[0].reply == nil)
    }

    let child = meta.replacingOccurrences(of: #""vscode""#, with: #"{"subagent":{}}"#)
    try Data((child + "\n" + done).utf8).write(to: file)
    let excluded = try reader.read()
    precondition(excluded.isEmpty)

    let outside = home.appendingPathComponent("outside.jsonl")
    try Data((meta + "\n" + done).utf8).write(to: outside)
    try manager.removeItem(at: file)
    try manager.createSymbolicLink(at: file, withDestinationURL: outside)
    let linked = try reader.read()
    precondition(linked.isEmpty)
}
