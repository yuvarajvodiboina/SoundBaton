// Makes the Windows setup wizard's pictures from the logo, in place of Inno Setup's stock artwork:
//   swift design/make-setup-images.swift
// Writes (BMP, as Inno Setup wants; 100% and 200% sizes):
//   installer/windows/wizard.bmp, wizard@2x.bmp   the tall picture on the Welcome and Finish pages
//   installer/windows/small.bmp, small@2x.bmp     the corner picture on the other pages
import AppKit

let logo = NSImage(contentsOfFile: "design/app-icon.png")!
let paperTop = NSColor(srgbRed: 246 / 255, green: 245 / 255, blue: 241 / 255, alpha: 1)
let paperBottom = NSColor(srgbRed: 234 / 255, green: 232 / 255, blue: 226 / 255, alpha: 1)

func bmp(_ w: Int, _ h: Int, _ path: String, draw: (NSRect) -> Void) {
    // Draw in RGBA (what a graphics context needs), then copy into a plain 24-bit picture for the BMP.
    let rgba = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: w, pixelsHigh: h, bitsPerSample: 8,
                                samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                                colorSpaceName: .deviceRGB, bytesPerRow: w * 4, bitsPerPixel: 32)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rgba)
    NSGraphicsContext.current?.imageInterpolation = .high
    draw(NSRect(x: 0, y: 0, width: w, height: h))
    NSGraphicsContext.restoreGraphicsState()
    // A classic bottom-up 24-bit BMP, written by hand (AppKit writes top-down ones, which some readers refuse).
    let row = (w * 3 + 3) & ~3, size = 54 + row * h
    var out = Data(count: size)
    func put32(_ v: Int, _ at: Int) { for k in 0..<4 { out[at + k] = UInt8((v >> (8 * k)) & 0xFF) } }
    out[0] = 0x42; out[1] = 0x4D; put32(size, 2); put32(54, 10)
    put32(40, 14); put32(w, 18); put32(h, 22); out[26] = 1; out[28] = 24; put32(row * h, 34)
    put32(2835, 38); put32(2835, 42)
    let src = rgba.bitmapData!
    for y in 0..<h { for x in 0..<w {
        let s = (y * w + x) * 4, d = 54 + (h - 1 - y) * row + x * 3
        out[d] = src[s + 2]; out[d + 1] = src[s + 1]; out[d + 2] = src[s]   // BGR
    } }
    try! out.write(to: URL(fileURLWithPath: path))
}

for scale in [1, 2] {
    let s = CGFloat(scale), suffix = scale == 1 ? "" : "@2x"
    // Tall picture: the paper background of the Mac disk image, the logo, the name.
    bmp(164 * scale, 314 * scale, "installer/windows/wizard\(suffix).bmp") { r in
        NSGradient(starting: paperTop, ending: paperBottom)!.draw(in: r, angle: -90)
        let side = 112 * s
        logo.draw(in: NSRect(x: (r.width - side) / 2, y: r.height - 60 * s - side, width: side, height: side))
        let name = NSAttributedString(string: "SoundBaton", attributes: [
            .font: NSFont.systemFont(ofSize: 17 * s, weight: .semibold),
            .foregroundColor: NSColor(srgbRed: 0.12, green: 0.12, blue: 0.13, alpha: 1)])
        let size = name.size()
        name.draw(at: NSPoint(x: (r.width - size.width) / 2, y: r.height - 60 * s - side - 14 * s - size.height))
    }
    // Corner picture: the logo on white (the page header is white).
    bmp(55 * scale, 55 * scale, "installer/windows/small\(suffix).bmp") { r in
        NSColor.white.setFill(); r.fill()
        logo.draw(in: r.insetBy(dx: 2 * s, dy: 2 * s))
    }
}
print("wrote installer/windows/wizard.bmp, wizard@2x.bmp, small.bmp, small@2x.bmp")
