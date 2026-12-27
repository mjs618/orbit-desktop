import AppKit
import CoreServices
import ApplicationServices

@MainActor
func runClientTests(_ layout: IslandLayout, root: URL, app: URL) throws {
    precondition(ThreadLink.trusted(app) && !ThreadLink.trusted(root))
    precondition(LSRegisterURL(app as CFURL, true) == noErr)
    let id = try String(contentsOf: root.appendingPathComponent("session.id"), encoding: .ascii)
    let home = root.appendingPathComponent("codex")
    let controller = IslandController()
    controller.install(layout: layout, home: home)
    let model = controller.model!
    let panel = controller.panel!
    defer { panel.orderOut(nil) }
    let items = try SessionReader(home: home).read()
    precondition(items.count == 1 && items[0].id.uuidString.lowercased() == id)
    let item = items[0]
    precondition(item.title == "Orbit Fixture" && item.reply == "ORBIT_LOCAL_SESSION_730")
    precondition(ThreadLink.url(for: item.id)?.absoluteString == "codex://threads/" + id)
    model.apply(items, since: .distantPast)
    precondition(model.unread.count == 1)
    model.show(.sessions)
    RunLoop.main.run(until: Date().addingTimeInterval(0.6))
    print("PASS Orbit located the completed Codex session and built its exact link")
    model.visit(item)
    let end = Date().addingTimeInterval(45)
    while model.opening != nil && Date() < end { RunLoop.main.run(until: Date().addingTimeInterval(0.1)) }
    precondition(model.opening == nil && model.unread.isEmpty && !model.open, "Official desktop dispatch failed")
    let clients = NSRunningApplication.runningApplications(withBundleIdentifier: ThreadLink.bundleID)
    guard let client = clients.first(where: { $0.bundleURL?.standardizedFileURL == app.standardizedFileURL })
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
