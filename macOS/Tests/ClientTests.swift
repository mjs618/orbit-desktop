import AppKit
import Combine
import CoreServices
import ApplicationServices

@MainActor
func runClientTests(_ layout: IslandLayout, root: URL, app: URL) throws {
    precondition(!ThreadLink.trusted(root) && !ThreadLink.trusted(app, pid: getpid()))
    print("PASS reject unsigned folder and unrelated live process")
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
    precondition(UUID(uuidString: id) != nil, "Incomplete CLI receipt")
    var items = [OrbitSession]()
    let reader = SessionReader(home: home)
    precondition(until(5) {
        items = (try? reader.read()) ?? []
        return items.count == 1 && items[0].id.uuidString.lowercased() == id
    }, "Resolved session and CLI receipt must agree")
    let item = items[0]
    precondition(item.title == "Orbit Fixture" && item.reply == "ORBIT_LOCAL_SESSION_730")
    precondition(ThreadLink.url(for: item.id)?.absoluteString == "codex://threads/" + id)
    precondition(model.unread.count == 1 && model.unread[item.id] == item.date && model.notice == .results)
    RunLoop.main.run(until: Date().addingTimeInterval(0.5))
    precondition(panel.isVisible && panel.frame == layout.rect(.peek))
    print("PASS visible non-key island after real CLI completion in \(Int(appeared.timeIntervalSince(item.date) * 1000)) ms")
    print("PASS Orbit located the completed Codex session and built its exact link")
    func clients() -> [NSRunningApplication] {
        NSRunningApplication.runningApplications(withBundleIdentifier: ThreadLink.bundleID).filter { !$0.isTerminated }
    }
    let expected = app.resolvingSymlinksInPath().path
    let registered = NSWorkspace.shared.urlForApplication(withBundleIdentifier: ThreadLink.bundleID)
    print("INFO registered \(registered != nil), selected isolated copy \(registered?.resolvingSymlinksInPath().path == expected)")
    precondition(clients().isEmpty && !panel.isKeyWindow && model.notice == .results)
    print("PASS no Codex process before native notice click")
    var phases = [ThreadLink.Phase]()
    let observation = model.$phase.removeDuplicates().sink { phase in
        precondition(!panel.isKeyWindow && !model.open)
        if phase == .sending {
            precondition(clients().count == 1 && clients().first?.isFinishedLaunching == true)
            precondition(model.unread[item.id] == item.date)
        }
        phases.append(phase)
    }
    let start = ProcessInfo.processInfo.systemUptime
    sendPointer(panel, x: panel.frame.width - 62, from: layout.barHeight + 23)
    precondition(until(2) { model.opening == item.id || model.notice == .handoff },
                 "Notice click missed its target")
    precondition(until(120) { model.opening == nil }, "Cold start timed out")
    observation.cancel()
    print("INFO desktop stages \(phases.map(\.title))")
    precondition(phases == [.checking, .launching, .sending, .sent], "Expected cold launch before one dispatch")
    precondition(model.opening == nil && model.unread.isEmpty && !model.open, "Official desktop dispatch failed")
    guard clients().count == 1, let client = clients().first,
          client.bundleURL?.resolvingSymlinksInPath().path == expected, client.isFinishedLaunching
        else { throw CocoaError(.executableNotLoadable) }
    defer { client.terminate() }
    print("PASS cold handoff to the signed desktop in \(Int((ProcessInfo.processInfo.systemUptime - start) * 1000)) ms")
    defer {
        precondition(until(3) { model.stage == .compact })
        model.show(.sessions)
        let warmStart = ProcessInfo.processInfo.systemUptime
        model.visit(item)
        precondition(until(90) { model.opening == nil } && !model.open && model.message.isEmpty)
        precondition(model.phase == .sent)
        print("INFO warm dispatch in \(Int((ProcessInfo.processInfo.systemUptime - warmStart) * 1000)) ms")
        precondition(!client.isTerminated && clients().map(\.processIdentifier) == [client.processIdentifier])
        print("PASS native session handoff to the verified running OpenAI desktop process")
    }
    // Never request extra permissions on the runner. Only test a positive text match.
    guard AXIsProcessTrusted() else {
        print("INFO desktop view unconfirmed: accessibility unavailable")
        return
    }
    let target = AXUIElementCreateApplication(client.processIdentifier)
    var signInVisible = false
    func hasReply(_ node: AXUIElement, _ remaining: Int) -> Bool {
        guard remaining > 0 else { return false }
        var value: CFTypeRef?
        for attribute in [kAXValueAttribute, kAXTitleAttribute] {
            if AXUIElementCopyAttributeValue(node, attribute as CFString, &value) == .success,
               let text = value as? String {
                if text.contains("ORBIT_LOCAL_SESSION_730") { return true }
                if text.localizedCaseInsensitiveContains("sign in") ||
                   text.localizedCaseInsensitiveContains("log in") { signInVisible = true }
            }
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
    if signInVisible { print("INFO desktop offers sign-in on the clean runner") }
    print("INFO desktop reply unconfirmed in clean account")
}
