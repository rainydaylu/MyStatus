import StatusDeckKit
import SwiftUI

/// AppKit positions windows in screen points. The panel, its named coordinate
/// spaces and its hit regions all use the same unscaled SwiftUI coordinates.
extension DeckInterface {
    func screenRect(_ rect: CGRect) -> CGRect {
        rect.applying(CGAffineTransform(scaleX: scale, y: scale))
    }

    func canvasRect(_ rect: CGRect) -> CGRect {
        rect.applying(CGAffineTransform(scaleX: 1 / scale, y: 1 / scale))
    }

    func canvasPoint(_ point: CGPoint) -> CGPoint {
        CGPoint(x: point.x / scale, y: point.y / scale)
    }

    func canvasSize(_ size: CGSize) -> CGSize {
        CGSize(width: size.width / scale, height: size.height / scale)
    }
}

extension View {
    /// Keep scroll limits and hit testing in the inner coordinate space while
    /// reserving the full, scaled size in the hosting view.
    func scaledWindow(_ interface: DeckInterface, size: CGSize) -> some View {
        let canvas = interface.canvasSize(size)
        return frame(width: canvas.width, height: canvas.height, alignment: .topLeading)
            .scaleEffect(interface.scale, anchor: .topLeading)
            .frame(width: size.width, height: size.height, alignment: .topLeading)
    }
}
