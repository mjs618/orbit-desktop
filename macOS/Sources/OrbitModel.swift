import AppKit
import SwiftUI
import UniformTypeIdentifiers

enum SectionTab: String, CaseIterable {
    case sessions = "会话", files = "暂存", focus = "专注"
}

struct FocusClock {
    var minutes = 25
    var deadline: Date?
    var paused: Int?
    var finished = false

    var active: Bool { deadline != nil || paused != nil }
    func seconds(at date: Date) -> Int {
        if finished { return 0 }
        if let deadline { return max(0, Int(ceil(deadline.timeIntervalSince(date)))) }
        return paused ?? minutes * 60
    }

    mutating func toggle(at date: Date) {
        if deadline != nil {
            let rest = seconds(at: date)
            deadline = nil
            if rest > 0 { paused = rest } else { finished = true }
        } else {
            finished = false
            deadline = date.addingTimeInterval(TimeInterval(seconds(at: date)))
            paused = nil
        }
    }

    mutating func update(at date: Date) {
        if let deadline, date >= deadline {
            self.deadline = nil
            finished = true
        }
    }
}

@MainActor
final class OrbitModel: ObservableObject {
    let shelf = FileShelf()
    @Published var open = false
    @Published var pinned = false
    @Published var layout: IslandLayout
    @Published var tab = SectionTab.sessions
    @Published var query = ""
    @Published var reading: OrbitSession?
    @Published var sessions = [OrbitSession]()
    @Published var missing = false
    @Published var refreshing = false
    @Published var unread: [UUID: Date] = [:]
    @Published var message = ""
    @Published var clock = FocusClock()
    @Published var now = Date()

    var resize: () -> Void = {}
    private var dismissMessage: Task<Void, Never>?
    private let launched = Date()
    private let reader: SessionReader

    init(layout: IslandLayout, home: URL) {
        self.layout = layout
        reader = SessionReader(home: home)
    }

    var filtered: [OrbitSession] {
        let terms = query.split(whereSeparator: \.isWhitespace)
        return sessions.filter { item in
            terms.allSatisfy { (item.title + " " + item.project).localizedCaseInsensitiveContains(String($0)) }
        }
    }

    var countdown: String {
        let total = clock.seconds(at: now)
        return String(format: "%02d:%02d", total / 60, total % 60)
    }

    func toggleFocus() {
        now = Date()
        clock.toggle(at: now)
    }

    func tick(at date: Date) {
        guard clock.deadline != nil else { return }
        now = date
        if clock.seconds(at: date) == 0 {
            clock.update(at: date)
            if open && tab != .focus { tell("专注结束，休息一下") }
        }
    }

    func show(_ page: SectionTab? = nil) {
        if let page { tab = page }
        else if clock.finished { tab = .focus }
        if !open { open = true; resize() }
    }

    func close() {
        query = ""
        reading = nil
        message = ""
        if open { open = false; resize() }
    }

    func escape() {
        if reading != nil { reading = nil }
        else if tab == .sessions && !query.isEmpty { query = "" }
        else { close() }
    }

    func tell(_ text: String) {
        dismissMessage?.cancel()
        message = text
        dismissMessage = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 2_300_000_000)
            if !Task.isCancelled { self?.message = "" }
        }
    }

    func refresh() {
        guard !refreshing else { return }
        refreshing = true
        let source = reader
        Task {
            let result = await Task.detached(priority: .utility) { try? source.read() }.value
            apply(result, since: launched)
            refreshing = false
        }
    }

    func apply(_ result: [OrbitSession]?, since: Date) {
        missing = result == nil
        let items = result ?? []
        let known = Dictionary(uniqueKeysWithValues: sessions.map { ($0.id, $0) })
        var next = [UUID: Date]()
        for item in items where item.state == .completed && item.date > since {
            let old = known[item.id]
            if unread[item.id] == item.date || old?.date != item.date || old?.state != .completed {
                next[item.id] = item.date
            }
        }
        if unread != next { unread = next }
        if sessions != items { sessions = items }
    }

    func acknowledge(_ item: OrbitSession) {
        if unread[item.id] == item.date { unread.removeValue(forKey: item.id) }
    }

    func preview(_ item: OrbitSession) {
        guard item.reply != nil else { visit(item); return }
        reading = item
        acknowledge(item)
    }

    func visit(_ item: OrbitSession) {
        guard let url = URL(string: "codex://threads/" + item.id.uuidString.lowercased()),
              NSWorkspace.shared.urlForApplication(toOpen: url) != nil,
              NSWorkspace.shared.open(url) else {
            tell("无法打开会话，请检查 Codex 客户端")
            return
        }
        acknowledge(item)
        if !pinned { close() }
    }

    func accept(_ providers: [NSItemProvider]) -> Bool {
        let type = UTType.fileURL.identifier
        let inputs = providers.filter { $0.hasItemConformingToTypeIdentifier(type) }
        guard !inputs.isEmpty else { return false }
        show(.files)
        Task {
            var urls = [URL]()
            for source in inputs {
                let data: Data? = await withCheckedContinuation { done in
                    source.loadDataRepresentation(forTypeIdentifier: type) { data, _ in
                        done.resume(returning: data)
                    }
                }
                if let data, let url = URL(dataRepresentation: data, relativeTo: nil), url.isFileURL {
                    urls.append(url)
                }
            }
            shelf.add(urls)
            if urls.count != inputs.count { tell("有文件无法读取") }
        }
        return true
    }
}
