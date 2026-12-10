// Makes every app icon from the one logo, design/app-icon.png, so both apps show the same mark:
//   swift design/make-platform-icons.swift
// Writes:
//   mac/Resources/AppIcon.icns           Dock, Finder, About, notifications
//   mac/Resources/MenuIcon.png           menu bar (the logo's earbuds and arc as a template image)
//   windows/Assets/SoundBaton.ico         exe, taskbar, title bar, tray, Settings › Apps
//   windows/Assets/icon.png              in-app logo on Windows
// The Windows files use the logo tile without the macOS margin, as Windows icons fill their square.
import AppKit

let master = "design/app-icon.png"
guard let src = NSBitmapImageRep(data: try Data(contentsOf: URL(fileURLWithPath: master))) else { fatalError("can't read \(master)") }

// The tile's bounds (where the logo is solid), measured once.
var minX = src.pixelsWide, minY = src.pixelsHigh, maxX = 0, maxY = 0
for y in 0..<src.pixelsHigh { for x in 0..<src.pixelsWide where src.colorAt(x: x, y: y)!.alphaComponent > 0.5 {
    minX = min(minX, x); maxX = max(maxX, x); minY = min(minY, y); maxY = max(maxY, y) } }
let side = max(maxX - minX, maxY - minY) + 1
let tile = NSRect(x: minX, y: src.pixelsHigh - minY - side, width: side, height: side)   // AppKit: origin bottom-left
let full = NSImage(size: NSSize(width: src.pixelsWide, height: src.pixelsHigh)); full.addRepresentation(src)

func render(_ px: Int, from: NSRect = .zero, _ draw: ((NSRect) -> Void)? = nil) -> Data {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: px, pixelsHigh: px, bitsPerSample: 8, samplesPerPixel: 4,
                               hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    NSGraphicsContext.current!.imageInterpolation = .high
    let r = NSRect(x: 0, y: 0, width: px, height: px)
    if let draw { draw(r) } else { full.draw(in: r, from: from, operation: .copy, fraction: 1) }
    NSGraphicsContext.restoreGraphicsState()
    return rep.representation(using: .png, properties: [:])!
}

// macOS .icns: the master as is (it already follows the macOS icon grid).
let iconset = URL(fileURLWithPath: NSTemporaryDirectory()).appendingPathComponent("SoundBaton.iconset")
try? FileManager.default.removeItem(at: iconset)
try FileManager.default.createDirectory(at: iconset, withIntermediateDirectories: true)
let whole = NSRect(x: 0, y: 0, width: src.pixelsWide, height: src.pixelsHigh)
for s in [16, 32, 128, 256, 512] {
    try render(s, from: whole).write(to: iconset.appendingPathComponent("icon_\(s)x\(s).png"))
    try render(s * 2, from: whole).write(to: iconset.appendingPathComponent("icon_\(s)x\(s)@2x.png"))
}
let p = Process(); p.executableURL = URL(fileURLWithPath: "/usr/bin/iconutil")
p.arguments = ["-c", "icns", iconset.path, "-o", "mac/Resources/AppIcon.icns"]; try p.run(); p.waitUntilExit()

// Windows .ico: PNG frames of the tile, every size Windows asks for.
let sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
let frames = sizes.map { render($0, from: tile) }
var ico = Data([0, 0, 1, 0, UInt8(sizes.count), 0])
var offset = 6 + 16 * sizes.count
for (s, f) in zip(sizes, frames) {
    var e = Data([UInt8(s == 256 ? 0 : s), UInt8(s == 256 ? 0 : s), 0, 0, 1, 0, 32, 0])
    withUnsafeBytes(of: UInt32(f.count).littleEndian) { e.append(contentsOf: $0) }
    withUnsafeBytes(of: UInt32(offset).littleEndian) { e.append(contentsOf: $0) }
    ico.append(e); offset += f.count
}
frames.forEach { ico.append($0) }
try ico.write(to: URL(fileURLWithPath: "windows/Assets/SoundBaton.ico"))
try frames.last!.write(to: URL(fileURLWithPath: "windows/Assets/icon.png"))

// Menu bar: the logo's white earbuds and arc as a black-on-clear template, 18 pt tall at 2x.
let tilePx = NSBitmapImageRep(data: render(512, from: tile))!
let mask = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: 512, pixelsHigh: 512, bitsPerSample: 8, samplesPerPixel: 4,
                            hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
var bx0 = 512, by0 = 512, bx1 = 0, by1 = 0
for y in 0..<512 { for x in 0..<512 {
    let c = tilePx.colorAt(x: x, y: y)!.usingColorSpace(.deviceRGB)!
    let white = min(c.redComponent, c.greenComponent, c.blueComponent)          // the blue tile is low in red
    let a = max(0, min(1, (white - 0.45) / 0.3)) * c.alphaComponent
    mask.setColor(NSColor(deviceRed: 0, green: 0, blue: 0, alpha: a), atX: x, y: y)
    if a > 0.3 { bx0 = min(bx0, x); bx1 = max(bx1, x); by0 = min(by0, y); by1 = max(by1, y) }
} }
let maskImg = NSImage(size: NSSize(width: 512, height: 512)); maskImg.addRepresentation(mask)
let bw = bx1 - bx0 + 1, bh = by1 - by0 + 1, bs = max(bw, bh)
let crop = NSRect(x: bx0 - (bs - bw) / 2, y: 512 - by1 - 1 - (bs - bh) / 2, width: bs, height: bs)
let menu = render(36) { r in maskImg.draw(in: r, from: crop, operation: .copy, fraction: 1) }
try menu.write(to: URL(fileURLWithPath: "mac/Resources/MenuIcon.png"))
print("icons written from \(master) (tile \(side) px)")
