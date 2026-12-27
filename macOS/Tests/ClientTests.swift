import AppKit
import CoreServices
import ApplicationServices

@MainActor
func runClientTests(_ layout: IslandLayout, root: URL, app: URL) throws {
    precondition(ThreadLink.trusted(app) && !ThreadLink.trusted(root))
    precondition(LSRegisterURL(app as CFURL, true) == noErr)
    let home = root.appendingPathComponent("codex")
    func until(_ seconds: Double, _ done: () -> Bool) -> Bool {
        let end = Date().addingTimeInterval(seconds)
        while !done() && Date() < end { RunLoop.main.run(until: Date().addingTimeInterval(0.05)) }
        return done()
    }
    let folder = home.appendingPathComponent("sessions")
    precondition(until(20) { FileManager.default.fileExists(atPath: folder.path) }, "No CLI fixture directory")
    let controller = IslandController()
    controller.install(layout: layout, home: home)
    let model = controller.model!
    let panel = controller.panel!
    defer {
        controller.applicationWillTerminate(Notification(name: NSApplication.willTerminateNotification))
        panel.orderOut(nil)
    }
    panel.orderFrontRegardless()
    controller.startMonitoring(home: home)
    try Data().write(to: root.appendingPathComponent("watch.active"))
    if !until(50, { model.notice == .results }) {
        print("INFO session count \(model.sessions.count), completed \(model.sessions.filter { $0.state == .completed }.count), unread \(model.unread.count), reading \(model.refreshing), missing \(model.missing)")
        throw CocoaError(.fileReadUnknown)
    }
    let appeared = Date()
    model.hover(true)
    precondition(model.stage == .peek && !panel.isKeyWindow && !panel.canBecomeKey)
    let receipt = root.appendingPathComponent("session.id")
    precondition(until(35) { FileManager.default.fileExists(atPath: receipt.path) }, "No verified CLI receipt")
    let id = try String(contentsOf: receipt, encoding: .ascii)
    let items = try SessionReader(home: home).read()
    precondition(items.count == 1 && items[0].id.uuidString.lowercased() == id)
    let item = items[0]
    precondition(item.title == "Orbit Fixture" && item.reply == "ORBIT_LOCAL_SESSION_730")
    precondition(ThreadLink.url(for: item.id)?.absoluteString == "codex://threads/" + id)
    precondition(model.unread.count == 1 && model.unread[item.id] == item.date && model.notice == .results)
    RunLoop.main.run(until: Date().addingTimeInterval(0.5))
    precondition(panel.isVisible && panel.frame == layout.rect(.peek))
    print("PASS visible non-key island after real CLI completion in \(Int(appeared.timeIntervalSince(item.date) * 1000)) ms")
    print("PASS Orbit located the completed Codex session and built its exact link")
    // A normal user already has the client open. Start it in the same isolated home.
    let configuration = NSWorkspace.OpenConfiguration()
    configuration.environment = ["CODEX_HOME": home.path]
    var started: NSRunningApplication?
    var failed = false
    NSWorkspace.shared.openApplication(at: app, configuration: configuration) { process, error in
        if let error { print("INFO app start error \((error as NSError).code)") }
        started = process
        failed = error != nil
    }
    precondition(until(75) { failed || started?.isFinishedLaunching == true }, "Desktop did not finish launching")
    precondition(!failed && started?.bundleIdentifier == ThreadLink.bundleID, "Unable to start the verified desktop")
    print("PASS verified OpenAI desktop launched with the isolated session home")
    panel.orderFrontRegardless()
    precondition(model.notice == .results && !panel.isKeyWindow, "Notice interrupted during startup")
    sendPointer(panel, x: panel.frame.width - 62, from: layout.barHeight + 23)
    precondition(until(2) { model.opening == item.id || !model.message.isEmpty || model.unread.isEmpty },
                 "Notice click missed its target")
    let end = Date().addingTimeInterval(45)
    while model.opening != nil && Date() < end { RunLoop.main.run(until: Date().addingTimeInterval(0.1)) }
    print("INFO handoff pending \(model.opening != nil), unread \(model.unread.count), open \(model.open), feedback \(!model.message.isEmpty)")
    precondition(model.opening == nil && model.unread.isEmpty && !model.open, "Official desktop dispatch failed")
    let clients = NSRunningApplication.runningApplications(withBundleIdentifier: ThreadLink.bundleID)
    guard let client = clients.first(where: { $0.processIdentifier == started?.processIdentifier })
        else { throw CocoaError(.executableNotLoadable) }
    defer { client.terminate() }
    print("PASS native session handoff to the verified running OpenAI desktop process")
    // Never request extra permissions on the runner. Only test a positive text match.
    guard AXIsProcessTrusted() else {
        print("INFO desktop view unconfirmed: accessibility unavailable")
        return
    }
    let target = AXUIElementCreateApplication(client.processIdentifier)
    func hasReply(_ node: AXUIElement, _ remaining: Int) -> Bool {
        guard remaining > 0 else { return false }
        var value: CFTypeRef?
        for attribute in [kAXValueAttribute, kAXTitleAttribute] {
            if AXUIElementCopyAttributeValue(node, attribute as CFString, &value) == .success,
               let text = value as? String, text.contains("ORBIT_LOCAL_SESSION_730") { return true }
        }
        guard AXUIElementCopyAttributeValue(node, kAXChildrenAttribute as CFString, &value) == .success,
              let children = value as? [AXUIElement] else { return false }
        return children.contains { hasReply($0, remaining - 1) }
    }
    for _ in 0..<12 {
        RunLoop.main.run(until: Date().addingTimeInterval(1))
        if hasReply(target, 32) {
            print("PASS desktop view contains the exact isolated reply")
            return
        }
    }
    print("INFO desktop reply unconfirmed in clean account")
}
