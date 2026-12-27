import AppKit
import SwiftUI

@MainActor
func runIslandTests(_ attached: IslandLayout, _ floating: IslandLayout) throws {
    let epoch = Date(timeIntervalSince1970: 1000)
    var clock = FocusClock(minutes: 15)
    clock.toggle(at: epoch)
    clock.toggle(at: epoch.addingTimeInterval(20))
    precondition(clock.paused == 880 && clock.seconds(at: epoch.addingTimeInterval(99)) == 880)
    clock.toggle(at: epoch.addingTimeInterval(100))
    clock.update(at: epoch.addingTimeInterval(999))
    precondition(clock.finished && !clock.active)
    clock.toggle(at: epoch.addingTimeInterval(1000))
    precondition(!clock.finished && clock.seconds(at: epoch.addingTimeInterval(1000)) == 900)
    print("PASS focus pause, resume, wake and restart")

    let home = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    let controller = IslandController()
    controller.install(layout: attached, home: home)
    let window = controller.panel!
    let model = controller.model!
    print("INFO runner reduced motion \(model.reduceMotion)")
    // Exercise both display modes without changing the runner's preferences.
    model.reduceMotion = true
    model.show(.sessions)
    precondition(window.frame == attached.rect(.expanded))
    model.close()
    precondition(window.frame == attached.rect(.compact))
    model.reduceMotion = false
    defer { window.orderOut(nil) }
    // The test window only contains a generated fixture. Never capture a desktop.
    let now = Date()
    let id = UUID()
    func record(_ name: String, _ project: String, _ age: Double, _ status: SessionState = .completed,
                _ key: UUID = UUID()) -> OrbitSession {
        OrbitSession(id: key, title: name, project: project, date: now.addingTimeInterval(-age),
                     state: status, reply: status == .completed ? "周六傍晚，在山顶观景台集合。\n\n18:30  核对器材，准备星图和三脚架。\n19:00  观察月面和北斗七星。\n20:30  试拍星轨，记录曝光时间。" : nil)
    }
    let first = record("周末观星活动安排", "星空计划", 80, .completed, id)
    let items = [first, record("整理观星器材清单", "星空计划", 240),
                 record("山顶步道路线对比", "城市漫步", 3600, .running),
                 record("书展志愿者排班", "周末书展", 7200)]
    model.apply(items, since: now.addingTimeInterval(-300))
    precondition(model.unread.count == 2 && !model.open)
    window.orderFrontRegardless()
    let view = window.contentView!
    func wait(_ seconds: Double) {
        RunLoop.main.run(until: Date().addingTimeInterval(seconds))
        view.layoutSubtreeIfNeeded()
        view.displayIfNeeded()
    }
    func capture(_ name: String) throws {
        wait(0.48)
        let target = model.layout.rect(model.stage)
        // A busy display can return from the run loop before the last resize timer fires.
        let deadline = Date().addingTimeInterval(3)
        while (window.frame != target || view.bounds.size != target.size) && Date() < deadline { wait(0.04) }
        let rect = view.bounds
        precondition(window.frame == target && rect.size == target.size,
                     "\(name) did not settle: window \(window.frame.size), view \(rect.size), expected \(target.size)")
        guard let rep = view.bitmapImageRepForCachingDisplay(in: rect) else { throw CocoaError(.coderInvalidValue) }
        view.cacheDisplay(in: rect, to: rep)
        guard let png = rep.representation(using: .png, properties: [:]) else { throw CocoaError(.fileWriteUnknown) }
        try png.write(to: URL(fileURLWithPath: "build/preview-\(name).png"))
    }

    func escape() {
        let key = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: 1,
                                   windowNumber: window.windowNumber, context: nil, characters: "\u{1b}",
                                   charactersIgnoringModifiers: "\u{1b}", isARepeat: false, keyCode: 53)!
        window.sendEvent(key)
    }
    // Replay the same motion at fixed intervals so a busy runner cannot drop GIF frames.
    var reel = MotionPreview()
    func replay(from previous: IslandStage, hold: Double) throws {
        controller.resize(animated: false)
        let move = IslandMotion(from: model.layout.rect(previous), to: model.layout.rect(model.stage))
        let count = Int(ceil(move.duration * 30))
        for index in 1...count {
            window.setFrame(move.frame(at: move.duration * Double(index) / Double(count)), display: true)
            wait(index == count ? 0.20 : 0.03)
            try reel.append(view, delay: index == count ? hold : 0.03)
        }
    }

    try capture("compact")
    try reel.append(view, delay: 0.85)
    model.hover(true)
    model.hover(false)
    wait(0.30)
    precondition(model.stage == .compact && !window.canBecomeKey)
    model.hover(true)
    wait(0.30)
    precondition(model.stage == .peek && !window.isKeyWindow && !window.canBecomeKey && model.unread.count == 2)
    try replay(from: .compact, hold: 1.15)
    try capture("peek")
    model.hover(false)
    model.show(.sessions)
    try replay(from: .peek, hold: 1.45)
    try capture("sessions")
    precondition(model.open && window.canBecomeKey && model.unread.count == 2)
    let key = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: .command, timestamp: 1,
                               windowNumber: window.windowNumber, context: nil, characters: "3",
                               charactersIgnoringModifiers: "3", isARepeat: false, keyCode: 20)!
    precondition(window.performKeyEquivalent(with: key) && model.tab == .focus)
    model.clock = FocusClock(minutes: 25, paused: 1122)
    for _ in 0..<5 {
        wait(0.03)
        try reel.append(view, delay: 0.03)
    }
    try capture("focus")
    try reel.append(view, delay: 1.25)
    model.pinned = true
    controller.outsideClick()
    precondition(model.open)
    model.pinned = false
    escape()
    precondition(!model.open && model.reading == nil)
    try replay(from: .expanded, hold: 0.80)
    model.clock = FocusClock()
    model.targetDrop(true)
    try replay(from: .compact, hold: 0.90)
    try capture("drop")
    model.targetDrop(false)
    try replay(from: .peek, hold: 0.40)
    try reel.save()
    model.show(.sessions)
    wait(0.45)
    model.onlyUnread = true
    precondition(model.filtered.count == 2)
    model.query = "星空 器材"
    precondition(model.filtered.map(\.id) == [items[1].id])
    model.preview(first)
    precondition(model.unread[id] == nil && model.reading == first)
    precondition(model.filtered.map(\.id) == [items[1].id])
    try capture("reply")
    model.apply(nil, since: now.addingTimeInterval(-300))
    model.apply(items, since: now.addingTimeInterval(-300))
    precondition(model.unread[id] == nil && model.unread.count == 1 && model.onlyUnread)
    let newer = record("新的一轮", "星空计划", 0, .completed, id)
    model.apply([newer], since: now.addingTimeInterval(-300))
    model.acknowledge(first)
    precondition(model.reading == first && model.unread[id] == newer.date)
    escape()
    precondition(model.open && model.reading == nil && !model.query.isEmpty)
    escape()
    precondition(model.open && model.query.isEmpty)
    escape()
    precondition(model.open && !model.onlyUnread)
    escape()
    wait(0.30)
    precondition(!model.open)
    model.hover(true)
    controller.outsideClick()
    wait(0.30)
    precondition(model.stage == .compact && !window.canBecomeKey)
    model.hoverEnabled = false
    model.hover(true)
    wait(0.30)
    precondition(model.stage == .compact)
    func pointer(x: CGFloat, from: CGFloat, to: CGFloat? = nil) {
        sendPointer(window, x: x, from: from, to: to)
        wait(0.46)
    }
    pointer(x: 34, from: 18)
    precondition(model.open, "Clicking the planet must expand")
    pointer(x: 60, from: 30, to: 4)
    precondition(!model.open, "Dragging up must fold")
    pointer(x: 34, from: 4, to: 30)
    precondition(model.open, "Dragging down must expand")
    pointer(x: 60, from: 18)
    precondition(!model.open, "Clicking the strip must fold")
    print("PASS native click, drag up, drag down and click to close")
    model.hoverEnabled = true
    model.hover(true)
    wait(0.55)
    pointer(x: view.bounds.width - 29, from: 59)
    precondition(model.stage == .peek && model.clock.deadline != nil && !window.isKeyWindow, "Quick start")
    pointer(x: view.bounds.width - 29, from: 59)
    precondition(model.stage == .peek && model.clock.paused != nil && !window.isKeyWindow, "Quick pause")
    print("PASS quick timer controls without taking keyboard focus")
    model.hover(false)
    wait(0.46)
    precondition(model.stage == .compact)
    model.show()
    wait(0.06)
    model.close()
    wait(0.04)
    model.show()
    wait(0.48)
    precondition(window.frame == attached.rect(.expanded))
    controller.outsideClick()
    model.clock = FocusClock(minutes: 25, paused: 1122)
    controller.relocate(floating)
    precondition(window.frame == floating.rect(.compact))
    try capture("floating")
    precondition(window.frame == floating.rect(.compact) && !window.canBecomeKey)
    print("PASS hover cancellation, key events, pin, rapid reversal, display relocation and motion replay")
    let folder = home.appendingPathComponent("星空计划")
    try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    defer { try? FileManager.default.removeItem(at: home) }
    let note = folder.appendingPathComponent("观星清单.txt")
    try Data("星图、三脚架".utf8).write(to: note)
    precondition(!model.accept([NSItemProvider()]))
    precondition(model.accept([NSItemProvider(object: note as NSURL)]))
    let timeout = Date().addingTimeInterval(5)
    while model.shelf.files.isEmpty && Date() < timeout {
        RunLoop.main.run(until: Date().addingTimeInterval(0.05))
    }
    precondition(model.tab == .files && model.shelf.files == [note.standardizedFileURL])
    try capture("files")
    print("PASS file URL drop from the collapsed island")
    model.show(.sessions)
    model.preview(newer)
    precondition(model.reading == newer && !model.onlyUnread)
    model.targetDrop(true)
    precondition(model.accept([NSItemProvider(object: note as NSURL)]))
    precondition(model.tab == .files && model.reading == nil && !model.dropping)
    escape()
    precondition(!model.open)
    print("PASS real NSPanel, synthetic notched and floating layouts, filtering and new-round receipts")

    // Use a second reel, with the same layout and entirely synthetic events.
    controller.relocate(attached)
    model.clock = FocusClock()
    let baseline = Date()
    func completed(_ title: String, _ key: UUID = UUID()) -> OrbitSession {
        OrbitSession(id: key, title: title, project: "星空计划", date: Date(), state: .completed,
                     reply: "周六 18:30 在山顶观景台集合。\n\n请带上星图、三脚架和保暖外套。")
    }
    func refresh(_ records: [OrbitSession]?) { model.apply(records, since: baseline) }
    refresh(items)
    precondition(model.unread == [items[1].id: items[1].date] && model.notice == nil)
    model.acknowledge(items[1])
    precondition(model.notice == nil && model.unread.isEmpty)
    reel = MotionPreview()
    wait(0.32)
    try reel.append(view, delay: 0.65)
    let arrival = completed("观星计划已更新")
    refresh([arrival])
    precondition(model.stage == .peek && model.notice == .results && !window.canBecomeKey)
    try replay(from: .compact, hold: 0.65)
    try capture("notice")
    for _ in 0..<8 {
        wait(0.10)
        try reel.append(view, delay: 0.10)
    }
    model.hover(true)
    precondition(model.expires == nil && !window.isKeyWindow)
    sendPointer(window, x: 110, from: attached.barHeight + 23)
    wait(0.06)
    precondition(model.open && model.reading == arrival && model.unread.isEmpty)
    try replay(from: .peek, hold: 1.4)
    model.close()
    wait(0.32)
    try reel.append(view, delay: 0.6)
    model.clock = FocusClock(minutes: 15, deadline: Date())
    model.tick(at: Date())
    precondition(model.notice == .focus && model.clock.finished)
    try replay(from: .compact, hold: 1.20)
    try capture("finished")
    sendPointer(window, x: window.frame.width - 26, from: attached.barHeight + 23)
    wait(0.06)
    precondition(model.stage == .compact && model.clock.finished)
    try replay(from: .peek, hold: 0.60)
    try reel.save("notices")
    print("PASS private notice, click to read, focus reminder and dismiss")

    model.clock = FocusClock()
    let later = completed("第二轮", arrival.id)
    let other = completed("另一条回复")
    refresh([later, other])
    precondition(model.notice == .results && model.unread.count == 2)
    try capture("batch")
    model.hover(true)
    model.hover(false)
    wait(5.45)
    precondition(model.stage == .compact && model.notice == nil && model.unread.count == 2)
    refresh(nil)
    refresh([later, other])
    precondition(model.notice == nil && model.unread.count == 2)
    model.alertsEnabled = false
    let silent = completed("静音时完成")
    refresh([silent])
    model.alertsEnabled = true
    refresh([silent])
    precondition(model.notice == nil && model.unread.count == 1)
    model.hidden = true
    let hidden = completed("隐藏时完成")
    model.hidden = false
    refresh([hidden])
    precondition(model.notice == nil && model.unread.count == 1)
    model.targetDrop(true)
    refresh([completed("拖放时完成")])
    precondition(model.notice == nil && model.dropping)
    model.targetDrop(false)
    model.present(.sample)
    precondition(model.notice == .sample)
    model.cancelPeek()
    print("PASS grouping, automatic expiry, no duplicate after rescan, mute, hidden and drop suppression")

    let invalid = completed("无效目标", UUID(uuidString: "00000000-0000-0000-0000-000000000000")!)
    refresh([invalid])
    model.openResult(invalid)
    wait(0.55)
    precondition(model.notice == .handoff && model.opening == nil && !model.open && !window.isKeyWindow)
    precondition(model.phase == .failed("会话链接无效") && model.unread.count == 1)
    model.cancelPeek()
    model.show(.sessions)
    model.visit(invalid)
    wait(0.35)
    precondition(model.open && model.opening == nil && !model.message.isEmpty && model.unread.count == 1)
    model.close()
    wait(0.35)
    print("PASS invalid handoff retains unread and panel")

    // Simulate delays for interaction checks. ClientTests runs the actual desktop separately.
    reel = MotionPreview()
    let request = completed("只在用户查看时出现")
    refresh([request])
    try replay(from: .compact, hold: 0.70)
    var attempts = 0
    var finish = false
    model.openThread = { key, _, update in
        precondition(key == request.id)
        attempts += 1
        update(.launching)
        while !finish && !Task.isCancelled { try? await Task.sleep(for: .milliseconds(20)) }
        if attempts == 1 { return .failed("Codex 启动超时") }
        guard !Task.isCancelled else { return .failed("已取消") }
        update(.sending)
        try? await Task.sleep(for: .milliseconds(260))
        return .sent
    }
    func waitForLaunch() {
        wait(0.25)
        precondition(model.notice == .handoff && model.phase == .launching && model.opening == request.id)
        precondition(!model.open && !window.isKeyWindow && !window.canBecomeKey && model.unread.count == 1)
    }
    sendPointer(window, x: window.frame.width - 62, from: attached.barHeight + 23)
    waitForLaunch()
    model.reduceMotion = true
    try capture("reduced")
    model.reduceMotion = false
    try capture("launch")
    print("PASS instant reduced-motion resizing and both launch indicator modes")
    model.visit(request)
    precondition(attempts == 1)
    for _ in 0..<18 {
        wait(0.05)
        try reel.append(view, delay: 0.05)
    }
    finish = true
    wait(0.30)
    precondition(model.phase == .failed("Codex 启动超时") && model.unread.count == 1)
    try capture("retry")
    try reel.append(view, delay: 1.05)
    finish = false
    sendPointer(window, x: window.frame.width - 77, from: attached.barHeight + 23)
    waitForLaunch()
    precondition(attempts == 2)
    for _ in 0..<16 {
        wait(0.05)
        try reel.append(view, delay: 0.05)
    }
    finish = true
    for _ in 0..<12 {
        wait(0.045)
        try reel.append(view, delay: 0.05)
    }
    precondition(model.unread.isEmpty && model.phase == .sent && !model.open)
    try reel.append(view, delay: 0.65)
    wait(1.10)
    precondition(model.stage == .compact)
    try replay(from: .peek, hold: 0.55)
    try reel.save("handoff")
    finish = false
    let again = completed("下一轮", request.id)
    refresh([again])
    wait(0.42)
    model.openResult(again)
    waitForLaunch()
    sendPointer(window, x: window.frame.width - 42, from: attached.barHeight + 23)
    wait(0.36)
    precondition(model.stage == .compact && model.opening == nil && model.unread[request.id] == again.date)
    precondition(attempts == 3)
    print("PASS private handoff, single flight, retry, cancellation and non-key return")

    let original = completed("首次结果")
    let second = completed("同时完成")
    refresh([original, second])
    model.openResult(original)
    precondition(model.notice == .results && model.opening == nil && !model.open)
    refresh([original])
    model.openThread = { _, _, _ in .failed("无法打开 Codex 会话") }
    model.openResult(original)
    wait(0.25)
    let replacement = completed("同一会话新一轮", original.id)
    refresh([replacement, second])
    model.retryHandoff()
    precondition(model.notice == .results && model.unread.count == 2 && model.opening == nil)
    refresh([replacement])
    model.openResult(original)
    precondition(model.notice == .results && !model.open)
    model.openThread = { _, _, _ in
        try? await Task.sleep(for: .milliseconds(180))
        return .sent
    }
    model.openResult(replacement)
    let concurrent = completed("启动期间完成")
    refresh([replacement, concurrent])
    model.clock = FocusClock(minutes: 15, deadline: Date())
    model.tick(at: Date())
    wait(0.35)
    precondition(model.notice == .handoff && model.unread.count == 1 && model.phase == .sent)
    model.cancelPeek()
    precondition(model.notice == .focus)
    model.cancelPeek()
    precondition(model.notice == .results && model.unread[concurrent.id] == concurrent.date)
    model.cancelPeek()
    refresh([replacement, concurrent])
    precondition(model.notice == nil && !model.open)
    print("PASS stale click and retry preserve newer results, deferred notices appear once")

    model.clock = FocusClock()
    let plan = completed("山顶观星 · 集合安排")
    let gear = completed("山顶观星 · 器材清单")
    let route = completed("山顶观星 · 步道路线")
    let extra = completed("城市书展排班")
    let linkOnly = OrbitSession(id: UUID(), title: "山顶观星 · 归档", project: "星空计划",
                                date: Date(), state: .completed, reply: nil)
    refresh([plan])
    let stale = model.unread
    refresh([plan, gear])
    model.snooze(stale)
    precondition(model.later.isEmpty && model.unread.count == 2)
    wait(0.45)
    sendPointer(window, x: window.frame.width - 81, from: attached.barHeight + 23)
    wait(0.05)
    precondition(model.notice == .snoozed && model.unread.isEmpty && model.later.count == 2)
    try capture("snoozed")
    sendPointer(window, x: window.frame.width - 81, from: attached.barHeight + 23)
    wait(0.20)
    precondition(model.notice == .results && model.unread.count == 2 && model.later.isEmpty && !window.isKeyWindow)
    sendPointer(window, x: window.frame.width - 81, from: attached.barHeight + 23)
    wait(0.20)
    precondition(model.notice == .snoozed && model.later.count == 2)
    sendPointer(window, x: 110, from: attached.barHeight + 23)
    try capture("later")
    precondition(model.open && model.onlyLater && model.filtered.count == 2)
    let firstLater = model.filtered[0]
    sendPointer(window, x: window.frame.width - 156, from: attached.barHeight + 114)
    try capture("reschedule")
    precondition(model.changingDelay == firstLater && model.reading == nil)
    let scheduledAt = Date()
    sendPointer(window, x: window.frame.width - 90, from: attached.barHeight + 114)
    wait(0.2)
    precondition(model.changingDelay == nil && model.later[firstLater.id]!.timeIntervalSince(scheduledAt) >= 3600)
    precondition(model.filtered.last == firstLater)
    model.remind(firstLater, minutes: 10)
    print("PASS native batch undo and reschedule from the sorted reminder list")
    let deadline = model.later.values.max()!
    model.close()
    wait(0.35)
    model.tick(at: model.later.values.min()!.addingTimeInterval(-1))
    precondition(model.unread.isEmpty)
    model.tick(at: deadline)
    precondition(model.notice == .results && model.unread.count == 2 && model.later.isEmpty)
    precondition(model.isDue(plan.id) && model.isDue(gear.id))
    try capture("due")
    model.cancelPeek()
    model.apply([plan, gear], since: baseline, at: deadline)
    precondition(model.notice == nil)
    print("PASS pointer snooze, manage, wake once and stale batch guard")

    model.apply([plan, linkOnly, gear, extra, route], since: baseline, at: deadline)
    model.show(.sessions)
    model.query = "山顶"
    model.onlyUnread = true
    model.preview(plan)
    precondition(!model.isDue(plan.id) && model.unreadReplies == [gear, route])
    try capture("queue")
    sendPointer(window, x: window.frame.width - 78, from: window.frame.height - 30)
    wait(0.25)
    precondition(model.reading == gear && model.unreadReplies == [route])
    let nextKey = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: .command, timestamp: 1,
                                   windowNumber: window.windowNumber, context: nil, characters: "]",
                                   charactersIgnoringModifiers: "]", isARepeat: false, keyCode: 30)!
    precondition(window.performKeyEquivalent(with: nextKey) && model.reading == route)
    model.readNext()
    precondition(model.reading == route && model.unread.count == 2 && model.opening == nil)
    wait(0.25)
    let previousKey = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: .command, timestamp: 1,
                                       windowNumber: window.windowNumber, context: nil, characters: "[",
                                       charactersIgnoringModifiers: "[", isARepeat: false, keyCode: 33)!
    let leftUnread = model.unread
    sendPointer(window, x: window.frame.width - 57, from: window.frame.height - 30)
    try capture("history")
    precondition(model.reading == gear && model.canReadPrevious && model.canReadForward)
    precondition(window.performKeyEquivalent(with: previousKey) && model.reading == plan && !model.canReadPrevious)
    precondition(window.performKeyEquivalent(with: nextKey) && model.reading == gear)
    wait(0.25)
    sendPointer(window, x: window.frame.width - 55, from: window.frame.height - 30)
    wait(0.25)
    precondition(model.reading == route && !model.canReadForward && model.unread == leftUnread)
    print("PASS click and keyboard reading history preserves filtered unread")
    sendPointer(window, x: 148, from: window.frame.height - 30)
    try capture("delays")
    precondition(model.changingDelay == route)
    escape()
    wait(0.2)
    precondition(model.changingDelay == nil && model.reading == route && model.later.isEmpty)
    sendPointer(window, x: 148, from: window.frame.height - 30)
    wait(0.20)
    let pickedAt = Date()
    sendPointer(window, x: window.frame.width - 170, from: window.frame.height - 30)
    wait(0.20)
    precondition(model.changingDelay == nil && (1800..<1810).contains(model.later[route.id]!.timeIntervalSince(pickedAt)))
    sendPointer(window, x: 67, from: window.frame.height - 30)
    wait(0.20)
    precondition(model.later.isEmpty)
    sendPointer(window, x: 67, from: window.frame.height - 30)
    wait(0.20)
    precondition(model.later[route.id] != nil)
    sendPointer(window, x: 67, from: window.frame.height - 30)
    wait(0.20)
    precondition(model.later.isEmpty)
    escape()
    precondition(model.filtered == [linkOnly] && model.query == "山顶")
    precondition(!model.canReadPrevious && !model.canReadForward)
    model.close()
    print("PASS filtered next reply by click and shortcut, skip links, cancel and return")

    let suite = "Orbit.tests." + UUID().uuidString
    let store = UserDefaults(suiteName: suite)!
    defer { store.removePersistentDomain(forName: suite) }
    let start = Date()
    let end = start.addingTimeInterval(600)
    let saved = OrbitModel(layout: attached, home: home, defaults: store)
    saved.apply([plan, gear], since: start)
    saved.remind(plan, minutes: 10, at: start)
    saved.remind(gear, minutes: 10, at: start)
    let domain = store.persistentDomain(forName: suite)!
    let payload = try PropertyListSerialization.propertyList(from: domain.values.first as! Data, format: nil)
    let fields = String(describing: payload) + domain.keys.joined()
    for value in [home.path, plan.id.uuidString, plan.title, plan.project, plan.reply!] {
        precondition(!fields.contains(value))
    }
    let restored = OrbitModel(layout: attached, home: home, defaults: store)
    restored.apply(nil, since: start)
    restored.apply([plan, gear], since: start, at: start)
    precondition(restored.later.count == 2 && restored.unread.isEmpty)
    let updated = completed("新一轮", gear.id)
    restored.apply([plan, updated], since: start)
    restored.remind(gear, minutes: 10)
    precondition(restored.later.count == 1 && restored.unread[gear.id] == updated.date && !restored.isDue(gear.id))
    restored.cancelPeek()
    restored.clock = FocusClock(minutes: 15, deadline: end)
    restored.tick(at: end)
    precondition(restored.notice == .focus)
    restored.cancelPeek()
    precondition(restored.unread.count == 2 && restored.notice == .results)
    print("PASS simultaneous focus and snooze deadlines deliver in order")
    let reopened = OrbitModel(layout: attached, home: home, defaults: store)
    reopened.apply([plan, updated], since: end, at: end)
    precondition(reopened.unread == [plan.id: plan.date, updated.id: updated.date] && reopened.notice == nil)
    precondition(reopened.isDue(plan.id) && !reopened.isDue(updated.id))
    reopened.preview(plan)
    precondition(reopened.unread == [updated.id: updated.date])
    reopened.acknowledge(updated)
    precondition(store.persistentDomain(forName: suite)?.isEmpty != false)
    reopened.remind(plan, minutes: 10, at: start)
    reopened.alertsEnabled = false
    reopened.tick(at: end)
    reopened.alertsEnabled = true
    reopened.apply([plan], since: end, at: end)
    precondition(reopened.notice == nil && reopened.unread.count == 1)
    print("PASS private reminder restore, newer round, read receipt and mute")

    reopened.apply([plan], since: end, at: end)
    reopened.present(.results)
    reopened.snooze(reopened.unread, at: end)
    precondition(reopened.later[plan.id] != nil)
    reopened.undoSnooze(at: end)
    precondition(reopened.isDue(plan.id) && reopened.later.isEmpty)
    let afterUndo = OrbitModel(layout: attached, home: home, defaults: store)
    afterUndo.apply([plan], since: end, at: end)
    precondition(afterUndo.isDue(plan.id) && afterUndo.notice == nil)

    let revisions = OrbitModel(layout: attached, home: home)
    let batch = [completed("第一条"), completed("第二条"), completed("第三条")]
    revisions.apply(batch, since: baseline)
    revisions.snooze(revisions.unread)
    revisions.remind(batch[2], minutes: 30)
    let changed = completed("替换旧条目", batch[0].id)
    revisions.apply([changed, batch[1], batch[2]], since: baseline)
    revisions.undoSnooze()
    precondition(revisions.unread == [changed.id: changed.date, batch[1].id: batch[1].date])
    precondition(revisions.later.count == 1 && revisions.later[batch[2].id] != nil)
    revisions.show(.sessions)
    revisions.preview(changed)
    revisions.readNext()
    revisions.readPrevious()
    precondition(revisions.reading == changed && revisions.canReadForward)
    let replacementReply = completed("前进位置有新一轮", batch[1].id)
    revisions.apply([replacementReply, changed], since: baseline)
    precondition(!revisions.canReadForward && revisions.unread[replacementReply.id] == replacementReply.date)
    revisions.readNext()
    precondition(revisions.reading == replacementReply && revisions.unread.isEmpty)
    print("PASS undo restores due receipts and skips changed replies, edited times and stale history")

    let inboxItems = [completed("山顶观星 · 拍摄时间"), completed("山顶观星 · 返程路线"),
                      completed("山顶观星 · 物资清单"), completed("周末书展 · 排班")]
    model.show(.sessions)
    refresh(inboxItems)
    wait(0.55)
    for row in 0..<2 {
        sendPointer(window, x: window.frame.width - 73, from: attached.barHeight + 114 + CGFloat(row * 54))
        wait(0.15)
    }
    precondition(model.favorites == Set(inboxItems.prefix(2).map(\.id)) && model.unread.count == 4)
    try capture("inbox")
    let unfiltered = model.visibleUnread
    sendPointer(window, x: window.frame.width - 175, from: attached.barHeight + 63)
    wait(0.20)
    precondition(model.onlyFavorites && model.filtered == Array(inboxItems.prefix(2)))
    model.markVisibleRead(unfiltered)
    precondition(model.unread == unfiltered && model.undoCount == 0)
    model.query = "山顶"
    try capture("favorites")
    sendPointer(window, x: window.frame.width - 67, from: attached.barHeight + 63)
    try capture("read-undo")
    precondition(model.undoCount == 2 && model.unread == [inboxItems[2].id: inboxItems[2].date,
                                                        inboxItems[3].id: inboxItems[3].date])
    sendPointer(window, x: window.frame.width - 80, from: attached.barHeight + 63)
    wait(0.15)
    precondition(model.undoCount == 0 && model.unread == unfiltered && model.query == "山顶")
    model.query = "返程"
    model.onlyUnread = true
    precondition(model.visibleUnread.count == 1)
    model.markVisibleRead(model.visibleUnread)
    precondition(model.filtered.isEmpty && model.unread.count == 3 && model.onlyUnread)
    model.undoRead()
    precondition(model.filtered == [inboxItems[1]] && model.unread == unfiltered)
    model.close()
    print("PASS native favorites, scoped mark read, stale click guard and undo")

    let scope = home.appendingPathComponent("inbox")
    let originalInbox = OrbitModel(layout: attached, home: scope, defaults: store)
    originalInbox.apply(inboxItems, since: baseline)
    originalInbox.toggleFavorite(inboxItems[0].id)
    originalInbox.remind(inboxItems[1], minutes: 10, at: start)
    originalInbox.remind(inboxItems[2], minutes: 30, at: start)
    originalInbox.tick(at: end)
    let metadata = store.persistentDomain(forName: suite)!
    var decoded = metadata.keys.joined()
    for data in metadata.values {
        decoded += String(describing: try PropertyListSerialization.propertyList(from: data as! Data, format: nil))
    }
    for value in [scope.path, inboxItems[0].title, inboxItems[0].project, inboxItems[0].reply!] + inboxItems.map({ $0.id.uuidString }) {
        precondition(!decoded.contains(value))
    }
    let nextLaunch = OrbitModel(layout: attached, home: scope, defaults: store)
    let otherHome = OrbitModel(layout: attached, home: scope.appendingPathComponent("other"), defaults: store)
    otherHome.apply(inboxItems, since: end, at: end)
    precondition(otherHome.unread.isEmpty && otherHome.favorites.isEmpty && otherHome.later.isEmpty)
    nextLaunch.apply(nil, since: end, at: end)
    nextLaunch.apply(inboxItems, since: end, at: end)
    precondition(nextLaunch.unread.count == 3 && nextLaunch.notice == nil && nextLaunch.favorites == [inboxItems[0].id])
    precondition(nextLaunch.isDue(inboxItems[1].id) && nextLaunch.later[inboxItems[2].id] != nil)
    nextLaunch.show(.sessions)
    nextLaunch.query = "山顶"
    nextLaunch.markVisibleRead(nextLaunch.visibleUnread)
    precondition(nextLaunch.unread == [inboxItems[3].id: inboxItems[3].date] && nextLaunch.undoCount == 2)
    let newRound = OrbitSession(id: inboxItems[0].id, title: "新一轮", project: "星空计划",
                                date: end.addingTimeInterval(1), state: .completed, reply: "新的结果")
    let revised = [newRound] + inboxItems.dropFirst()
    nextLaunch.apply(revised, since: end, at: newRound.date)
    precondition(nextLaunch.undoCount == 1 && nextLaunch.favorites == [newRound.id])
    nextLaunch.undoRead()
    precondition(nextLaunch.unread[newRound.id] == newRound.date && nextLaunch.isDue(inboxItems[1].id))
    let verified = OrbitModel(layout: attached, home: scope, defaults: store)
    verified.apply(revised, since: newRound.date, at: newRound.date)
    precondition(verified.unread == nextLaunch.unread && verified.later == nextLaunch.later && verified.notice == nil)
    verified.toggleFavorite(newRound.id)
    verified.show(.sessions)
    verified.markVisibleRead(verified.visibleUnread)
    verified.dismissReadUndo()
    let cleared = OrbitModel(layout: attached, home: scope, defaults: store)
    cleared.apply(revised, since: newRound.date, at: newRound.date)
    precondition(cleared.unread.isEmpty && cleared.favorites.isEmpty && cleared.later.count == 1)
    print("PASS private inbox restore, directory isolation, due receipts and new round protection")
}

// App-local events exercise the SwiftUI button and its competing drag gesture.
@MainActor
func sendPointer(_ window: NSWindow, x: CGFloat, from: CGFloat, to: CGFloat? = nil) {
    let types: [NSEvent.EventType] = to == nil ? [.leftMouseDown, .leftMouseUp]
        : [.leftMouseDown, .leftMouseDragged, .leftMouseDragged, .leftMouseUp]
    for (i, type) in types.enumerated() {
        let y = from + ((to ?? from) - from) * CGFloat(i) / CGFloat(types.count - 1)
        let event = NSEvent.mouseEvent(with: type, location: CGPoint(x: x, y: window.frame.height - y),
                                       modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime + Double(i) * 0.02,
                                       windowNumber: window.windowNumber, context: nil,
                                       eventNumber: i + 1, clickCount: 1, pressure: type == .leftMouseUp ? 0 : 1)!
        NSApp.postEvent(event, atStart: false)
    }
    while let event = NSApp.nextEvent(matching: [.leftMouseDown, .leftMouseDragged, .leftMouseUp],
                                      until: .distantPast, inMode: .default, dequeue: true) {
        if event.window == window { window.sendEvent(event) }
    }
}
