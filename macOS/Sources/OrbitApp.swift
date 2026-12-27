import AppKit
import SwiftUI
import QuartzCore

final class IslandPanel: NSPanel {
    weak var model: OrbitModel?
    override var canBecomeKey: Bool { model?.open == true }
    override var canBecomeMain: Bool { false }
    override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect { frameRect }
    override func cancelOperation(_ sender: Any?) { model?.escape() }

    override func sendEvent(_ event: NSEvent) {
        if event.type == .keyDown, event.keyCode == 53, model?.open == true,
           event.modifierFlags.intersection([.command, .option, .control, .shift]).isEmpty,
           (firstResponder as? NSTextInputClient)?.hasMarkedText() != true {
            model?.escape()
            return
        }
        super.sendEvent(event)
    }

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        if event.modifierFlags.intersection([.command, .option, .control, .shift]) == .command,
           let model, model.open, let key = event.charactersIgnoringModifiers {
            if model.reading != nil && !event.isARepeat {
                if key == "[" { model.readPrevious(); return true }
                if key == "]" { model.readNext(); return true }
            }
            if let number = Int(key), (1...3).contains(number) {
                model.show(SectionTab.allCases[number - 1])
                return true
            }
        }
        if event.modifierFlags.intersection(.deviceIndependentFlagsMask) == .command,
           let key = event.charactersIgnoringModifiers?.lowercased(),
           let command = ["c": "copy:", "v": "paste:", "a": "selectAll:", "x": "cut:", "z": "undo:"][key],
           NSApp.sendAction(NSSelectorFromString(command), to: nil, from: self) { return true }
        return super.performKeyEquivalent(with: event)
    }
}

final class IslandHost: NSHostingView<IslandView> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

@MainActor
final class IslandController: NSObject, NSApplicationDelegate {
    private(set) var panel: IslandPanel!
    private(set) var model: OrbitModel!
    private var status: NSStatusItem!
    private var monitor: Any?
    private var localMonitor: Any?
    private var timer: Timer?
    private var animator: Timer?
    private var nextRead = Date.distantPast
    private var lastRead = Date.distantPast
    private var watch: SessionWatch?
    private var floating = false

