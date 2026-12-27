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
        path.addQuadCurve(to: CGPoint(x: 0, y: rect.height - r), control: CGPoint(x: 0, y: rect.height))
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

private struct SignalRing: View {
    let color: Color
    var spinning = false
    var expires: Date?
    let reduceMotion: Bool
    @State private var now = Date()

    var body: some View {
        let moving = !reduceMotion && (spinning || expires != nil)
        let turn = spinning ? now.timeIntervalSinceReferenceDate.truncatingRemainder(dividingBy: 1) : 0
        let length = spinning ? 0.28 : min(1, max(0, (expires?.timeIntervalSince(now) ?? 0) / 5))
        ZStack {
            Circle().stroke(color.opacity(0.24), lineWidth: 2)
            if moving && length > 0 {
                Path { arc in
                    arc.addArc(center: CGPoint(x: 13, y: 13), radius: 13,
                               startAngle: .degrees(360 * turn - 90),
                               endAngle: .degrees(360 * (turn + length) - 90), clockwise: false)
                }.stroke(color, style: StrokeStyle(lineWidth: 2, lineCap: .round))
                    .frame(width: 26, height: 26)
                if spinning {
                    Circle().fill(.white).frame(width: 3, height: 3)
                        .offset(x: 13 * sin(turn * 2 * .pi), y: -13 * cos(turn * 2 * .pi))
                }
            }
        }
        .frame(width: 26, height: 26)
        .task(id: moving) {
            guard moving else { return }
            while !Task.isCancelled {
                now = Date()
                try? await Task.sleep(for: .milliseconds(spinning ? 40 : 80))
            }
        }
    }
}

@MainActor
struct IslandView: View {
    @ObservedObject var model: OrbitModel
    @ObservedObject var shelf: FileShelf
    // Keep implicit SwiftUI transitions subject to the host's own accessibility settings.
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Namespace private var tabs

    var body: some View {
        GeometryReader { proxy in
            let size = proxy.size
            let layout = model.layout
            let depth = max(0, size.height - layout.barHeight)
            let progress = min(1, depth / 50)
            let shape = IslandShape(attached: layout.attached, radius: 18 + 10 * min(1, depth / 300))
            ZStack(alignment: .top) {
                strip(width: size.width, progress: progress)
                if model.dropping {
                    Label("松开以暂存文件", systemImage: "tray.and.arrow.down.fill")
                        .font(.system(size: 14, weight: .semibold)).foregroundStyle(sky)
                        .frame(width: size.width, height: depth)
                        .background(sky.opacity(0.10))
                        .offset(y: layout.barHeight)
                        .allowsHitTesting(false)
                } else if model.open || (model.stage == .compact && depth > 56) {
                    let full = layout.rect(.expanded)
                    let reveal = max(0, min(1, (depth - 56) / 235))
                    // Keep scroll-view text on the native pixel grid throughout a resize.
                    workspace
                        .frame(width: min(full.width, max(394, size.width)),
                               height: full.height - layout.barHeight, alignment: .top)
                        .opacity(Double(reveal))
                        .offset(y: layout.barHeight + 6 * (1 - reveal))
                        .allowsHitTesting(model.open)
                        .accessibilityHidden(!model.open)
                } else if model.stage == .peek {
                    Group {
                        if model.notice == .handoff { handoff }
                        else if let notice = model.notice { banner(notice) }
                        else { shortcuts }
                    }
                    .frame(width: min(layout.rect(.peek).width, max(340, size.width)), height: 46)
                    .opacity(Double(progress)).offset(y: layout.barHeight + 5 * (1 - progress))
                }
            }
            .frame(width: size.width, height: size.height, alignment: .top)
            .background {
                LinearGradient(colors: [.black, .black, Color(red: 0.047, green: 0.065, blue: 0.086), .black],
                               startPoint: .top, endPoint: .bottom)
            }
            .overlay(alignment: .bottom) {
                if model.open && model.opening != nil && !model.dropping {
                    handoff
                        .frame(width: 340, height: 44)
                        .background(Color(white: 0.10), in: Capsule()).padding(.bottom, 9)
                } else if !model.message.isEmpty && model.open {
                    Text(model.message).font(.system(size: 12, weight: .medium)).padding(.horizontal, 14)
                        .padding(.vertical, 8).background(Color(white: 0.18), in: Capsule()).padding(.bottom, 9)
                        .allowsHitTesting(false)
                }
            }
            .clipShape(shape)
            .overlay(shape.stroke(model.dropping ? sky : Color.white.opacity(0.12), lineWidth: model.dropping ? 3 : 1)
                .allowsHitTesting(false))
            .contentShape(shape)
        }
        .foregroundStyle(.white)
        .tint(sky)
        .buttonStyle(.plain)
        .environment(\.colorScheme, .dark)
        .onHover { model.hover($0) }
        .onDrop(of: [UTType.fileURL], isTargeted: Binding(get: { model.dropping }, set: { model.targetDrop($0) })) {
            model.accept($0)
        }
    }

