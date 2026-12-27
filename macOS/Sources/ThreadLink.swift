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
    static func trusted(_ app: URL) -> Bool {
        let flags = SecCSFlags(rawValue: 0)
        let rule = #"identifier "com.openai.codex" and anchor apple generic and certificate leaf[subject.OU] = "2DC432GLL2""#
        var code: SecStaticCode?
        var requirement: SecRequirement?
        guard SecStaticCodeCreateWithPath(app as CFURL, flags, &code) == errSecSuccess, let code,
              SecRequirementCreateWithString(rule as CFString, flags, &requirement) == errSecSuccess,
              let requirement else { return false }
        return SecStaticCodeCheckValidity(code, flags, requirement) == errSecSuccess
    }

    @MainActor
    static func open(_ id: UUID, home: URL) async -> Bool {
        let workspace = NSWorkspace.shared
        guard let url = url(for: id),
              let app = workspace.urlForApplication(withBundleIdentifier: bundleID) else { return false }
        let verified = await Task.detached(priority: .userInitiated) { trusted(app) }.value
        guard verified else { return false }
        let options = NSWorkspace.OpenConfiguration()
        options.activates = true
        options.environment = ["CODEX_HOME": home.path]
        do {
            let target = try await workspace.open([url], withApplicationAt: app, configuration: options)
            return target.bundleIdentifier == bundleID && !target.isTerminated
        } catch {
            return false
        }
    }
    #endif
}
