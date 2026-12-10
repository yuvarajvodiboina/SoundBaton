import AppKit
// icon2 <earbuds.png> <out.png> <canvas> <tile> <shadow 0/1>
let a = CommandLine.arguments
let buds = CGImageSourceCreateImageAtIndex(CGImageSourceCreateWithURL(URL(fileURLWithPath: a[1]) as CFURL, nil)!, 0, nil)!
let canvas = Int(a[3])!, tile = CGFloat(Double(a[4])!), shadow = a[5] == "1"
let cs = CGColorSpace(name: CGColorSpace.sRGB)!
let ctx = CGContext(data: nil, width: canvas, height: canvas, bitsPerComponent: 8, bytesPerRow: 0, space: cs, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
ctx.interpolationQuality = .high
let o = (CGFloat(canvas) - tile) / 2
let r = CGRect(x: o, y: o + (shadow ? tile * 0.01 : 0), width: tile, height: tile)
let path = CGPath(roundedRect: r, cornerWidth: tile * 0.225, cornerHeight: tile * 0.225, transform: nil)
func c(_ hex: UInt32, _ al: CGFloat = 1) -> CGColor { CGColor(srgbRed: CGFloat(hex >> 16 & 255)/255, green: CGFloat(hex >> 8 & 255)/255, blue: CGFloat(hex & 255)/255, alpha: al) }
if shadow {
  ctx.saveGState(); ctx.setShadow(offset: CGSize(width: 0, height: -tile * 0.012), blur: tile * 0.03, color: CGColor(gray: 0, alpha: 0.3))
  ctx.addPath(path); ctx.setFillColor(c(0x2F6BEF)); ctx.fillPath(); ctx.restoreGState()
}
ctx.saveGState(); ctx.addPath(path); ctx.clip()
// calm blue, lighter at the top
let g = CGGradient(colorsSpace: cs, colors: [c(0x5B9BFF), c(0x2563EB)] as CFArray, locations: [0, 1])!
ctx.drawLinearGradient(g, start: CGPoint(x: r.midX, y: r.maxY), end: CGPoint(x: r.midX, y: r.minY), options: [])
// thin arc linking the two earbuds
ctx.setStrokeColor(CGColor(gray: 1, alpha: 0.55)); ctx.setLineWidth(tile * 0.014); ctx.setLineCap(.round)
let arcY = r.minY + tile * 0.50
ctx.addArc(center: CGPoint(x: r.midX, y: arcY), radius: tile * 0.31, startAngle: .pi * 0.17, endAngle: .pi * 0.83, clockwise: false)
ctx.strokePath()
// earbuds, with a soft shadow so they lift off the blue
let bw = tile * 0.90
let br = CGRect(x: r.midX - bw/2, y: r.minY + tile * 0.01, width: bw, height: bw)
ctx.setShadow(offset: CGSize(width: 0, height: -tile * 0.012), blur: tile * 0.035, color: CGColor(gray: 0, alpha: 0.28))
ctx.draw(buds, in: br)
ctx.restoreGState()
ctx.addPath(path); ctx.setStrokeColor(CGColor(gray: 0, alpha: 0.12)); ctx.setLineWidth(max(1, tile / 512)); ctx.strokePath()
let dest = CGImageDestinationCreateWithURL(URL(fileURLWithPath: a[2]) as CFURL, "public.png" as CFString, 1, nil)!
CGImageDestinationAddImage(dest, ctx.makeImage()!, nil); CGImageDestinationFinalize(dest)
