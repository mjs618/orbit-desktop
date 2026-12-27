import AppKit
import CryptoKit
import SwiftUI
import UniformTypeIdentifiers

enum SectionTab: String, CaseIterable {
    case sessions = "会话", files = "暂存", focus = "专注"
    var icon: String {
        switch self {
        case .sessions: return "bubble.left.and.bubble.right"
        case .files: return "tray"
        case .focus: return "clock"
        }
    }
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
    enum Notice { case results, snoozed, focus, sample, handoff }
    @Published private(set) var notice: Notice?
    @Published private(set) var expires: Date?
    private var timeout: Task<Void, Never>?
    private var announced = [UUID: Date]()
    private var alertsAfter = Date()
    var alertsEnabled = true {
        didSet { resetAlerts() }
    }
    var hidden = false {
        didSet { resetAlerts() }
    }
    let shelf = FileShelf()
    @Published private(set) var stage = IslandStage.compact
    @Published private(set) var dropping = false
    var open: Bool { stage == .expanded }
    var hoverEnabled = true
    private var hoverDelay: Task<Void, Never>?
    @Published var pinned = false
    @Published var reduceMotion = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
    @Published var layout: IslandLayout
    @Published private(set) var tab = SectionTab.sessions
    @Published var query = "" { didSet { if oldValue != query { resetListActions() } } }
    @Published var onlyUnread = false { didSet { if oldValue != onlyUnread { resetListActions() } } }
    @Published var onlyLater = false { didSet { if oldValue != onlyLater { resetListActions() } } }
    @Published var onlyFavorites = false { didSet { if oldValue != onlyFavorites { resetListActions() } } }
    @Published private(set) var favorites = Set<UUID>()
    @Published private(set) var later = [UUID: Date]()
    @Published var changingDelay: OrbitSession?
    @Published var reading: OrbitSession? {
        didSet {
            resetListActions()
            if reading == nil { back.removeAll(); forward.removeAll() }
        }
    }
    private typealias Position = (id: UUID, stamp: Date)
    private var back = [Position]()
    private var forward = [Position]()
    @Published var sessions = [OrbitSession]()
    @Published var missing = false
    @Published var refreshing = false
    @Published private(set) var opening: UUID?
    @Published private(set) var phase = ThreadLink.Phase.checking
    private var retryTarget: (id: UUID, date: Date)?
    private var pendingFocus = false
    private var linkTask: Task<Void, Never>?
    var openThread: @MainActor (UUID, URL, (ThreadLink.Phase) -> Void) async -> ThreadLink.Phase = ThreadLink.open
    private var navigation = 0
    @Published var unread: [UUID: Date] = [:]
    @Published var message = ""
    @Published var clock = FocusClock()
    @Published var now = Date()

    var resize: () -> Void = {}
    private var dismissMessage: Task<Void, Never>?
    private let launched = Date()
    private let reader: SessionReader
    private var readThrough = [UUID: Date]()
    private var lastBaseline = Date()
    private struct Reminder: Codable, Equatable {
        let stamp: Date
        let deadline: Date
        var notified = false
    }
    private let defaults: UserDefaults?
    private let storeKey: String
    private var reminders = [String: Reminder]()
    private var undoBatch = [String: (scheduled: Reminder, previous: Reminder?)]()
    private struct Inbox: Codable, Equatable {
        var unread = [String: Date]()
        var favorites = [String: Date]()
    }
    private var inbox = Inbox()
    private var inboxKey: String { storeKey + ".inbox" }
    @Published private var readUndo = [UUID: (stamp: Date, reminder: Reminder?)]()

    private static func digest(_ value: String) -> String {
        Data(SHA256.hash(data: Data(value.utf8))).base64EncodedString()
    }

    private func saveReminders() {
        guard let defaults else { return }
        if reminders.isEmpty { defaults.removeObject(forKey: storeKey) }
        else if let data = try? PropertyListEncoder().encode(reminders) { defaults.set(data, forKey: storeKey) }
    }

