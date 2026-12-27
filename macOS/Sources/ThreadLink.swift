import Foundation
#if os(macOS)
import AppKit
import Security
#endif

enum ThreadLink {
    static func url(for id: UUID) -> URL? {
        guard id.uuidString != "00000000-0000-0000-0000-000000000000" else { return nil }
        return URL(string: "codex://threads/" + id.uuidString.lowercased())
    }

    #if os(macOS)
    static let bundleID = "com.openai.codex"

    // A different app can register the same scheme. Check the signed recipient first.
    static func trusted(_ app: URL, pid: pid_t? = nil) -> Bool {
        let flags = SecCSFlags(rawValue: 0)
        let rule = #"identifier "com.openai.codex" and anchor apple generic and certificate leaf[subject.OU] = "2DC432GLL2""#
        var requirement: SecRequirement?
        guard SecRequirementCreateWithString(rule as CFString, flags, &requirement) == errSecSuccess,
              let requirement else { return false }
        if let pid {
            // Verify the live recipient for every warm handoff without rescanning the whole app.
            let attributes = [kSecGuestAttributePid as String: NSNumber(value: pid)] as CFDictionary
            var guest: SecCode?
            guard SecCodeCopyGuestWithAttributes(nil, attributes, flags, &guest) == errSecSuccess,
                  let guest else { return false }
            return SecCodeCheckValidity(guest, flags, requirement) == errSecSuccess
        }
        var code: SecStaticCode?
        guard SecStaticCodeCreateWithPath(app as CFURL, flags, &code) == errSecSuccess,
              let code else { return false }
        return SecStaticCodeCheckValidity(code, flags, requirement) == errSecSuccess
    }

    enum Phase: Equatable {
        case checking, launching, sending, sent, failed(String)

        var title: String {
            switch self {
            case .checking: return "正在验证 Codex"
            case .launching: return "正在启动 Codex"
            case .sending: return "正在打开会话"
            case .sent: return "已发送到 Codex"
            case .failed(let reason): return reason
            }
        }
    }

    @MainActor
    static func open(_ id: UUID, home: URL, progress: (Phase) -> Void) async -> Phase {
        guard let url = url(for: id) else { return .failed("会话链接无效") }
        let workspace = NSWorkspace.shared
        let running = NSRunningApplication.runningApplications(withBundleIdentifier: bundleID)
            .first { !$0.isTerminated }
        // A freshly copied app may not be indexed by Launch Services yet.
        let installed = FileManager.default.urls(for: .applicationDirectory, in: [.userDomainMask, .localDomainMask])
            .map { $0.appendingPathComponent("Codex.app") }
            .filter { FileManager.default.fileExists(atPath: $0.path) }
        let candidates = running.map { [$0.bundleURL].compactMap { $0 } }
            ?? (workspace.urlsForApplications(withBundleIdentifier: bundleID) + installed)
        guard !candidates.isEmpty else { return .failed("没有找到 Codex") }
        let pid = running?.processIdentifier
        let app = await Task.detached(priority: .userInitiated) {
            var seen = Set<String>()
            return candidates.first { seen.insert($0.resolvingSymlinksInPath().path).inserted && trusted($0, pid: pid) }
        }.value
        guard let app else { return .failed("无法验证 Codex 签名") }

        do {
            try Task.checkCancellation()
            let client: NSRunningApplication
            if let running {
                client = running
            } else {
                // Launch first. Never send a thread URL with the initial launch event.
                progress(.launching)
                let launch = NSWorkspace.OpenConfiguration()
                launch.environment = ["CODEX_HOME": home.path]
                launch.activates = false
                client = try await workspace.openApplication(at: app, configuration: launch)
            }
            let deadline = ContinuousClock.now + .seconds(30)
            while !client.isFinishedLaunching && !client.isTerminated {
                guard ContinuousClock.now < deadline else { return .failed("Codex 启动超时") }
                try await Task.sleep(for: .milliseconds(100))
            }
            let path = app.resolvingSymlinksInPath().path
            guard client.bundleIdentifier == bundleID, !client.isTerminated,
                  client.bundleURL?.resolvingSymlinksInPath().path == path else {
                return .failed("Codex 启动未完成")
            }
            try Task.checkCancellation()
            progress(.sending)
            let options = NSWorkspace.OpenConfiguration()
            options.activates = true
            let target = try await workspace.open([url], withApplicationAt: app, configuration: options)
            guard target.processIdentifier == client.processIdentifier, !client.isTerminated,
                  target.bundleIdentifier == bundleID, !target.isTerminated else {
                return .failed("Codex 进程已切换")
            }
            return .sent
        } catch {
            #if ORBIT_TESTS
            print("INFO desktop launch error \((error as NSError).code)")
            #endif
            return .failed("无法打开 Codex 会话")
        }
    }
    #endif
}
