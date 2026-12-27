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
    func capture(_ name: String) throws {
        RunLoop.main.run(until: Date().addingTimeInterval(0.4))
        let view = window.contentView!
        view.layoutSubtreeIfNeeded()
        view.displayIfNeeded()
        let rect = view.bounds
        precondition(abs(rect.width - model.layout.rect(open: model.open).width) < 2)
        guard let rep = view.bitmapImageRepForCachingDisplay(in: rect) else { throw CocoaError(.coderInvalidValue) }
        view.cacheDisplay(in: rect, to: rep)
        guard let png = rep.representation(using: .png, properties: [:]) else { throw CocoaError(.fileWriteUnknown) }
        try png.write(to: URL(fileURLWithPath: "build/preview-\(name).png"))
    }

    try capture("compact")
    model.show()
    try capture("sessions")
    model.query = "星空 器材"
    precondition(model.filtered.map(\.id) == [items[1].id])
    model.preview(first)
    precondition(model.unread[id] == nil && model.reading == first)
    try capture("reply")
    model.apply(nil, since: now.addingTimeInterval(-300))
    model.apply(items, since: now.addingTimeInterval(-300))
    precondition(model.unread[id] == nil && model.unread.count == 1)
    let newer = record("新的一轮", "星空计划", 0, .completed, id)
    model.apply([newer], since: now.addingTimeInterval(-300))
    model.acknowledge(first)
    precondition(model.reading == first && model.unread[id] == newer.date)
    model.escape()
    precondition(model.open && model.reading == nil && !model.query.isEmpty)
    model.escape()
    precondition(model.open && model.query.isEmpty)
    model.show(.focus)
    model.clock = FocusClock(minutes: 25, paused: 1122)
    try capture("focus")
    model.escape()
    precondition(!model.open && model.reading == nil)
    model.layout = floating
    window.setFrame(floating.rect(open: false), display: true)
    try capture("floating")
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
    print("PASS real NSPanel, synthetic notched and floating layouts, filtering and new-round receipts")
}
