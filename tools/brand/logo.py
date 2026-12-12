"""Celestine's logo: the crystal from crystal.mjs beside the name in SUIT Bold, the menu's font, as outlines with
bevelled stroke ends and a four-point star over the i.

Reads docs/brand/celestine-mark.svg and celestine-mark-gray.svg (run crystal.mjs first). Writes celestine-logo.svg
(for dark backgrounds), celestine-logo-gray.svg (for light ones), and the menu header's copy of the crystal,
src/Celestine.Core/Menu/wordmark.rgba.z (width and height as two little-endian uint16, then deflated RGBA rows, top row
first); the header sets the name beside it itself. Needs rsvg-convert and, for the outlines, macOS's swift.
The font is the variable SUIT, since the "e" in vendor's SUIT-Bold.ttf has a kink that shows at this size.
Run from the repo root: python3 tools/brand/logo.py ../Quartz/QuartzWebsite/src/public/assets/fonts/SUIT-Variable.woff2
"""
import math, re, struct, subprocess, sys, zlib

TEXT, GEM = '#e6e6e6', '#8fc0ea'   # the menu's text colour; the crystal's, a little lighter
SIZE = 190   # the name's font size beside a 256-tall crystal
STAR, WAIST = 23, 2.6   # the star's rays, and how wide it stays between them

# Prints the name's cap height, its right edge and its outline, baseline at 0, y down.
OUTLINE = '''
import CoreText
import Foundation
let a = CommandLine.arguments, url = URL(fileURLWithPath: a[1]) as CFURL
let suit = (CTFontManagerCreateFontDescriptorsFromURL(url) as! [CTFontDescriptor])[0]
let bold = CTFontDescriptorCreateCopyWithVariation(suit, 0x77676874 as CFNumber, 700) // wght
let font = CTFontCreateWithFontDescriptor(bold, Double(a[2])!, nil)
let text = NSAttributedString(string: "Celestine", attributes: [NSAttributedString.Key(kCTFontAttributeName as String): font])
let path = CGMutablePath()
for run in CTLineGetGlyphRuns(CTLineCreateWithAttributedString(text)) as! [CTRun] {
    let n = CTRunGetGlyphCount(run)
    var glyphs = [CGGlyph](repeating: 0, count: n), at = [CGPoint](repeating: .zero, count: n)
    CTRunGetGlyphs(run, CFRange(), &glyphs); CTRunGetPositions(run, CFRange(), &at)
    for i in 0..<n { if let g = CTFontCreatePathForGlyph(font, glyphs[i], nil) { path.addPath(g, transform: CGAffineTransform(a: 1, b: 0, c: 0, d: -1, tx: at[i].x, ty: 0)) } }
}
var d = ""
path.applyWithBlock { e in
    let (kind, n): (String, Int) = [.moveToPoint: ("M", 1), .addLineToPoint: ("L", 1), .addQuadCurveToPoint: ("Q", 2), .addCurveToPoint: ("C", 3)][e.pointee.type] ?? ("Z", 0)
    d += kind + (0..<n).map { String(format: "%.1f,%.1f", e.pointee.points[$0].x, e.pointee.points[$0].y) }.joined(separator: " ")
}
print(CTFontGetCapHeight(font), path.boundingBoxOfPath.maxX, d, separator: "|")
'''
cap, right, name = subprocess.run(['swift', '-', sys.argv[1], str(SIZE)], input=OUTLINE, capture_output=True, text=True, check=True).stdout.strip().split('|')