    private var workspace: some View {
        VStack(spacing: 12) {
            navigation
            Group {
                switch model.tab {
                case .sessions:
                    if let item = model.reading { reader(item) } else { sessions }
                case .files: ShelfView(shelf: shelf)
                case .focus: focus
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            .id(model.tab)
            .transition(.opacity)
        }
        .padding(.horizontal, 18)
        .padding(.top, 3)
        .padding(.bottom, 16)
        .animation(reduceMotion ? nil : .easeInOut(duration: 0.17), value: model.tab)
        .animation(reduceMotion ? nil : .easeOut(duration: 0.14), value: model.reading?.id)
    }

    private func strip(width: CGFloat, progress: CGFloat) -> some View {
        let wing = max(0, (width - model.layout.gap) / 2)
        let label = model.layout.attached ? min(1, max(0, (wing - 67) / 21)) : 1
        return Button {
            if model.notice != nil { model.revealNotice() }
            else if model.open { model.close() } else { model.show() }
        } label: {
            HStack(spacing: 0) {
                HStack(spacing: 5 * label) {
                    Planet()
                        .rotationEffect(.degrees(reduceMotion ? 0 : Double(progress) * 14))
                        .scaleEffect(reduceMotion ? 1 : 1 + progress * 0.10)
                    Text("Orbit").font(.system(size: 14, weight: .semibold)).fixedSize()
                        .frame(width: 36 * label, alignment: .leading)
                        .opacity(Double(label)).clipped()
                }.frame(width: wing)
                Color.clear.frame(width: model.layout.gap)
                HStack(spacing: 4) {
                    if model.dropping {
                        Image(systemName: "tray.and.arrow.down.fill")
                    } else if model.opening != nil {
                        Image(systemName: "arrow.up.forward.app.fill")
                    } else if model.notice != nil {
                        Image(systemName: "bell.badge.fill")
                    } else if model.clock.finished {
                        Image(systemName: "checkmark.circle.fill").foregroundStyle(.mint)
                    } else if model.clock.active {
                        if model.clock.paused != nil {
                            Image(systemName: "pause.fill").font(.system(size: 10))
                        } else {
                            Circle().trim(from: 0, to: fraction)
                                .stroke(sky, style: StrokeStyle(lineWidth: 2, lineCap: .round))
                                .rotationEffect(.degrees(-90))
                                .background(Circle().stroke(sky.opacity(0.23), lineWidth: 2))
                                .frame(width: 10, height: 10)
                        }
                        Text(model.countdown).monospacedDigit()
                    } else if !model.unread.isEmpty {
                        Image(systemName: "bubble.left.fill").font(.system(size: 11))
                        Text("\(model.unread.count)").monospacedDigit()
                    } else if !shelf.files.isEmpty {
                        Image(systemName: "tray.fill")
                        Text("\(shelf.files.count)").monospacedDigit()
                    } else {
                        Image(systemName: model.open ? "chevron.up" : "chevron.down")
                    }
                }
                .font(.system(size: 12, weight: .semibold)).foregroundStyle(sky).frame(width: wing)
            }
            .frame(height: model.layout.barHeight)
            .contentShape(Rectangle())
        }
        .highPriorityGesture(DragGesture(minimumDistance: 12, coordinateSpace: .global).onEnded {
            if $0.translation.height > 16 {
                if model.notice != nil { model.revealNotice() } else { model.show() }
            }
            else if $0.translation.height < -16 { model.close() }
        })
        .accessibilityLabel(model.open ? "收起 Orbit" : "展开 Orbit")
        .accessibilityValue(model.clock.active ? model.countdown : "\(model.unread.count) 个新结果，暂存 \(shelf.files.count) 项")
    }

    private var handoff: some View {
        let step = model.phase
        return HStack(spacing: 10) {
            ZStack {
                switch step {
                case .sent:
                    Image(systemName: "checkmark.circle.fill").font(.system(size: 23)).foregroundStyle(.mint)
                case .failed:
                    Image(systemName: "exclamationmark.circle").font(.system(size: 22)).foregroundStyle(.orange)
                default:
                    SignalRing(color: sky, spinning: true, reduceMotion: model.reduceMotion)
                    Image(systemName: step == .checking ? "shield" : "arrow.up.right")
                        .font(.system(size: 12, weight: .semibold)).foregroundStyle(sky)
                }
            }.frame(width: 26, height: 26).accessibilityHidden(true)
            Text(step.title).font(.system(size: 14, weight: .medium)).lineLimit(1)
                .id(step.title).transition(.opacity)
            Spacer(minLength: 0)
            if case .failed = step {
                Button { model.retryHandoff() } label: {
                    Text("重试").foregroundStyle(.black).frame(width: 58, height: 28)
                        .background(sky, in: Capsule()).contentShape(Capsule())
                }
                Button { model.cancelPeek() } label: {
                    Image(systemName: "xmark").frame(width: 24, height: 28)
                }.foregroundStyle(dim).accessibilityLabel("收起提醒，保留未读")
            } else if step == .checking || step == .launching {
                Button { model.cancelHandoff() } label: {
                    Text("取消").foregroundStyle(sky).frame(width: 46, height: 28)
                        .background(sky.opacity(0.12), in: Capsule()).contentShape(Capsule())
                }.accessibilityLabel("取消跳转，保留未读")
            }
        }
        .font(.system(size: 12, weight: .semibold))
        .padding(.leading, 20).padding(.trailing, 14)
        .animation(reduceMotion ? nil : .easeOut(duration: 0.16), value: step)
    }

    private func banner(_ kind: OrbitModel.Notice) -> some View {
        let focus = kind == .focus
        let saved = kind == .snoozed
        let snapshot = model.unread
        let due = snapshot.keys.filter { model.isDue($0) }.count
        let summary = due == 0 ? "\(snapshot.count) 条新结果" :
            due == snapshot.count ? "\(due) 条提醒到期" : "\(snapshot.count) 条待查看"
        let accent = focus ? Color.mint : sky
        let title = saved ? "10 分钟后提醒" : focus ? "专注结束，休息一下" :
            kind == .sample ? "提醒测试 · 点击查看会话" : summary
        return HStack(spacing: 10) {
            Button { model.revealNotice() } label: {
                HStack(spacing: 10) {
                    ZStack {
                        SignalRing(color: accent, expires: model.expires, reduceMotion: model.reduceMotion)
                        Image(systemName: saved ? "clock.fill" : focus ? "checkmark" : "bubble.left.fill")
                            .font(.system(size: 12, weight: .semibold)).foregroundStyle(accent)
                    }.frame(width: 27, height: 27).accessibilityHidden(true)
                    Text(title).font(.system(size: 14, weight: .medium)).lineLimit(1)
                    Spacer(minLength: 0)
                    Text(saved ? "管理" : focus ? "专注" : "查看").font(.system(size: 12, weight: .semibold))
                        .foregroundStyle(.black).frame(width: 58, height: 28).background(accent, in: Capsule())
                }.contentShape(Rectangle())
            }
            if kind == .results {
                Button { model.snooze(snapshot) } label: {
                    Label("10 分", systemImage: "clock").font(.system(size: 12, weight: .medium))
                        .foregroundStyle(sky).frame(width: 66, height: 28)
                        .background(sky.opacity(0.12), in: Capsule()).contentShape(Capsule())
                }.help("10 分钟后提醒全部未读").accessibilityLabel("10 分钟后提醒全部未读")
            } else if saved {
                Button { model.undoSnooze() } label: {
                    Label("撤销", systemImage: "arrow.uturn.backward").font(.system(size: 12, weight: .medium))
                        .foregroundStyle(sky).frame(width: 66, height: 28)
                        .background(sky.opacity(0.12), in: Capsule()).contentShape(Capsule())
                }.help("恢复这批未读和原来的到期提醒").accessibilityLabel("撤销本次稍后提醒")
            }
            if kind == .results && model.unread.count == 1 && model.opening == nil,
               let item = model.sessions.first(where: { model.unread[$0.id] == $0.date }) {
                Button { model.openResult(item) } label: {
                    Image(systemName: "arrow.up.right").foregroundStyle(sky)
                        .frame(width: 28, height: 28).background(sky.opacity(0.14), in: Circle())
                }.accessibilityLabel("在 Codex 中打开").help("在 Codex 中打开")
            }
            Button { model.cancelPeek() } label: {
                Image(systemName: "xmark").foregroundStyle(dim).frame(width: 24, height: 28)
            }.accessibilityLabel(saved ? "收起提示" : "收起提醒，保留未读")
        }
        .padding(.leading, 20).padding(.trailing, 14)
    }

    private var shortcuts: some View {
        HStack(spacing: 6) {
            ForEach(SectionTab.allCases, id: \.self) { kind in
                Button {
                    model.show(kind)
                    if kind == .sessions { model.onlyUnread = !model.unread.isEmpty }
                } label: {
                    HStack(spacing: 5) {
                        Image(systemName: kind.icon).renderingMode(.template).foregroundStyle(sky)
                        switch kind {
                        case .sessions: Text(model.unread.isEmpty ? "会话" : "新结果 \(model.unread.count)")
                        case .files: Text(shelf.files.isEmpty ? "暂存" : "暂存 \(shelf.files.count)")
                        case .focus: Text(model.clock.finished ? "已结束" : model.clock.active ? "专注" : "\(model.clock.minutes) 分钟")
                        }
                    }
                    .frame(maxWidth: .infinity).frame(height: 32)
                    .background(Color.white.opacity(0.075), in: Capsule())
                    .contentShape(Capsule())
                }
            }
            Button { model.toggleFocus() } label: {
                Image(systemName: model.clock.deadline == nil ? "play.fill" : "pause.fill")
                    .foregroundStyle(.black).frame(width: 30, height: 30).background(sky, in: Circle())
            }.accessibilityLabel(model.clock.deadline == nil ? "开始或继续专注" : "暂停专注")
        }
        .font(.system(size: 12, weight: .medium)).monospacedDigit()
        .padding(.horizontal, 14)
    }

    private var navigation: some View {
        HStack(spacing: 6) {
            ForEach(SectionTab.allCases, id: \.self) { kind in
                let active = model.tab == kind
                Button {
                    model.show(kind)
                } label: {
                    HStack(spacing: 5) {
                        Image(systemName: kind.icon)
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
                    .background {
                        if active {
                            Capsule().fill(sky.opacity(0.15)).matchedGeometryEffect(id: "active", in: tabs)
                        }
                    }
                    .contentShape(Capsule())
                }
                .accessibilityAddTraits(active ? .isSelected : [])
                .help(kind.rawValue + "  ⌘" + (kind == .sessions ? "1" : kind == .files ? "2" : "3"))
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

    private var searchPrompt: String {
        if model.onlyLater { return "在稍后提醒中搜索" }
        if model.onlyUnread { return "在未读中搜索" }
        return model.onlyFavorites ? "在收藏中搜索" : "搜索会话或项目"
    }

    private var sessionToolbar: some View {
        let snapshot = model.visibleUnread
        return HStack(spacing: 8) {
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass").foregroundStyle(dim)
                TextField(searchPrompt, text: $model.query)
                    .textFieldStyle(.plain)
                    .onSubmit { if let first = model.filtered.first { model.preview(first) } }
                if !model.query.isEmpty {
                    Button { model.query = "" } label: { Image(systemName: "xmark.circle.fill") }
                        .foregroundStyle(dim).accessibilityLabel("清空搜索")
                }
                if !model.later.isEmpty {
                    Button { model.onlyUnread = false; model.onlyLater.toggle() } label: {
                        Label("\(model.later.count)", systemImage: model.onlyLater ? "clock.fill" : "clock")
                            .font(.system(size: 12, weight: .medium)).monospacedDigit()
                            .foregroundStyle(model.onlyLater ? sky : dim).frame(height: 24)
                    }.help(model.onlyLater ? "显示全部会话" : "只看稍后提醒")
                        .accessibilityLabel(model.onlyLater ? "显示全部会话" : "稍后提醒 \(model.later.count) 条")
                }
                if !model.unread.isEmpty || model.onlyUnread {
                    Button { model.onlyLater = false; model.onlyUnread.toggle() } label: {
                        Image(systemName: model.onlyUnread ? "line.3.horizontal.decrease.circle.fill" : "line.3.horizontal.decrease.circle")
                            .foregroundStyle(model.onlyUnread ? sky : dim).frame(width: 20, height: 24)
                    }.help(model.onlyUnread ? "取消未读筛选" : "只看未读")
                        .accessibilityLabel(model.onlyUnread ? "取消未读筛选" : "只看未读")
                }
                Button { model.onlyFavorites.toggle() } label: {
                    Image(systemName: model.onlyFavorites ? "star.fill" : "star")
                        .foregroundStyle(model.onlyFavorites ? sky : dim).frame(width: 24, height: 26)
                        .contentShape(Rectangle())
                }.help(model.onlyFavorites ? "取消收藏筛选" : "只看收藏")
                    .accessibilityLabel(model.onlyFavorites ? "取消收藏筛选" : "只看收藏")
                Button { model.refresh() } label: {
                    Image(systemName: "arrow.clockwise").foregroundStyle(sky).frame(width: 20, height: 24)
                }.disabled(model.refreshing).help("刷新会话").accessibilityLabel("刷新会话")
            }
            .padding(.horizontal, 11).frame(height: 34)
            .background(.white.opacity(0.09), in: RoundedRectangle(cornerRadius: 10))
            if model.undoCount > 0 {
                HStack(spacing: 0) {
                    Button { model.undoRead() } label: {
                        Label("撤销 \(model.undoCount)", systemImage: "arrow.uturn.backward")
                            .frame(width: 72, height: 34).contentShape(Rectangle())
                    }.disabled(model.missing).accessibilityLabel("恢复 \(model.undoCount) 条未读")
                    Button { model.dismissReadUndo() } label: {
                        Image(systemName: "xmark").font(.system(size: 10))
                            .frame(width: 26, height: 34).contentShape(Rectangle())
                    }.accessibilityLabel("保留已读并关闭撤销")
                }.font(.system(size: 12, weight: .medium)).foregroundStyle(sky)
                    .background(sky.opacity(0.13), in: RoundedRectangle(cornerRadius: 10))
            } else if !snapshot.isEmpty {
                Button { model.markVisibleRead(snapshot) } label: {
                    HStack(spacing: 5) {
                        Image(systemName: "checkmark.circle")
                        Text("标为已读 \(snapshot.count)")
                    }.font(.system(size: 12, weight: .medium)).monospacedDigit()
                        .foregroundStyle(sky).frame(width: 98, height: 34)
                        .background(sky.opacity(0.1), in: RoundedRectangle(cornerRadius: 10))
                        .contentShape(Rectangle())
                }.disabled(model.opening != nil)
                    .help("将当前筛选中的 \(snapshot.count) 条未读标为已读")
                    .accessibilityLabel("将当前筛选中的 \(snapshot.count) 条未读标为已读")
            }
        }
    }

    private var sessions: some View {
        let hits = model.filtered
        return VStack(spacing: 8) {
            sessionToolbar
            if hits.isEmpty {
                VStack(spacing: 8) {
                    Image(systemName: model.onlyUnread ? "checkmark.circle" : model.onlyFavorites ? "star" : "bubble.left.and.bubble.right")
                        .font(.system(size: 26)).foregroundStyle(sky)
                    Text(model.refreshing ? "正在读取" : model.missing ? "找不到本地 Codex 记录" :
                            model.onlyUnread ? "当前范围没有未读" : model.onlyFavorites ? "没有匹配的收藏" :
                            model.query.isEmpty ? "近七天暂无会话" : "没有匹配的会话").font(.headline)
                    Text(model.missing ? "检查 CODEX_HOME，或先启动一次 Codex" :
                            model.onlyFavorites ? "点搜索框旁的星标可退出收藏筛选" :
                            model.onlyUnread ? "点筛选图标可返回列表" :
                            model.query.isEmpty ? "可以先用暂存和专注" : "试试更短的关键词")
                        .font(.caption).foregroundStyle(dim)
                }.frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView {
                    LazyVStack(spacing: 2) {
                        ForEach(hits) { item in
                            if model.changingDelay == item {
                                delayPicker(item).frame(height: 52)
                            } else {
                                SessionRow(item: item, fresh: model.unread[item.id] == item.date,
                                           due: model.isDue(item.id), deadline: model.later[item.id],
                                           reschedule: { model.changingDelay = item }, cancel: { model.remind(item, minutes: nil) },
                                           favorite: model.favorites.contains(item.id), toggleFavorite: { model.toggleFavorite(item.id) },
                                           opening: model.opening == item.id,
                                           primary: { model.preview(item) }, open: { model.visit(item) })
                            }
                        }
                    }
                }
            }
        }
    }

    private func delayPicker(_ item: OrbitSession) -> some View {
        HStack(spacing: 8) {
            Text(model.reading == nil ? item.title : "多久后提醒？").lineLimit(1)
            Spacer(minLength: 0)
            ForEach([10, 30, 60], id: \.self) { minutes in
                Button { model.remind(item, minutes: minutes) } label: {
                    Text("\(minutes) 分钟").foregroundStyle(sky).frame(width: 72, height: 29)
                        .background(sky.opacity(0.12), in: Capsule()).contentShape(Capsule())
                }.accessibilityLabel("\(minutes) 分钟后提醒")
            }
            Button { model.changingDelay = nil } label: {
                Image(systemName: "xmark").foregroundStyle(dim).frame(width: 28, height: 29)
            }.help("返回  Esc").accessibilityLabel("保留原设置")
        }.font(.system(size: 12, weight: .medium))
    }

    private func reader(_ item: OrbitSession) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                Button { model.reading = nil } label: { Image(systemName: "chevron.left").frame(width: 24, height: 24) }
                    .accessibilityLabel("返回会话")
                Text(item.title).font(.headline).lineLimit(1)
                Spacer()
                StarButton(active: model.favorites.contains(item.id)) { model.toggleFavorite(item.id) }
                Button("复制") {
                    let board = NSPasteboard.general
                    board.clearContents()
                    model.tell(board.setString(item.reply ?? "", forType: .string) ? "已复制回复" : "复制失败")
                }.foregroundStyle(sky)
                Button { model.visit(item) } label: {
                    if model.opening == item.id { ProgressView().controlSize(.small) }
                    else { Image(systemName: "arrow.up.forward.app") }
                }.disabled(model.opening != nil)
                    .help("在 Codex 中打开").accessibilityLabel("在 Codex 中打开")
            }
            ScrollView {
                Text(verbatim: item.reply ?? "").textSelection(.enabled).font(.system(size: 14)).lineSpacing(5)
                    .frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 4)
            }.id(item.id.uuidString + String(item.date.timeIntervalSinceReferenceDate))
                .transition(.opacity)
            Group {
                if model.changingDelay == item { delayPicker(item) }
                else { readingControls(item) }
            }.frame(height: 29)
                .animation(reduceMotion ? nil : .easeOut(duration: 0.14), value: model.changingDelay?.id)
        }
    }

    private func readingControls(_ item: OrbitSession) -> some View {
        let remaining = model.unreadReplies.count
        let forward = model.canReadForward
        return HStack(spacing: 8) {
            if item.state == .completed && model.sessions.contains(where: { $0.id == item.id && $0.date == item.date }) {
                HStack(spacing: 0) {
                    if let deadline = model.later[item.id] {
                        Button { model.remind(item, minutes: nil) } label: {
                            Label("取消 \(deadline, style: .time) 提醒", systemImage: "clock.fill")
                                .frame(minWidth: 116, minHeight: 29).contentShape(Rectangle())
                        }.foregroundStyle(sky)
                    } else {
                        Button { model.remind(item, minutes: 10) } label: {
                            Label("10 分钟后提醒", systemImage: "clock")
                                .frame(width: 116, height: 29).contentShape(Rectangle())
                        }.foregroundStyle(dim)
                    }
                    Button { model.changingDelay = item } label: {
                        Image(systemName: "chevron.down").foregroundStyle(sky).frame(width: 28, height: 29)
                            .contentShape(Rectangle())
                    }.help("选择或更改提醒时间").accessibilityLabel("选择或更改提醒时间")
                }
            }
            Spacer(minLength: 0)
            if model.canReadPrevious {
                Button { model.readPrevious() } label: {
                    Label("上一条", systemImage: "arrow.left").frame(width: 78, height: 29)
                        .background(.white.opacity(0.09), in: Capsule()).contentShape(Capsule())
                }.help("回看上一条  ⌘[")
            }
            if forward || remaining > 0 {
                Button { model.readNext() } label: {
                    HStack(spacing: 7) {
                        Text(forward ? "下一条" : "下一条未读 · \(remaining)")
                        Image(systemName: "arrow.right")
                    }.foregroundStyle(.black).padding(.horizontal, 13).frame(height: 29)
                        .background(sky, in: Capsule()).contentShape(Capsule())
                }.help(forward ? "回到刚才的回复  ⌘]" : "阅读当前筛选中的下一条回复  ⌘]")
            }
        }.font(.system(size: 12, weight: .medium))
    }

    private var fraction: CGFloat {
        let seconds = model.clock.seconds(at: model.now)
        return min(1, max(0, CGFloat(seconds) / CGFloat(model.clock.minutes * 60)))
    }

    private var focus: some View {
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
                Circle().trim(from: 0, to: fraction).stroke(sky, style: StrokeStyle(lineWidth: 5, lineCap: .round))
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

private struct StarButton: View {
    let active: Bool
    let toggle: () -> Void

    var body: some View {
        Button(action: toggle) {
            Image(systemName: active ? "star.fill" : "star")
                .font(.system(size: 13)).foregroundStyle(active ? sky : dim)
                .frame(width: 24, height: 28).contentShape(Rectangle())
        }.help(active ? "取消收藏" : "收藏会话")
            .accessibilityLabel(active ? "取消收藏" : "收藏会话")
    }
}

private struct SessionRow: View {
    let item: OrbitSession
    let fresh: Bool
    let due: Bool
    let deadline: Date?
    let reschedule: () -> Void
    let cancel: () -> Void
    let favorite: Bool
    let toggleFavorite: () -> Void
    let opening: Bool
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
                            Text(due ? "提醒到期" : fresh ? "新结果" : item.state == .running ? "本轮已启动" : item.state == .stopped ? "已中断" :
                                    item.state == .completed ? "本轮结束" : "近期更新").foregroundStyle(fresh ? sky : dim)
                            Text("·").foregroundStyle(dim)
                            Text(item.project).lineLimit(1).foregroundStyle(dim)
                        }.font(.system(size: 11))
                    }
                    Spacer(minLength: 0)
                    if deadline == nil {
                        Text(item.date, format: Calendar.current.isDateInToday(item.date)
                            ? .dateTime.hour(.twoDigits(amPM: .omitted)).minute()
                            : .dateTime.month(.defaultDigits).day())
                            .font(.system(size: 11)).monospacedDigit().foregroundStyle(dim)
                    }
                }.contentShape(Rectangle())
            }.help(item.reply == nil ? "在 Codex 中打开" : "预览回复")
            if let deadline {
                HStack(spacing: 0) {
                    Button(action: reschedule) {
                        HStack(spacing: 5) {
                            Image(systemName: "clock")
                            Text(deadline, style: .time).monospacedDigit()
                        }.padding(.leading, 10).frame(height: 28).contentShape(Rectangle())
                    }.help("改期").accessibilityLabel("更改 \(deadline, style: .time) 的提醒")
                    Button(action: cancel) {
                        Image(systemName: "xmark").font(.system(size: 9)).frame(width: 27, height: 28)
                            .contentShape(Rectangle())
                    }.help("取消提醒").accessibilityLabel("取消 \(deadline, style: .time) 提醒")
                }.font(.system(size: 11)).foregroundStyle(sky).background(sky.opacity(0.1), in: Capsule())
            }
            StarButton(active: favorite, toggle: toggleFavorite)
            Button(action: open) {
                Group {
                    if opening { ProgressView().controlSize(.small) }
                    else { Image(systemName: "arrow.up.right").foregroundStyle(hovered ? sky : dim) }
                }.frame(width: 24, height: 28)
            }.disabled(opening).help("在 Codex 中打开").accessibilityLabel(opening ? "正在打开" : "在 Codex 中打开")
        }
        .padding(.horizontal, 10).frame(height: 52)
        .background(hovered ? .white.opacity(0.09) : fresh ? sky.opacity(0.065) : Color.clear,
                    in: RoundedRectangle(cornerRadius: 10))
        .onHover { hovered = $0 }
    }
}
