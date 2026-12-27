import Foundation

enum SessionState: String { case running, completed, stopped, updated }

struct OrbitSession: Identifiable, Equatable {
    let id: UUID
    let title: String
    let project: String
    let date: Date
    let state: SessionState
    let reply: String?
}

struct SessionReader {
    let home: URL
    private typealias Object = [String: Any]

    func read(now: Date = Date()) throws -> [OrbitSession] {
        let base = home.standardizedFileURL.resolvingSymlinksInPath()
        let root = base.appendingPathComponent("sessions", isDirectory: true)
        guard try root.resourceValues(forKeys: [.isDirectoryKey]).isDirectory == true,
              root.resolvingSymlinksInPath().path == root.path else { throw CocoaError(.fileReadNoPermission) }

        let calendar = Calendar(identifier: .gregorian)
        let format = DateFormatter()
        format.locale = Locale(identifier: "en_US_POSIX")
        format.calendar = calendar
        format.dateFormat = "yyyy/MM/dd"
        let cutoff = calendar.date(byAdding: .day, value: -6, to: calendar.startOfDay(for: now))!
        let keys: Set<URLResourceKey> = [.isRegularFileKey, .isSymbolicLinkKey, .contentModificationDateKey]
        var candidates: [(url: URL, date: Date)] = []
        for offset in 0..<7 {
            let day = calendar.date(byAdding: .day, value: -offset, to: now)!
            let folder = root.appendingPathComponent(format.string(from: day), isDirectory: true)
            guard folder.resolvingSymlinksInPath().path == folder.path,
                  FileManager.default.fileExists(atPath: folder.path) else { continue }
            let entries = try FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: Array(keys))
            for file in entries where file.lastPathComponent.hasPrefix("rollout-") && file.pathExtension == "jsonl" {
                guard let attributes = try? file.resourceValues(forKeys: keys),
                      attributes.isRegularFile == true, attributes.isSymbolicLink == false,
                      let modified = attributes.contentModificationDate, modified >= cutoff, modified <= now else { continue }
                candidates.append((file, modified))
            }
        }

        let titles = loadTitles(base.appendingPathComponent("session_index.jsonl"))
        let fractional = ISO8601DateFormatter()
        fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        let seconds = ISO8601DateFormatter()
        var found = Set<UUID>()
        var result: [OrbitSession] = []
        for (url, modified) in candidates.sorted(by: { $0.date > $1.date }).prefix(256) {
            if result.count == 64 { break }
            guard let file = try? openFile(url) else { continue }
            defer { try? file.close() }
            guard let meta = try? metadata(file), let id = identifier(meta), found.insert(id).inserted,
                  let lines = try? tail(file, limit: 512 * 1024) else { continue }
            let project = projectName(meta["cwd"] as? String)
            var state: SessionState = .updated
            var date = modified
            var reply: String?
            var activity: Date?
            // A partial or oversized final record must not expose a previous turn's reply.
            for line in lines.reversed() {
                guard line.count <= 256 * 1024, let event = object(line) else { break }
                guard event["type"] as? String == "event_msg" else { continue }
                guard let payload = event["payload"] as? Object, let kind = payload["type"] as? String,
                      let stamp = event["timestamp"] as? String,
                      let time = fractional.date(from: stamp) ?? seconds.date(from: stamp),
                      time >= cutoff, time <= now else { break }
                if activity != nil && (kind == "task_complete" || kind == "turn_aborted") { break }
                switch kind {
                case "task_started": state = .running
                case "user_message", "agent_message":
                    activity = activity ?? time
                    continue
                case "turn_aborted": state = .stopped
                case "task_complete":
                    state = .completed
                    if let text = payload["last_agent_message"] as? String, text.utf16.count <= 65536,
                       !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { reply = text }
                default: continue
                }
                date = time
                break
            }
            result.append(OrbitSession(id: id, title: titles[id] ?? project, project: project,
                                       date: activity ?? date, state: state, reply: reply))
        }
        return result.sorted { $0.date > $1.date }
    }

    private func openFile(_ url: URL) throws -> FileHandle {
        // Directory enumeration may return an equivalent path with a different prefix.
        // Reject links at open time and check the actual descriptor, not its spelling.
        let fd = open(url.path, O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC)
        guard fd >= 0 else { throw CocoaError(.fileReadNoPermission) }
        var info = stat()
        guard fstat(fd, &info) == 0, info.st_mode & mode_t(S_IFMT) == mode_t(S_IFREG) else {
            close(fd)
            throw CocoaError(.fileReadNoPermission)
        }
        return FileHandle(fileDescriptor: fd, closeOnDealloc: true)
    }

    private func metadata(_ file: FileHandle) throws -> Object? {
        let head = try file.read(upToCount: 32 * 1024) ?? Data()
        var line = Data(head.prefix { $0 != 10 })
        // The instructions can be larger than the entire metadata read budget.
        if let marker = line.range(of: Data(",\"base_instructions\":".utf8)) {
            line = Data(line[..<marker.lowerBound]) + Data("}}".utf8)
        }
        guard let header = object(line), header["type"] as? String == "session_meta",
              let payload = header["payload"] as? Object, let source = payload["source"] as? String,
              source == "vscode" || source == "cli" else { return nil }
        return payload
    }

    private func tail(_ file: FileHandle, limit: Int) throws -> [Data] {
        let length = try file.seekToEnd()
        let count = Int(min(length, UInt64(limit)))
        let start = length - UInt64(count)
        try file.seek(toOffset: start)
        var data = try file.read(upToCount: count) ?? Data()
        if start > 0 {
            guard let newline = data.firstIndex(of: 10) else { return [] }
            data = data.dropFirst(newline + 1)
        }
        return data.split(separator: 10)
    }

    private func object(_ data: Data) -> Object? {
        (try? JSONSerialization.jsonObject(with: data)) as? Object
    }

    private func identifier(_ record: Object) -> UUID? {
        guard let value = record["id"] as? String, let uuid = UUID(uuidString: value),
              uuid.uuidString != "00000000-0000-0000-0000-000000000000" else { return nil }
        return uuid
    }

    private func clean(_ text: String) -> String {
        let plain = text.components(separatedBy: CharacterSet.controlCharacters.union(.newlines)).joined()
        return String(plain.trimmingCharacters(in: .whitespaces).prefix(116))
    }

    private func projectName(_ path: String?) -> String {
        guard let path, path.hasPrefix("/"), !path.hasPrefix("/Users/") || path.split(separator: "/").count > 2,
              !path.contains("/Library/") else { return "本地会话" }
        let leaf = clean((path as NSString).lastPathComponent)
        return leaf.isEmpty || leaf.count > 80 || leaf.contains("@") || leaf.hasPrefix(".") || leaf == "/" ? "本地会话" : leaf
    }

    private func loadTitles(_ url: URL) -> [UUID: String] {
        guard let file = try? openFile(url) else { return [:] }
        defer { try? file.close() }
        guard let rows = try? tail(file, limit: 4 * 1024 * 1024) else { return [:] }
        var titles: [UUID: String] = [:]
        for line in rows where line.count <= 16 * 1024 {
            guard let item = object(line), let id = identifier(item), let name = item["thread_name"] as? String else { continue }
            let title = clean(name)
            if !title.isEmpty { titles[id] = title }
        }
        return titles
    }
}
