// Draws an SVG into a transparent bitmap of <size> × <size> and writes it as PNG (docs/adr/0025 §1).
//   swift packaging/icons/rasterize.swift <svg> <size> <out.png>
// AppKit reads SVG and keeps the alpha channel. QuickLook, used before, put white in the rounded corners.
import AppKit

let arguments = CommandLine.arguments
guard arguments.count == 4, let size = Int(arguments[2]) else {
    FileHandle.standardError.write(Data("usage: rasterize.swift <svg> <size> <out.png>\n".utf8))
    exit(2)
}

guard let image = NSImage(contentsOf: URL(fileURLWithPath: arguments[1])) else {
    FileHandle.standardError.write(Data("rasterize.swift: cannot read \(arguments[1])\n".utf8))
    exit(1)
}

let bitmap = NSBitmapImageRep(
    bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8, samplesPerPixel: 4,
    hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
bitmap.size = NSSize(width: size, height: size)
NSGraphicsContext.saveGraphicsState()
NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: bitmap)
NSGraphicsContext.current!.imageInterpolation = .high
image.draw(in: NSRect(x: 0, y: 0, width: size, height: size), from: .zero, operation: .copy, fraction: 1)
NSGraphicsContext.restoreGraphicsState()
try bitmap.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: arguments[3]))
