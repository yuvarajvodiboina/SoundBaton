import AppKit
// small <out.png> <px>: simplified, pixel-aligned app icon for 16–24 px (title bar, tray, small lists)
let a = CommandLine.arguments
let px = Int(a[2])!, S = CGFloat(px)
let cs = CGColorSpace(name: CGColorSpace.sRGB)!
let ctx = CGContext(data: nil, width: px, height: px, bitsPerComponent: 8, bytesPerRow: 0, space: cs, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
func c(_ hex: UInt32, _ al: CGFloat = 1) -> CGColor { CGColor(srgbRed: CGFloat(hex >> 16 & 255)/255, green: CGFloat(hex >> 8 & 255)/255, blue: CGFloat(hex & 255)/255, alpha: al) }
let tile = CGRect(x: 0, y: 0, width: S, height: S)
let path = CGPath(roundedRect: tile, cornerWidth: S * 0.24, cornerHeight: S * 0.24, transform: nil)
ctx.saveGState(); ctx.addPath(path); ctx.clip()
let g = CGGradient(colorsSpace: cs, colors: [c(0x5B9BFF), c(0x2563EB)] as CFArray, locations: [0, 1])!
ctx.drawLinearGradient(g, start: CGPoint(x: 0, y: S), end: .zero, options: [])
ctx.restoreGState()
// two earbuds: round head + stem, mirrored; sizes snap to whole pixels
ctx.setFillColor(c(0xFFFFFF))
let head = (S * 0.30).rounded(), stemW = max(2, (S * 0.13).rounded()), stemH = (S * 0.36).rounded()
let top = S - (S * 0.20).rounded()                 // y of the top of the heads (CG origin is bottom-left)
let gap = max(1, (S * 0.08).rounded())
for side in [-1.0, 1.0] as [CGFloat] {
    let hx = side < 0 ? (S / 2 - gap / 2 - head) : (S / 2 + gap / 2)
    ctx.fillEllipse(in: CGRect(x: hx, y: top - head, width: head, height: head))
    // stem hangs from the outer side of each head
    let sx = side < 0 ? hx + head - stemW - (S * 0.04).rounded() : hx + (S * 0.04).rounded()
    let stem = CGRect(x: sx, y: top - head * 0.6 - stemH, width: stemW, height: stemH)
    ctx.addPath(CGPath(roundedRect: stem, cornerWidth: stemW / 2, cornerHeight: stemW / 2, transform: nil)); ctx.fillPath()
}
let dest = CGImageDestinationCreateWithURL(URL(fileURLWithPath: a[1]) as CFURL, "public.png" as CFString, 1, nil)!
CGImageDestinationAddImage(dest, ctx.makeImage()!, nil); CGImageDestinationFinalize(dest)