def bevel(d, cut):
    """The outline d with each straight stroke's upper left and lower right corner cut off, so the cuts all run one way,
    like light across the crystal's facets; round letters keep their ends. cut is how far along the corner's sides. Also
    returns the star that takes the place of the i's dot."""
    def corner(a, b):  # between side a and the next, b: is it one to cut?
        if len(a) + len(b) > 4 or min(math.dist(*a), math.dist(*b)) < 3: return False
        u, v = [[(q[1][k] - q[0][k])/math.dist(*q) for k in (0, 1)] for q in (a, b)]
        return u[0]*v[1] - u[1]*v[0] > 0.5 and (u[0] - v[0])*(u[1] - v[1]) > 0
    def along(p, q): return tuple(a + (b - a)*cut/math.dist(p, q) for a, b in zip(p, q))
    out = ''
    for part in d.split('Z')[:-1]:
        pen, sides = None, []
        for kind, nums in re.findall(r'([MLQ])([^MLQ]*)', part):
            v = [float(x) for x in re.findall(r'-?[\d.]+', nums)]; pts = list(zip(v[::2], v[1::2]))
            if pen and math.dist(pen, pts[-1]) > 0.05: sides.append([pen] + pts)
            pen = pts[-1]
        if math.dist(pen, sides[0][0]) > 0.05: sides.append([pen, sides[0][0]])
        if len(sides) == 8 and all(len(q) == 3 for q in sides):
            x, y = [(min(q[0][k] for q in sides) + max(q[0][k] for q in sides))/2 for k in (0, 1)]
            rays = [(x + STAR*a, y + STAR*b, x + WAIST*(a - b), y + WAIST*(b + a)) for a, b in ((0, -1), (1, 0), (0, 1), (-1, 0))]
            star = 'M%.1f,%.1f' % rays[0][:2] + ''.join('Q%.1f,%.1f %.1f,%.1f' % (*a[2:], *b[:2]) for a, b in zip(rays, rays[1:] + rays[:1])) + 'Z'
            continue
        cuts = [corner(a, b) for a, b in zip(sides[-1:] + sides, sides)]
        for k, q in enumerate(sides):
            start, end = along(*q) if cuts[k] else q[0], along(q[1], q[0]) if cuts[(k + 1) % len(sides)] else q[-1]
            if k == 0 or cuts[k]: out += 'ML'[k > 0] + '%.1f,%.1f' % start
            out += 'LQ'[len(q) - 2] + ' '.join('%.1f,%.1f' % p for p in [*q[1:-1], end])
        out += 'Z'
    return out, star
name, star = bevel(name, 13)

def logo(ink, accent, mark):
    """Crystal and name side by side on a 256-tall canvas, the capital centred on it."""
    body = open(f'docs/brand/{mark}.svg').read().split('</title>')[1].removesuffix('</svg>\n')
    return 300 + float(right) + 6, f'{body}<g transform="translate(300 {128 + float(cap)/2:.1f})"><path fill="{ink}" d="{name}"/><path fill="{accent}" d="{star}"/></g>'

def svg(w, h, body): return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w:.0f} {h}" width="{w:.0f}" height="{h}"><title>Celestine</title>{body}</svg>\n'
w, body = logo(TEXT, GEM, 'celestine-mark'); open('docs/brand/celestine-logo.svg', 'w').write(svg(w, 256, body))
w, black = logo('#000', '#000', 'celestine-mark-gray'); open('docs/brand/celestine-logo-gray.svg', 'w').write(svg(w, 256, black))

def png_rgba(data):
    """The pixels of rsvg-convert's PNG: 8-bit RGBA, not interlaced."""
    pos, w, h, idat = 8, 0, 0, b''
    while pos < len(data):
        n, kind = struct.unpack('>I4s', data[pos:pos+8]); body = data[pos+8:pos+8+n]; pos += 12 + n
        if kind == b'IHDR':
            w, h, depth, ctype, _, _, lace = struct.unpack('>IIBBBBB', body)
            assert (depth, ctype, lace) == (8, 6, 0), (depth, ctype, lace)
        elif kind == b'IDAT': idat += body
    raw, rows, stride, prev = zlib.decompress(idat), [], w * 4, bytearray(w * 4)
    for y in range(h):
        f, line = raw[y*(stride+1)], bytearray(raw[y*(stride+1)+1:(y+1)*(stride+1)])
        for i in range(stride):
            a = line[i-4] if i >= 4 else 0; b = prev[i]; c = prev[i-4] if i >= 4 else 0
            if f == 1: line[i] = (line[i] + a) & 255
            elif f == 2: line[i] = (line[i] + b) & 255
            elif f == 3: line[i] = (line[i] + (a + b) // 2) & 255
            elif f == 4:
                p = a + b - c; pa, pb, pc = abs(p-a), abs(p-b), abs(p-c)
                line[i] = (line[i] + (a if pa <= pb and pa <= pc else b if pb <= pc else c)) & 255
        rows.append(bytes(line)); prev = line
    return w, h, rows

# The menu's copy: 512 pixels tall, for the loading screen's mark at the largest UI scale (64 × 3); drawn smaller with mipmaps.
png = subprocess.run(['rsvg-convert', '-h', '512', '-'], input=open('docs/brand/celestine-mark.svg').read().encode(), capture_output=True, check=True).stdout
w, h, rows = png_rgba(png)
open('src/Celestine.Core/Menu/wordmark.rgba.z', 'wb').write(struct.pack('<HH', w, h) + zlib.compress(b''.join(rows), 9)[2:-4])
print(f'logo {w}x{h}')