    private func saveInbox() {
        guard let defaults else { return }
        if inbox == Inbox() { defaults.removeObject(forKey: inboxKey) }
        else if let data = try? PropertyListEncoder().encode(inbox) { defaults.set(data, forKey: inboxKey) }
    }

    init(layout: IslandLayout, home: URL, defaults: UserDefaults? = nil) {
        self.layout = layout
        reader = SessionReader(home: home)
        self.defaults = defaults
        storeKey = "OrbitLater." + Self.digest(home.standardizedFileURL.path)
        if let data = defaults?.data(forKey: storeKey),
           let saved = try? PropertyListDecoder().decode([String: Reminder].self, from: data) {
            reminders = saved
        }
        if let data = defaults?.data(forKey: inboxKey),
           let saved = try? PropertyListDecoder().decode(Inbox.self, from: data) {
            inbox = saved
        }
    }

    func toggleFavorite(_ id: UUID) {
        guard let item = sessions.first(where: { $0.id == id }) else { return }
        let key = Self.digest(id.uuidString)
        if favorites.remove(id) == nil {
            favorites.insert(id)
            inbox.favorites[key] = item.date
        } else {
            inbox.favorites.removeValue(forKey: key)
        }
        saveInbox()
    }

    private func resetListActions() {
        if !readUndo.isEmpty { readUndo.removeAll() }
        if changingDelay != nil { changingDelay = nil }
    }

    var filtered: [OrbitSession] {
        let terms = query.split(whereSeparator: \.isWhitespace)
        let hits = sessions.filter { item in
            (!onlyUnread || unread[item.id] == item.date) &&
                (!onlyFavorites || favorites.contains(item.id)) &&
                (!onlyLater || later[item.id] != nil) &&
                terms.allSatisfy { (item.title + " " + item.project).localizedCaseInsensitiveContains(String($0)) }
        }
        return onlyLater ? hits.sorted { (later[$0.id] ?? .distantFuture) < (later[$1.id] ?? .distantFuture) } : hits
    }

    var unreadReplies: [OrbitSession] {
        filtered.filter { unread[$0.id] == $0.date && $0.reply != nil }
    }

    func isDue(_ id: UUID) -> Bool {
        guard !reminders.isEmpty, let stamp = unread[id] else { return false }
        return reminders[Self.digest(id.uuidString)]?.stamp == stamp
    }

    private func reply(at position: Position) -> OrbitSession? {
        sessions.first { $0.id == position.id && $0.date == position.stamp && $0.reply != nil }
    }

    var canReadPrevious: Bool { !back.isEmpty }
    var canReadForward: Bool { !forward.isEmpty }

    func readPrevious() {
        guard let current = reading, let position = back.popLast(), let item = reply(at: position) else { return }
        if reply(at: (current.id, current.date)) != nil { forward.append((current.id, current.date)) }
        reading = item
    }

    func readNext() {
        guard let current = reading else { return }
        let revisit = forward.popLast().flatMap { reply(at: $0) }
        guard let next = revisit ?? unreadReplies.first else { return }
        if current != next, reply(at: (current.id, current.date)) != nil { back.append((current.id, current.date)) }
        if revisit != nil { reading = next } else { preview(next) }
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
        // Reserve the banner for focus first so reminders due on the same tick stay queued.
        if clock.deadline != nil {
            now = date
            if clock.seconds(at: date) == 0 {
                clock.update(at: date)
                present(.focus)
            }
        }
        if later.values.contains(where: { $0 <= date }) {
            apply(sessions, since: lastBaseline, at: date)
        }
    }

    private func resetAlerts() {
        alertsAfter = Date()
        if notice != nil { cancelPeek() }
    }

    func present(_ kind: Notice) {
        guard !hidden, !dropping, alertsEnabled || kind == .sample else { return }
        if open {
            if kind == .focus && tab != .focus { tell("专注结束，休息一下") }
            if kind == .results && (tab != .sessions || reading != nil) { tell("有新结果，点会话查看") }
            return
        }
        // Don't replace shortcut buttons under a user's pointer.
        if notice == .handoff {
            if kind == .focus { pendingFocus = true }
            return
        }
        guard stage == .compact || notice != nil else { return }
        if notice == .focus && kind == .results { return }
        let held = notice != nil && expires == nil
        notice = kind
        move(to: .peek)
        if !held { expireNotice() }
    }

