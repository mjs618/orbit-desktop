import AppKit

func runShelfTests() throws {
    let fm = FileManager.default
    let root = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
    try fm.createDirectory(at: root, withIntermediateDirectories: false)
    defer { try? fm.removeItem(at: root) }
    let older = root.appendingPathComponent("往期", isDirectory: true)
    try fm.createDirectory(at: older, withIntermediateDirectories: false)
    let a = root.appendingPathComponent("介绍.txt").standardizedFileURL
    let b = root.appendingPathComponent("排班.txt").standardizedFileURL
    let c = older.appendingPathComponent("介绍.txt").standardizedFileURL
    for url in [a, b, c] { try Data([1, 2, 3]).write(to: url) }
    let board = NSPasteboard.withUniqueName()
    defer { board.releaseGlobally() }

    let shelf = FileShelf()
    shelf.add([a, b, a, root])
    precondition(shelf.chosen == [a, b])
    shelf.select(b, false)
    shelf.add([c])
    precondition(shelf.files == [c, a, b] && shelf.chosen == [a])
    shelf.select(c, true)
    shelf.copy(paths: true, to: board)
    precondition(board.string(forType: .string) == c.path + "\n" + a.path)
    shelf.copy(paths: false, to: board)
    let copied = board.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL]
    precondition(copied == [c, a])
    let version = board.changeCount
    shelf.remove(shelf.chosen)
    precondition(shelf.files == [b] && shelf.chosen.isEmpty && fm.fileExists(atPath: a.path))
    shelf.copy(paths: false, to: board)
    precondition(board.changeCount == version)
    shelf.undo()
    precondition(shelf.chosen == [c, a] && !shelf.canUndo)
    try fm.removeItem(at: c)
    shelf.copy(paths: true, to: board)
    shelf.copy(paths: false, to: board)
    precondition(board.changeCount == version)
    shelf.select(c, false)
    shelf.copy(paths: true, to: board)
    precondition(board.string(forType: .string) == a.path)
    shelf.selectAll(false)
    precondition(shelf.chosen.isEmpty)
    shelf.selectAll(true)
    shelf.remove(shelf.chosen)
    shelf.add([b])
    precondition(!shelf.canUndo && shelf.chosen == [b])
}
