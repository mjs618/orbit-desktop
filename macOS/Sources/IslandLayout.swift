import AppKit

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

    func rect(open: Bool) -> CGRect {
        let width = min(screen.width - 12, open ? max(474, gap + 136) : attached ? gap + 128 : 178)
        let height = open ? min(348 + barHeight, anchor.y - screen.minY - 10) : barHeight
        let x = min(max(screen.minX + 6, anchor.x - width / 2), screen.maxX - width - 6)
        return CGRect(x: x.rounded(), y: anchor.y - height, width: width, height: height)
    }
}
