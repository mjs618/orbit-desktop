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
        let rect = view.bounds
        let target = model.layout.rect(model.stage)
        precondition(abs(rect.width - target.width) < 2 && abs(rect.height - target.height) < 2)
        precondition(abs(window.frame.maxY - target.maxY) < 2)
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
    let reel = MotionPreview()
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
