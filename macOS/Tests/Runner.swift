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
        for stage in IslandStage.allCases {
            let rect = layout.rect(stage)
            precondition(rect.midX == screen.midX && rect.maxY == screen.maxY && screen.contains(rect))
        }
        let other = CGRect(x: -1280, y: 220, width: 1280, height: 720)
        let island = IslandLayout(frame: other, visible: other.insetBy(dx: 0, dy: 24), top: 0, left: nil, right: nil)
        precondition(!island.attached && island.rect(.compact).maxY == other.maxY - 30)
        precondition(other.contains(island.rect(.expanded)) && island.rect(.expanded).midX == other.midX)
        for geometry in [layout, island] {
            for start in IslandStage.allCases {
                for end in IslandStage.allCases where start != end {
                    let move = IslandMotion(from: geometry.rect(start), to: geometry.rect(end))
                    precondition(move.frame(at: 0) == move.from && move.frame(at: move.duration) == move.to)
                    for step in 1..<30 {
                        let rect = move.frame(at: Double(step) / 30 * move.duration)
                        precondition(rect.maxY == move.to.maxY && abs(rect.midX - move.to.midX) <= 0.5)
                        precondition(geometry.screen.contains(rect) && rect.width >= geometry.gap + 120)
                        precondition(rect.height >= geometry.barHeight && rect.height <= geometry.rect(.expanded).height + 6)
                    }
                }
            }
        }
        print("PASS camera clearance and external screen")
        if CommandLine.arguments.contains("--client") {
            precondition(ProcessInfo.processInfo.environment["ORBIT_RUNNER"] == "github-hosted")
        }
        if CommandLine.arguments.count == 4 && CommandLine.arguments[1] == "--client" {
            try runClientTests(layout, root: URL(fileURLWithPath: CommandLine.arguments[2]),
                               app: URL(fileURLWithPath: CommandLine.arguments[3]))
            return
        }
        try runShelfTests()
        print("PASS file staging and isolated pasteboard")
        try runIslandTests(layout, island)
    }
}
