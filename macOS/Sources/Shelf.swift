import AppKit
import SwiftUI

final class FileShelf: ObservableObject {
    @Published private(set) var files: [URL] = []
    @Published private(set) var notice = ""
    @Published private(set) var isChoosing = false
    // Only an untouched selection follows new arrivals. An empty set means none.
    @Published private var selection: Set<URL>?
    private var previous: (files: [URL], selection: Set<URL>?)?

    var canUndo: Bool { previous != nil }
    var chosen: [URL] { files.filter(isSelected) }

    private func available(_ url: URL) -> Bool {
        guard url.isFileURL, url.host == nil || url.host == "" || url.host == "localhost",
              let info = try? url.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey]) else { return false }
        return info.isRegularFile == true && info.isSymbolicLink != true && FileManager.default.isReadableFile(atPath: url.path)
    }

    func add(_ urls: [URL]) {
        var seen = Set<URL>()
        let valid = urls.filter(available)
        let incoming = valid.map(\.standardizedFileURL).filter { seen.insert($0).inserted }
        notice = valid.count == urls.count ? "" : "已跳过文件夹或不可用项"
        guard !incoming.isEmpty else { return }
        previous = nil
        files = incoming + files.filter { !seen.contains($0) }
    }

    @MainActor func choose() {
        guard !isChoosing else { return }
        isChoosing = true
        let panel = NSOpenPanel()
        panel.prompt = "添加"
        panel.allowsMultipleSelection = true
        panel.canChooseDirectories = false
        panel.begin { [weak self] result in
            if result == .OK { self?.add(panel.urls) }
            self?.isChoosing = false
        }
    }

    func isSelected(_ url: URL) -> Bool { selection?.contains(url) ?? true }

    func select(_ url: URL, _ on: Bool) {
        var updated = selection ?? Set(files)
        if on { updated.insert(url) } else { updated.remove(url) }
        selection = updated
        notice = ""
    }

    func selectAll(_ on: Bool) {
        selection = on ? Set(files) : []
        notice = ""
    }

    func remove(_ items: [URL]) {
        guard !items.isEmpty else { return }
        previous = (files, selection)
        let removed = Set(items)
        files.removeAll { removed.contains($0) }
        selection = files.isEmpty ? nil : selection?.subtracting(removed)
        notice = "已移除 \(items.count) 项"
    }

    func undo() {
        guard let snapshot = previous else { return }
        previous = nil
        files = snapshot.files
        selection = snapshot.selection
        notice = ""
    }

    func copy(paths: Bool, to board: NSPasteboard = .general) {
        let batch = chosen
        guard !batch.isEmpty else { return }
        guard batch.allSatisfy(available) else {
            notice = "文件不可用，未复制"
            return
        }
        board.clearContents()
        let ok = paths
            ? board.setString(batch.map(\.path).joined(separator: "\n"), forType: .string)
            : board.writeObjects(batch.map { $0 as NSURL })
        notice = ok ? "已复制 \(batch.count) 项" : "复制失败，请重试"
    }

    func drag(_ url: URL) -> NSItemProvider {
        guard available(url) else {
            notice = "文件不可用"
            return NSItemProvider()
        }
        return NSItemProvider(object: url as NSURL)
    }
}

struct ShelfView: View {
    @ObservedObject var shelf: FileShelf
    private let accent = Color(red: 0.48, green: 0.86, blue: 1)

    var body: some View {
        let batch = shelf.chosen
        let all = batch.count == shelf.files.count
        VStack(spacing: 10) {
            HStack(spacing: 10) {
                if !shelf.files.isEmpty {
                    Button(all ? "取消全选" : "全选") { shelf.selectAll(!all) }
                        .foregroundStyle(accent)
                }
                Text(shelf.notice.isEmpty ? "已选 \(batch.count) / \(shelf.files.count)" : shelf.notice)
                    .foregroundStyle(.white.opacity(0.64)).monospacedDigit().lineLimit(1)
                Spacer(minLength: 0)
                if shelf.canUndo {
                    Button { shelf.undo() } label: { Label("撤销", systemImage: "arrow.uturn.backward") }
                }
                Button { shelf.choose() } label: { Label("添加", systemImage: "plus") }
                    .foregroundStyle(accent).disabled(shelf.isChoosing)
            }
            .buttonStyle(.plain)
            if shelf.files.isEmpty {
                VStack(spacing: 6) {
                    Image(systemName: "tray.and.arrow.down").font(.system(size: 26)).foregroundStyle(accent)
                    Text("从访达拖入文件").font(.headline)
                    Text("仅本次运行保留，移除不影响原文件").foregroundStyle(.white.opacity(0.64))
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView {
                    LazyVStack(spacing: 2) {
                        ForEach(shelf.files, id: \.self) { url in
                            HStack(spacing: 9) {
                                Toggle("选择 \(url.lastPathComponent)", isOn: Binding(
                                    get: { shelf.isSelected(url) }, set: { shelf.select(url, $0) }
                                )).toggleStyle(.checkbox).labelsHidden()
                                Image(nsImage: NSWorkspace.shared.icon(forFile: url.path))
                                    .resizable().frame(width: 24, height: 24)
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(url.lastPathComponent).font(.system(size: 13, weight: .medium))
                                        .lineLimit(1).truncationMode(.middle)
                                    Text(url.deletingLastPathComponent().lastPathComponent)
                                        .foregroundStyle(.white.opacity(0.64)).lineLimit(1)
                                }
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .contentShape(Rectangle())
                                .onDrag { shelf.drag(url) }
                                .help("拖出单个文件\n\(url.path)")
                                Button { shelf.remove([url]) } label: {
                                    Image(systemName: "xmark").frame(width: 22, height: 24)
                                }
                                .buttonStyle(.plain).foregroundStyle(.white.opacity(0.64))
                                .accessibilityLabel("移除 \(url.lastPathComponent)")
                            }
                            .padding(.vertical, 4)
                        }
                    }
                }
                HStack(spacing: 12) {
                    Button("移除所选") { shelf.remove(batch) }.buttonStyle(.plain)
                    Spacer(minLength: 0)
                    Button("复制路径") { shelf.copy(paths: true) }.buttonStyle(.plain)
                    Button("复制文件") { shelf.copy(paths: false) }
                        .buttonStyle(.borderedProminent).tint(accent).foregroundStyle(.black)
                }
                .disabled(batch.isEmpty)
            }
        }
        .font(.system(size: 12))
        .foregroundStyle(.white)
    }
}