    static func layout(floating: Bool) -> IslandLayout? {
        let screens = NSScreen.screens
        let camera = screens.first { $0.safeAreaInsets.top > 0 }
        guard let display = camera ?? screens.first else { return nil }
        return IslandLayout(display, floating: floating)
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        guard let layout = Self.layout(floating: false) else {
            fputs("Orbit requires a graphical macOS session.\n", stderr)
            exit(1)
        }
        let configured = ProcessInfo.processInfo.environment["CODEX_HOME"] ?? ""
        let home = configured.isEmpty ? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".codex")
            : URL(fileURLWithPath: (configured as NSString).expandingTildeInPath, isDirectory: true)
        install(layout: layout, home: home, defaults: .standard)
        model.hoverEnabled = !UserDefaults.standard.bool(forKey: "disableHover")
        model.alertsEnabled = !UserDefaults.standard.bool(forKey: "disableNotices")
        installMenu()
        panel.orderFrontRegardless()
        if CommandLine.arguments.contains("--smoke-test") {
            model.show(.focus)
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { [self] in
                precondition(panel.isVisible && panel.frame.width > 300 && panel.contentView != nil)
                model.close()
                print("PASS signed app launch, menu and native panel")
                NSApp.terminate(nil)
            }
            return
        }
        monitor = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] _ in
            self?.outsideClick()
        }
        localMonitor = NSEvent.addLocalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] event in
            if let self, event.window != self.panel { self.outsideClick() }
            return event
        }
        NotificationCenter.default.addObserver(self, selector: #selector(reposition),
            name: NSApplication.didChangeScreenParametersNotification, object: nil)
        NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(wake),
            name: NSWorkspace.didWakeNotification, object: nil)
        NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(reposition),
            name: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification, object: nil)
        startMonitoring(home: home)
    }

    func startMonitoring(home: URL) {
        watch = SessionWatch(home: home) { [weak self] in
            guard let self, !self.model.hidden else { return }
            self.nextRead = min(self.nextRead, self.lastRead.addingTimeInterval(2))
        }
        pulse()
        let beat = Timer(timeInterval: 1, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.pulse() }
        }
        beat.tolerance = 0.15
        RunLoop.main.add(beat, forMode: .common)
        timer = beat
    }

    func install(layout: IslandLayout, home: URL, defaults: UserDefaults? = nil) {
        model = OrbitModel(layout: layout, home: home, defaults: defaults)
        panel = IslandPanel(contentRect: layout.rect(.compact), styleMask: [.borderless, .nonactivatingPanel],
                            backing: .buffered, defer: false)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.isReleasedWhenClosed = false
        panel.hidesOnDeactivate = false
        panel.isMovable = false
        panel.level = NSWindow.Level(rawValue: NSWindow.Level.statusBar.rawValue + 1)
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        let host = IslandHost(rootView: IslandView(model: model, shelf: model.shelf))
        host.sizingOptions = []
        panel.contentView = host
        panel.model = model
        model.resize = { [weak self] in self?.changeStage() }
        resize(animated: false)
    }

    func outsideClick() {
        if !model.open { model.cancelPeek() }
        else if !model.pinned && !model.shelf.isChoosing { model.close() }
    }

    private func pulse() {
        let now = Date()
        model.tick(at: now)
        if !model.hidden && !model.refreshing && now >= nextRead {
            lastRead = now
            model.refresh()
            nextRead = now.addingTimeInterval(model.open && model.tab == .sessions ? 12 : 30)
        }
    }

    private func changeStage() {
        resize(animated: !model.hidden && !model.reduceMotion)
        if model.open {
            panel.makeKeyAndOrderFront(nil)
            if model.tab == .sessions { nextRead = .distantPast }
        } else if panel.isKeyWindow {
            panel.makeFirstResponder(nil)
            panel.orderOut(nil)
            if !model.hidden { panel.orderFrontRegardless() }
        }
    }

    func resize(animated: Bool) {
        animator?.invalidate()
        animator = nil
        let move = IslandMotion(from: panel.frame, to: model.layout.rect(model.stage))
        guard animated, move.from != move.to else {
            panel.setFrame(move.to, display: true)
            if !model.open { model.clearDetail() }
            return
        }
        // Start the next motion from the currently displayed frame, even mid-reversal.
        let start = CACurrentMediaTime()
        let ticker = Timer(timeInterval: 1 / 60, repeats: true) { [weak self] tick in
            MainActor.assumeIsolated {
                guard let self, self.animator === tick else { tick.invalidate(); return }
                let elapsed = CACurrentMediaTime() - start
                let next = move.frame(at: elapsed)
                if next != self.panel.frame { self.panel.setFrame(next, display: true) }
                if elapsed >= move.duration {
                    tick.invalidate()
                    self.animator = nil
                    if !self.model.open { self.model.clearDetail() }
                }
            }
        }
        animator = ticker
        RunLoop.main.add(ticker, forMode: .common)
    }

    func relocate(_ layout: IslandLayout) {
        model.cancelPeek()
        model.layout = layout
        resize(animated: false)
    }

    @objc private func reposition() {
        model.reduceMotion = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        guard let layout = Self.layout(floating: floating) else { return }
        relocate(layout)
    }

    @objc private func wake() {
        reposition()
        nextRead = .distantPast
        pulse()
    }

    private func installMenu() {
        status = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        status.button?.image = NSImage(systemSymbolName: "circle.hexagongrid.circle", accessibilityDescription: "Orbit")
            ?? NSImage(systemSymbolName: "sparkles", accessibilityDescription: "Orbit")
        status.button?.toolTip = "Orbit"
        let menu = NSMenu()
        func add(_ label: String, _ selector: Selector) {
            let item = NSMenuItem(title: label, action: selector, keyEquivalent: "")
            item.target = self
            menu.addItem(item)
        }
        add("打开 Orbit", #selector(reveal))
        add("隐藏灵动岛", #selector(toggleHidden(_:)))
        add("使用浮动胶囊", #selector(toggleFloating(_:)))
        add("悬停速览", #selector(toggleHover(_:)))
        menu.items.last?.state = model.hoverEnabled ? .on : .off
        add("灵动岛提醒", #selector(toggleNotices(_:)))
        menu.items.last?.state = model.alertsEnabled ? .on : .off
        add("试播提醒", #selector(sampleNotice))
        menu.addItem(.separator())
        add("退出 Orbit", #selector(quit))
        status.menu = menu
    }

    @objc private func reveal() {
        model.hidden = false
        status.menu?.item(at: 1)?.title = "隐藏灵动岛"
        panel.orderFrontRegardless()
        model.show()
        panel.makeKeyAndOrderFront(nil)
        nextRead = .distantPast
    }

    @objc private func toggleHidden(_ item: NSMenuItem) {
        model.hidden.toggle()
        item.title = model.hidden ? "显示灵动岛" : "隐藏灵动岛"
        if model.hidden { model.close(); panel.orderOut(nil) }
        else { panel.orderFrontRegardless(); nextRead = .distantPast }
    }

    @objc private func toggleFloating(_ item: NSMenuItem) {
        floating.toggle()
        item.state = floating ? .on : .off
        reposition()
    }

    @objc private func toggleHover(_ item: NSMenuItem) {
        model.hoverEnabled.toggle()
        UserDefaults.standard.set(!model.hoverEnabled, forKey: "disableHover")
        item.state = model.hoverEnabled ? .on : .off
        model.cancelPeek()
    }

    @objc private func toggleNotices(_ item: NSMenuItem) {
        model.alertsEnabled.toggle()
        UserDefaults.standard.set(!model.alertsEnabled, forKey: "disableNotices")
        item.state = model.alertsEnabled ? .on : .off
    }

    @objc private func sampleNotice() {
        model.hidden = false
        status.menu?.item(at: 1)?.title = "隐藏灵动岛"
        model.close()
        panel.orderFrontRegardless()
        model.present(.sample)
    }

    @objc private func quit() { NSApp.terminate(nil) }

    func applicationWillTerminate(_ notification: Notification) {
        watch = nil
        timer?.invalidate()
        animator?.invalidate()
        if let monitor { NSEvent.removeMonitor(monitor) }
        if let localMonitor { NSEvent.removeMonitor(localMonitor) }
        NotificationCenter.default.removeObserver(self)
        NSWorkspace.shared.notificationCenter.removeObserver(self)
    }
}

#if !ORBIT_TESTS
@main
enum OrbitApplication {
    @MainActor static func main() {
        let app = NSApplication.shared
        let delegate = IslandController()
        app.setActivationPolicy(.accessory)
        app.delegate = delegate
        withExtendedLifetime(delegate) { app.run() }
    }
}
#endif
