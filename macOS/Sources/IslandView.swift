import SwiftUI
import AppKit
import UniformTypeIdentifiers

private let sky = Color(red: 0.48, green: 0.86, blue: 1)
private let dim = Color.white.opacity(0.64)

private struct IslandShape: Shape {
    let attached: Bool
    let radius: CGFloat

    func path(in rect: CGRect) -> Path {
        if !attached { return RoundedRectangle(cornerRadius: radius, style: .continuous).path(in: rect) }
        let r = min(radius, rect.height / 2)
        var path = Path()
        path.move(to: .zero)
        path.addLine(to: CGPoint(x: rect.width, y: 0))
        path.addLine(to: CGPoint(x: rect.width, y: rect.height - r))
        path.addQuadCurve(to: CGPoint(x: rect.width - r, y: rect.height),
                          control: CGPoint(x: rect.width, y: rect.height))
        path.addLine(to: CGPoint(x: r, y: rect.height))
        path.addQuadCurve(to: CGPoint(x: 0, y: rect.height), control: CGPoint(x: 0, y: rect.height))
        path.closeSubpath()
        return path
    }
}

private struct Planet: View {
    var body: some View {
        ZStack {
            Circle().fill(RadialGradient(colors: [.white, sky, Color.blue], center: .topLeading,
                                         startRadius: 1, endRadius: 19))
                .frame(width: 16, height: 16)
            Ellipse().stroke(sky, lineWidth: 1.3).frame(width: 25, height: 8).rotationEffect(.degrees(-26))
            Circle().fill(.white).frame(width: 3, height: 3).offset(x: 9, y: -9)
        }.frame(width: 26, height: 24).accessibilityHidden(true)
    }
}

@MainActor
struct IslandView: View {
    @ObservedObject var model: OrbitModel
    @ObservedObject var shelf: FileShelf
    @State private var dropping = false
    @FocusState private var searching: Bool

