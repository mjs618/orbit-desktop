import AppKit

@main
struct Checks {
    @MainActor static func main() throws {
        setbuf(stdout, nil)
        if CommandLine.arguments.contains("--sessions") {
            try runSessionTests()
            print("PASS isolated session files")
            return
        }
        let _ = NSApplication.shared
        let screen = CGRect(x: 0, y: 0, width: 1512, height: 982)
        let layout = IslandLayout(frame: screen, visible: screen, top: 32,
                                  left: CGRect(x: 0, y: 950, width: 660, height: 32),
                                  right: CGRect(x: 852, y: 950, width: 660, height: 32))
        precondition(layout.attached && layout.gap >= 192)
        for open in [false, true] {
            let rect = layout.rect(open: open)
            precondition(rect.midX == screen.midX && rect.maxY == screen.maxY && screen.contains(rect))
        }
        let other = CGRect(x: -1280, y: 220, width: 1280, height: 720)
        let island = IslandLayout(frame: other, visible: other.insetBy(dx: 0, dy: 24), top: 0, left: nil, right: nil)
        precondition(!island.attached && island.rect(open: false).maxY == other.maxY - 30)
        precondition(other.contains(island.rect(open: true)) && island.rect(open: true).midX == other.midX)
        print("PASS camera clearance and external screen")
        try runShelfTests()
        print("PASS file staging and isolated pasteboard")
        try runIslandTests(layout, island)
    }
}
