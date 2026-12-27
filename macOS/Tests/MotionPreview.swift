import AppKit
import ImageIO
import UniformTypeIdentifiers

@MainActor
final class MotionPreview {
    private var frames: [(CGImage, Double)] = []

    func append(_ view: NSView, delay: Double) throws {
        let rect = view.bounds
        let canvas = CGRect(x: 0, y: 0, width: 580, height: 430)
        guard delay.isFinite, delay > 0, rect.width <= canvas.width, rect.height <= canvas.height,
              let bitmap = view.bitmapImageRepForCachingDisplay(in: rect) else { throw CocoaError(.coderInvalidValue) }
        // Only the synthetic test view is captured, never the desktop or other windows.
        view.cacheDisplay(in: rect, to: bitmap)
        let rgb = CGColorSpaceCreateDeviceRGB()
        let colors = [CGColor(red: 0.77, green: 0.89, blue: 0.98, alpha: 1),
                      CGColor(red: 0.89, green: 0.87, blue: 0.98, alpha: 1)]
        guard let image = bitmap.cgImage,
              let gradient = CGGradient(colorsSpace: rgb, colors: colors as CFArray, locations: nil),
              let context = CGContext(data: nil, width: Int(canvas.width), height: Int(canvas.height),
                                      bitsPerComponent: 8, bytesPerRow: 0, space: rgb,
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { throw CocoaError(.coderInvalidValue) }
        context.drawLinearGradient(gradient, start: CGPoint(x: 0, y: canvas.height),
                                   end: CGPoint(x: canvas.width, y: 0), options: [])
        context.setShadow(offset: CGSize(width: 0, height: -8), blur: 20, color: CGColor(gray: 0, alpha: 0.23))
        let origin = CGPoint(x: ((canvas.width - rect.width) / 2).rounded(), y: canvas.height - rect.height)
        context.draw(image, in: CGRect(origin: origin, size: rect.size))
        guard let frame = context.makeImage() else { throw CocoaError(.coderInvalidValue) }
        frames.append((frame, delay))
    }

    func save(_ name: String = "motion") throws {
        let url = URL(fileURLWithPath: "build/preview-\(name).gif")
        guard frames.count > 1, let gif = CGImageDestinationCreateWithURL(
            url as CFURL, UTType.gif.identifier as CFString, frames.count, nil
        ) else { throw CocoaError(.fileWriteUnknown) }
        CGImageDestinationSetProperties(gif, [kCGImagePropertyGIFDictionary: [
            kCGImagePropertyGIFLoopCount: 0
        ]] as CFDictionary)
        for (image, delay) in frames {
            CGImageDestinationAddImage(gif, image, [kCGImagePropertyGIFDictionary: [
                kCGImagePropertyGIFDelayTime: delay
            ]] as CFDictionary)
        }
        guard CGImageDestinationFinalize(gif) else { throw CocoaError(.fileWriteUnknown) }
    }
}