    var body: some View {
        let shape = IslandShape(attached: model.layout.attached, radius: model.open ? 28 : 18)
        VStack(spacing: 0) {
            if !model.open || model.layout.attached { strip }
            if model.open {
                VStack(spacing: 12) {
                    navigation
                    switch model.tab {
                    case .sessions:
                        if let item = model.reading { reader(item) } else { sessions }
                    case .files: ShelfView(shelf: shelf)
                    case .focus: focus
                    }
                }
                .padding(.horizontal, 18)
                .padding(.top, model.layout.attached ? 2 : 15)
                .padding(.bottom, 16)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .background(Color.black)
        .overlay(alignment: .bottom) {
            if !model.message.isEmpty && model.open {
                Text(model.message).font(.system(size: 12, weight: .medium)).padding(.horizontal, 14)
                    .padding(.vertical, 8).background(Color(white: 0.18), in: Capsule()).padding(.bottom, 9)
                    .allowsHitTesting(false)
            }
        }
        .clipShape(shape)
        .overlay(shape.stroke(dropping ? sky : Color.white.opacity(0.12), lineWidth: dropping ? 3 : 1))
        .foregroundStyle(.white)
        .tint(sky)
        .buttonStyle(.plain)
        .environment(\.colorScheme, .dark)
        .onDrop(of: [UTType.fileURL], isTargeted: $dropping) { model.accept($0) }
    }

    private var strip: some View {
        Button {
            if model.open { model.close() } else { model.show() }
        } label: {
            HStack(spacing: 0) {
                HStack(spacing: 5) {
                    Planet()
                    if !model.layout.attached || model.open { Text("Orbit").font(.system(size: 14, weight: .semibold)) }
                }.frame(maxWidth: .infinity)
                Color.clear.frame(width: model.layout.gap)
                HStack(spacing: 4) {
                    if dropping {
                        Image(systemName: "tray.and.arrow.down.fill")
                    } else if model.clock.finished {
                        Image(systemName: "checkmark.circle.fill").foregroundStyle(.mint)
                    } else if model.clock.active {
                        Text(model.countdown).monospacedDigit()
                    } else if !model.unread.isEmpty {
                        Circle().fill(sky).frame(width: 6, height: 6)
                        Text("\(model.unread.count)").monospacedDigit()
                    } else if !shelf.files.isEmpty {
                        Image(systemName: "tray.fill")
                        Text("\(shelf.files.count)").monospacedDigit()
                    } else {
                        Image(systemName: model.open ? "chevron.up" : "chevron.down")
                    }
                }
                .font(.system(size: 13, weight: .semibold)).foregroundStyle(sky).frame(maxWidth: .infinity)
            }
            .frame(height: model.layout.barHeight)
            .contentShape(Rectangle())
        }
        .accessibilityLabel(model.open ? "收起 Orbit" : "展开 Orbit")
        .help(model.open ? "收起" : "打开会话、暂存和专注")
    }

    private var navigation: some View {
        HStack(spacing: 6) {
            ForEach(SectionTab.allCases, id: \.self) { kind in
                let active = model.tab == kind
                Button {
                    model.tab = kind
                    model.reading = nil
                    model.message = ""
                } label: {
                    HStack(spacing: 5) {
                        Text(kind.rawValue).fontWeight(active ? .semibold : .medium)
                        if kind == .sessions && !model.unread.isEmpty {
                            Text("\(model.unread.count)").font(.caption.bold()).foregroundStyle(sky)
                        } else if kind == .files && !shelf.files.isEmpty {
                            Text("\(shelf.files.count)").font(.caption).foregroundStyle(dim)
                        } else if kind == .focus && (model.clock.active || model.clock.finished) {
                            Circle().fill(sky).frame(width: 5, height: 5)
                        }
                    }
                    .padding(.horizontal, 12).frame(height: 31)
                    .foregroundStyle(active ? sky : dim)
                    .background(active ? sky.opacity(0.15) : .clear, in: Capsule())
                    .contentShape(Capsule())
                }
                .accessibilityAddTraits(active ? .isSelected : [])
            }
            Spacer(minLength: 0)
            Button { model.pinned.toggle() } label: {
                Image(systemName: model.pinned ? "pin.fill" : "pin")
                    .foregroundStyle(model.pinned ? sky : dim).frame(width: 26, height: 28)
            }.help(model.pinned ? "取消固定" : "保持展开").accessibilityLabel("保持展开")
            Button { model.close() } label: {
                Image(systemName: "chevron.up").foregroundStyle(dim).frame(width: 26, height: 28)
            }.help("收起  Esc").accessibilityLabel("收起")
        }
        .font(.system(size: 13))
    }

    private var sessions: some View {
        let hits = model.filtered
        return VStack(spacing: 8) {
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass").foregroundStyle(dim)
                TextField("搜索会话或项目", text: $model.query)
                    .textFieldStyle(.plain).focused($searching)
                    .onSubmit { if let first = hits.first { model.preview(first) } }
                if !model.query.isEmpty {
                    Button { model.query = "" } label: { Image(systemName: "xmark.circle.fill") }
                        .foregroundStyle(dim).accessibilityLabel("清空搜索")
                }
                Button { model.refresh() } label: {
                    Image(systemName: "arrow.clockwise").foregroundStyle(sky).frame(width: 20, height: 24)
                }.disabled(model.refreshing).help("刷新会话").accessibilityLabel("刷新会话")
            }
            .padding(.horizontal, 11).frame(height: 34)
            .background(.white.opacity(0.09), in: RoundedRectangle(cornerRadius: 10))
            if hits.isEmpty {
                VStack(spacing: 8) {
                    Image(systemName: "bubble.left.and.bubble.right").font(.system(size: 26)).foregroundStyle(sky)
                    Text(model.refreshing ? "正在读取" : model.missing ? "找不到本地 Codex 记录" :
                            model.query.isEmpty ? "近七天暂无会话" : "没有匹配的会话").font(.headline)
                    Text(model.missing ? "检查 CODEX_HOME，或先启动一次 Codex" :
                            model.query.isEmpty ? "可以先用暂存和专注" : "试试更短的关键词")
                        .font(.caption).foregroundStyle(dim)
                }.frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView {
                    LazyVStack(spacing: 2) {
                        ForEach(hits) { item in
                            SessionRow(item: item, fresh: model.unread[item.id] == item.date,
                                       primary: { model.preview(item) }, open: { model.visit(item) })
                        }
                    }
                }
            }
        }
    }

    private func reader(_ item: OrbitSession) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                Button { model.reading = nil } label: { Image(systemName: "chevron.left").frame(width: 24, height: 24) }
                    .accessibilityLabel("返回会话")
                Text(item.title).font(.headline).lineLimit(1)
                Spacer()
                Button("复制") {
                    let board = NSPasteboard.general
                    board.clearContents()
                    model.tell(board.setString(item.reply ?? "", forType: .string) ? "已复制回复" : "复制失败")
                }.foregroundStyle(sky)
                Button { model.visit(item) } label: { Image(systemName: "arrow.up.forward.app") }
                    .help("在 Codex 中打开").accessibilityLabel("在 Codex 中打开")
            }
            ScrollView {
                Text(verbatim: item.reply ?? "").textSelection(.enabled).font(.system(size: 14)).lineSpacing(5)
                    .frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 4)
            }
        }
    }

    private var focus: some View {
        let seconds = model.clock.seconds(at: model.now)
        let fraction = CGFloat(seconds) / CGFloat(max(1, model.clock.minutes * 60))
        return VStack(spacing: 14) {
            HStack(spacing: 8) {
                ForEach([15, 25, 50], id: \.self) { minutes in
                    Button("\(minutes) 分钟") { model.clock = FocusClock(minutes: minutes) }
                        .padding(.vertical, 5).padding(.horizontal, 10)
                        .foregroundStyle(minutes == model.clock.minutes ? sky : dim)
                        .disabled(model.clock.active)
                }
            }.font(.system(size: 12))
            ZStack {
                Circle().stroke(.white.opacity(0.11), lineWidth: 5)
                Circle().trim(from: 0, to: max(0, min(1, fraction))).stroke(sky, style: StrokeStyle(lineWidth: 5, lineCap: .round))
                    .rotationEffect(.degrees(-90))
                VStack(spacing: 4) {
                    Text(model.countdown).font(.system(size: 35, weight: .medium, design: .rounded))
                        .monospacedDigit().minimumScaleFactor(0.5).lineLimit(1)
                    Text(model.clock.finished ? "专注结束" : model.clock.paused != nil ? "已暂停" :
                            model.clock.active ? "专注中" : "准备开始")
                        .foregroundStyle(dim).font(.caption)
                }.padding(8)
            }.aspectRatio(1, contentMode: .fit).frame(maxWidth: 164, maxHeight: 164)
            HStack(spacing: 14) {
                Button {
                    model.toggleFocus()
                } label: {
                    Text(model.clock.finished ? "再来一次" : model.clock.paused != nil ? "继续" : model.clock.active ? "暂停" : "开始专注")
                        .fontWeight(.semibold).padding(.horizontal, 22).frame(height: 33).foregroundStyle(.black)
                        .background(sky, in: Capsule())
                }
                if model.clock.active || model.clock.finished {
                    Button("重置") { model.clock = FocusClock(minutes: model.clock.minutes) }.foregroundStyle(dim)
                }
            }
        }.frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

private struct SessionRow: View {
    let item: OrbitSession
    let fresh: Bool
    let primary: () -> Void
    let open: () -> Void
    @State private var hovered = false

    var body: some View {
        HStack(spacing: 9) {
            Button(action: primary) {
                HStack(spacing: 11) {
                    Image(systemName: item.state == .running ? "waveform" : item.state == .stopped ? "pause.circle" :
                            item.reply != nil ? "text.bubble" : "bubble.left")
                        .font(.system(size: 17)).foregroundStyle(fresh ? sky : dim).frame(width: 23)
                    VStack(alignment: .leading, spacing: 4) {
                        Text(item.title).font(.system(size: 13, weight: .medium)).lineLimit(1)
                        HStack(spacing: 6) {
                            Text(fresh ? "新结果" : item.state == .running ? "本轮已启动" : item.state == .stopped ? "已中断" :
                                    item.state == .completed ? "本轮结束" : "近期更新").foregroundStyle(fresh ? sky : dim)
                            Text("·").foregroundStyle(dim)
                            Text(item.project).lineLimit(1).foregroundStyle(dim)
                        }.font(.system(size: 11))
                    }
                    Spacer(minLength: 0)
                    Text(item.date, format: .dateTime.month(.defaultDigits).day().hour().minute())
                        .font(.system(size: 11)).monospacedDigit().foregroundStyle(dim)
                }.contentShape(Rectangle())
            }.help(item.reply == nil ? "在 Codex 中打开" : "预览回复")
            Button(action: open) {
                Image(systemName: "arrow.up.right").foregroundStyle(hovered ? sky : dim)
                    .frame(width: 24, height: 28)
            }.help("在 Codex 中打开").accessibilityLabel("在 Codex 中打开")
        }
        .padding(.horizontal, 10).frame(height: 52)
        .background(hovered ? .white.opacity(0.09) : fresh ? sky.opacity(0.065) : Color.clear,
                    in: RoundedRectangle(cornerRadius: 10))
        .onHover { hovered = $0 }
    }
}
