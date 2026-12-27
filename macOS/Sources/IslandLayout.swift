import AppKit

enum IslandStage: CaseIterable { case compact, peek, expanded }

struct IslandMotion {
    let from: CGRect
    let to: CGRect
    var duration: Double {
        if max(abs(to.height - from.height), abs(to.width - from.width)) <= 18 { return 0.10 }
        return to.height < from.height ? 0.20 : to.height - from.height > 100 ? 0.34 : 0.24
    }

    // Spread the wings first and retract them last. Round edges together to keep the camera centered.
    func frame(at seconds: Double) -> CGRect {
        if seconds <= 0 { return from }
        if seconds >= duration { return to }
        let t = seconds / duration
        let p = to.height > from.height ? t * (2 - t) : t
        let depth = p * p * (3 - 2 * p)
        let spread = to.width > from.width ? depth * (2 - depth) : depth * depth
        let x = from.minX + ((to.minX - from.minX) * spread).rounded()
        let right = from.maxX + ((to.maxX - from.maxX) * spread).rounded()
        let h = (from.height + (to.height - from.height) * depth).rounded()
        return CGRect(x: x, y: to.maxY - h, width: right - x, height: h)
    }
}

// AppKit screen coordinates are global, including for displays to the left or above.
struct IslandLayout: Equatable {
    let screen: CGRect
    let anchor: CGPoint
    let gap: CGFloat
    let inset: CGFloat

    var attached: Bool { gap > 0 }
    var barHeight: CGFloat { attached ? max(32, inset + 4) : 36 }

    init(frame: CGRect, visible: CGRect, top: CGFloat, left: CGRect?, right: CGRect?) {
        screen = frame
        if top > 0, let left, let right, left.width > 0, right.width > 0,
           right.minX > left.maxX, right.minX - left.maxX < frame.width - 148,
           left.maxX > frame.minX + 74, right.minX < frame.maxX - 74 {
            anchor = CGPoint(x: (left.maxX + right.minX) / 2, y: frame.maxY)
            gap = ceil(right.minX - left.maxX) + 12
            inset = top
        } else {
            anchor = CGPoint(x: frame.midX, y: min(visible.maxY, frame.maxY - top) - 6)
            gap = 0
            inset = 0
        }
    }

    init(_ display: NSScreen, floating: Bool) {
        self.init(frame: display.frame, visible: display.visibleFrame, top: display.safeAreaInsets.top,
                  left: floating ? nil : display.auxiliaryTopLeftArea,
                  right: floating ? nil : display.auxiliaryTopRightArea)
    }

    func rect(_ stage: IslandStage) -> CGRect {
        let size: CGSize
        switch stage {
        case .compact: size = CGSize(width: attached ? gap + 134 : 182, height: barHeight)
        case .peek: size = CGSize(width: max(372, gap + 176), height: barHeight + 50)
        case .expanded: size = CGSize(width: max(474, gap + 180), height: barHeight + 348)
        }
        let width = min(screen.width - 12, size.width)
        let height = min(size.height, anchor.y - screen.minY - 10)
        let x = min(max(screen.minX + 6, anchor.x - width / 2), screen.maxX - width - 6)
        return CGRect(x: x.rounded(), y: anchor.y - height, width: width, height: height)
    }
}
