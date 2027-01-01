import SwiftUI

/// 真页面画出来的像素，用来比两张图。
struct Pixels {
    let width: Int, height: Int, bytes: [UInt8]
    /// 同一张图，进程里头几次画出来渐变底色会差 1 到 2 级；字变了差得多，所以差 4 级以内算一样。
    private static let noise = 4

    /// 不一样的那块；一样就是 nil。
    func changed(_ other: Pixels) -> CGRect? {
        precondition(width == other.width && height == other.height)
        var x0 = width, x1 = -1, y0 = height, y1 = -1
        bytes.withUnsafeBufferPointer { a in other.bytes.withUnsafeBufferPointer { b in
            for y in 0..<height {
                let row = y * width * 4
                if memcmp(a.baseAddress! + row, b.baseAddress! + row, width * 4) == 0 { continue }
                for i in 0..<width * 4 where abs(Int(a[row + i]) - Int(b[row + i])) > Self.noise {
                    x0 = min(x0, i / 4); x1 = max(x1, i / 4); y0 = min(y0, y); y1 = y
                }
            }
        } }
        return x1 < 0 ? nil : CGRect(x: x0, y: y0, width: x1 - x0 + 1, height: y1 - y0 + 1)
    }
    func same(_ other: Pixels) -> Bool { changed(other) == nil }
}

@MainActor func draw(_ view: some View) -> Pixels {
    let image = ImageRenderer(content: view).cgImage!, w = image.width, h = image.height
    var bytes = [UInt8](repeating: 0, count: w * h * 4)
    bytes.withUnsafeMutableBytes { buffer in
        let context = CGContext(data: buffer.baseAddress, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4, space: CGColorSpaceCreateDeviceRGB(),
                                bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        context.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
    }
    return Pixels(width: w, height: h, bytes: bytes)
}