    private func expireNotice(after seconds: Int = 5) {
        timeout?.cancel()
        expires = Date().addingTimeInterval(Double(seconds))
        timeout = Task { [weak self] in
            try? await Task.sleep(for: .seconds(seconds))
            if !Task.isCancelled { self?.cancelPeek() }
        }
    }

    private func clearNotice() {
        timeout?.cancel()
        undoBatch.removeAll()
        expires = nil
        retryTarget = nil
        pendingFocus = false
        notice = nil
    }

    func openResult(_ item: OrbitSession) {
        guard notice == .results, opening == nil, unread.count == 1, unread[item.id] == item.date else { return }
        clearNotice()
        notice = .handoff
        visit(item)
    }

    func revealNotice() {
        guard let kind = notice else { return }
        if kind == .focus { show(.focus); return }
        show(.sessions)
        if kind == .snoozed { onlyLater = !later.isEmpty; return }
        guard kind == .results else { return }
        onlyUnread = !unread.isEmpty
        guard onlyUnread, unread.count == 1, let item = filtered.first else { return }
        if item.reply != nil { preview(item) }
    }

    private func move(to target: IslandStage) {
        hoverDelay?.cancel()
        guard stage != target else { return }
        stage = target
        resize()
    }

    func hover(_ inside: Bool) {
        hoverDelay?.cancel()
        if notice != nil {
            if notice == .handoff && (opening != nil || phase == .sent) { return }
            if inside { timeout?.cancel(); expires = nil }
            else { expireNotice() }
            return
        }
        guard !hidden, !open, !dropping, hoverEnabled, inside == (stage == .compact) else { return }
        hoverDelay = Task { [weak self] in
            try? await Task.sleep(nanoseconds: inside ? 220_000_000 : 180_000_000)
            guard !Task.isCancelled else { return }
            self?.move(to: inside ? .peek : .compact)
        }
    }

    func targetDrop(_ active: Bool) {
        guard dropping != active else { return }
        clearNotice()
        dropping = active
        if !open { move(to: active ? .peek : .compact) }
    }

    func cancelPeek() {
        let resume = notice == .handoff || notice == .focus || notice == .snoozed
        let focus = pendingFocus && clock.finished
        clearNotice()
        dropping = false
        if !open { move(to: .compact) }
        if focus { present(.focus) }
        if resume { announceUnread() }
    }

    func show(_ page: SectionTab? = nil) {
        clearNotice()
        navigation &+= 1
        if !open { clearDetail() }
        dropping = false
        if let page {
            reading = nil
            message = ""
            tab = page
        } else if !open && clock.finished { tab = .focus }
        move(to: .expanded)
    }

    func close() {
        clearNotice()
        navigation &+= 1
        dropping = false
        move(to: .compact)
    }

    // Keep the current page during the fold so clearing a filter cannot reveal other titles.
    func clearDetail() {
        query = ""
        onlyUnread = false
        onlyLater = false
        onlyFavorites = false
        reading = nil
        message = ""
    }

    func escape() {
        if changingDelay != nil { changingDelay = nil }
        else if tab == .sessions && reading != nil { reading = nil }
        else if tab == .sessions && !query.isEmpty { query = "" }
        else if tab == .sessions && onlyUnread { onlyUnread = false }
        else if tab == .sessions && onlyLater { onlyLater = false }
        else if tab == .sessions && onlyFavorites { onlyFavorites = false }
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

    func snooze(_ snapshot: [UUID: Date], at date: Date = Date()) {
        guard notice == .results, !snapshot.isEmpty, unread == snapshot else { return }
        undoBatch.removeAll()
        for (id, stamp) in snapshot {
            let key = Self.digest(id.uuidString)
            let scheduled = Reminder(stamp: stamp, deadline: date.addingTimeInterval(600))
            undoBatch[key] = (scheduled, reminders[key])
            reminders[key] = scheduled
        }
        saveReminders()
        notice = .snoozed
        apply(sessions, since: lastBaseline, at: date)
        if expires != nil { expireNotice() }
    }

    func undoSnooze(at date: Date = Date()) {
        guard notice == .snoozed, !undoBatch.isEmpty else { return }
        // A result may already have been due before the batch was postponed.
        for (key, value) in undoBatch where reminders[key] == value.scheduled {
            reminders[key] = value.previous
        }
        undoBatch.removeAll()
        saveReminders()
        notice = .results
        apply(sessions, since: lastBaseline, at: date)
        if expires != nil { expireNotice() }
    }

    func remind(_ item: OrbitSession, minutes: Int?, at date: Date = Date()) {
        changingDelay = nil
        guard item.state == .completed, sessions.contains(where: { $0.id == item.id && $0.date == item.date && $0.state == .completed }) else {
            tell("会话已更新，请返回列表")
            return
        }
        let key = Self.digest(item.id.uuidString)
        readUndo.removeValue(forKey: item.id)
        reminders[key] = minutes.map { Reminder(stamp: item.date, deadline: date.addingTimeInterval(Double($0) * 60)) }
        saveReminders()
        apply(sessions, since: lastBaseline, at: date)
    }

    func apply(_ result: [OrbitSession]?, since: Date, at date: Date = Date()) {
        lastBaseline = since
        missing = result == nil
        let items = result ?? []
        var next = [UUID: Date]()
        var pending = [UUID: Date]()
        var starred = Set<UUID>()
        let previous = inbox
        let cutoff = date.addingTimeInterval(-7 * 86400)
        inbox.unread = inbox.unread.filter { $0.value > cutoff }
        inbox.favorites = inbox.favorites.filter { $0.value > cutoff }
        let before = reminders.count
        reminders = reminders.filter { $0.value.deadline > cutoff }
        for item in items {
            let key = Self.digest(item.id.uuidString)
            if let stamp = inbox.favorites[key] {
                starred.insert(item.id)
                inbox.favorites[key] = max(stamp, item.date)
            }
            if let stamp = inbox.unread[key], item.date > stamp, item.state != .updated {
                inbox.unread.removeValue(forKey: key)
            }
            if let saved = reminders[key] {
                if item.state != .updated && item.date > saved.stamp { reminders.removeValue(forKey: key) }
                else if item.state == .completed && item.date == saved.stamp {
                    if saved.deadline > date { pending[item.id] = saved.deadline }
                    else { next[item.id] = item.date }
                    continue
                }
            }
            if item.state == .completed && (inbox.unread[key] == item.date || item.date > (readThrough[item.id] ?? since)) {
                if item.date <= since { announced[item.id] = item.date }
                next[item.id] = item.date
                inbox.unread[key] = item.date
            }
        }
        if before != reminders.count { saveReminders() }
        if previous != inbox { saveInbox() }
        if favorites != starred { favorites = starred }
        if result != nil && !readUndo.isEmpty {
            readUndo = readUndo.filter { id, receipt in
                items.contains { $0.id == id && $0.date == receipt.stamp && $0.state == .completed }
            }
        }
        if later != pending { later = pending }
        if result != nil && pending.isEmpty { onlyLater = false }
        if unread != next { unread = next }
        if result != nil && next.isEmpty && readUndo.isEmpty { onlyUnread = false }
        if sessions != items {
            sessions = items
            back = back.filter { reply(at: $0) != nil }
            forward = forward.filter { reply(at: $0) != nil }
        }
        if let item = changingDelay, !items.contains(item) { changingDelay = nil }
        if (next.isEmpty && notice == .results) || (pending.isEmpty && notice == .snoozed) { cancelPeek() }
        announceUnread()
    }

    // A handoff or a timer may occupy the banner while the next result arrives.
    private func announceUnread() {
        guard notice != .handoff && notice != .focus && notice != .snoozed else { return }
        var fresh = false
        var changed = false
        for (id, stamp) in unread {
            let key = Self.digest(id.uuidString)
            if let saved = reminders[key], saved.stamp == stamp {
                guard !saved.notified else { continue }
                reminders[key]?.notified = true
                changed = true
            } else if stamp <= max(announced[id] ?? .distantPast, alertsAfter) { continue }
            announced[id] = stamp
            fresh = true
        }
        if changed { saveReminders() }
        if fresh { present(.results) }
    }

    var visibleUnread: [UUID: Date] {
        var result = [UUID: Date]()
        for item in filtered where unread[item.id] == item.date { result[item.id] = item.date }
        return result
    }

    var undoCount: Int { readUndo.count }

    func markVisibleRead(_ snapshot: [UUID: Date]) {
        guard open, tab == .sessions, reading == nil, opening == nil, !snapshot.isEmpty,
              readUndo.isEmpty, visibleUnread == snapshot else { return }
        changingDelay = nil
        readUndo = Dictionary(uniqueKeysWithValues: snapshot.map { id, stamp in
            (id, (stamp, reminders[Self.digest(id.uuidString)]))
        })
        markRead(snapshot)
    }

    func dismissReadUndo() {
        readUndo.removeAll()
        if unread.isEmpty { onlyUnread = false }
    }

    func undoRead() {
        guard !missing, !readUndo.isEmpty else { return }
        var restored = unread
        for (id, receipt) in readUndo where readThrough[id] == receipt.stamp {
            let key = Self.digest(id.uuidString)
            guard reminders[key] == nil,
                  sessions.contains(where: { $0.id == id && $0.date == receipt.stamp && $0.state == .completed }) else { continue }
            readThrough.removeValue(forKey: id)
            restored[id] = receipt.stamp
            if let reminder = receipt.reminder { reminders[key] = reminder }
            else { inbox.unread[key] = receipt.stamp }
        }
        saveReminders()
        saveInbox()
        unread = restored
        dismissReadUndo()
    }

    private func markRead(_ receipts: [UUID: Date]) {
        var remaining = unread
        let before = reminders.count
        for (id, stamp) in receipts {
            let key = Self.digest(id.uuidString)
            if reminders[key]?.stamp == stamp { reminders.removeValue(forKey: key) }
            inbox.unread.removeValue(forKey: key)
            readThrough[id] = stamp
            remaining.removeValue(forKey: id)
        }
        if before != reminders.count { saveReminders() }
        saveInbox()
        unread = remaining
        if unread.isEmpty && readUndo.isEmpty { onlyUnread = false }
    }

    func acknowledge(_ item: OrbitSession) {
        guard unread[item.id] == item.date else { return }
        markRead([item.id: item.date])
    }

    func preview(_ item: OrbitSession) {
        guard item.reply != nil else { visit(item); return }
        reading = item
        acknowledge(item)
    }

    func retryHandoff() {
        guard notice == .handoff, opening == nil, let target = retryTarget else { return }
        guard let item = sessions.first(where: { $0.id == target.id && $0.date == target.date }) else {
            cancelPeek()
            return
        }
        timeout?.cancel()
        expires = nil
        visit(item)
    }

    func cancelHandoff() {
        guard opening != nil && phase != .sending else { return }
        linkTask?.cancel()
        linkTask = nil
        opening = nil
        if notice == .handoff { cancelPeek() }
    }

    func visit(_ item: OrbitSession) {
        guard opening == nil else { tell("正在打开会话，请稍候"); return }
        let page = navigation
        let detail = reading
        phase = .checking
        opening = item.id
        linkTask = Task {
            let result = await openThread(item.id, reader.home) { step in
                if !Task.isCancelled { self.phase = step }
            }
            guard !Task.isCancelled else { return }
            linkTask = nil
            opening = nil
            phase = result
            if result == .sent { acknowledge(item) }
            if notice == .handoff {
                retryTarget = result == .sent ? nil : (item.id, item.date)
                expireNotice(after: result == .sent ? 1 : 5)
                return
            }
            guard navigation == page, reading == detail, !dropping, open else { return }
            if result != .sent { tell(result.title) }
            else if !pinned && unread[item.id] == nil { close() }
        }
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
