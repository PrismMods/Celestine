"""Celestine's logo: the orbit C, a thin ring open at the upper right with a four-point star riding through the gap
(ADOFAI's planets orbit), beside the name in round lowercase letters whose free ends are sharp: curve ends narrow to
needle points, stem ends are sliced on one 45-degree facet.

Writes docs/brand/celestine-mark.svg (the symbol), celestine-logo.svg (symbol and name, for dark backgrounds),
celestine-logo-black.svg (one colour), and the menu header's copy of the symbol, src/Celestine.Core/Menu/wordmark.rgba.z
(width and height as two little-endian uint16, then deflated RGBA rows, top row first); for now the header sets the
name beside it in the menu's own font. Needs rsvg-convert.
Run from the repo root: python3 tools/brand/logo.py
"""
import math, struct, subprocess, zlib

TEXT, STAR = '#e6e6e6', '#8ab4f8'   # the menu's text and accent

def pol(cx, cy, r, a):
    a = math.radians(a); return (cx + r*math.cos(a), cy + r*math.sin(a))
def poly(pts): return 'M' + ' L'.join(f'{x:.2f},{y:.2f}' for x, y in pts) + ' Z'
def arc(cx, cy, rx, ry, a0, a1, n=64):  # degrees, y down (-90 is up)
    return [(cx + rx*math.cos(math.radians(a0 + (a1-a0)*k/n)), cy + ry*math.sin(math.radians(a0 + (a1-a0)*k/n))) for k in range(n+1)]

def sparkle(cx, cy, r, slim=0.1):
    """Four slim points; the sides curve in to a small waist, so the points read as rays."""
    pts = []
    for k in range(4): pts += [pol(cx, cy, r, k*90 - 90), pol(cx, cy, slim*r, k*90 - 45)]
    d = f'M{pts[0][0]:.2f},{pts[0][1]:.2f}'
    for k in range(4):
        c, n = pts[2*k+1], pts[(2*k+2) % 8]; d += f' Q{c[0]:.2f},{c[1]:.2f} {n[0]:.2f},{n[1]:.2f}'
    return d + ' Z'

# ---- the symbol, on a 256 square ----
def symbol(ink, star):
    cx, cy, r, sw = 124, 134, 90, 13   # sw: the letters' stroke at the lockup's size
    # The ring from -62 round to -338 degrees; at each end the outer edge runs 14 degrees on past the inner: a sliced point.
    outer = arc(cx, cy, r + sw/2, r + sw/2, -62 + 14, -338 - 14, 96)
    inner = arc(cx, cy, r - sw/2, r - sw/2, -338, -62, 96)
    return f'<path fill="{ink}" d="{poly(outer + inner)}"/><path fill="{star}" d="{sparkle(*pol(cx, cy, r, -28), 44)}"/>'

# ---- the name: baseline 100, x-height top 40, ascender top 18, stroke 6.5 ----
W, B, X, ASC = 6.5, 100.0, 40.0, 18.0
h = W/2
FACET = (math.cos(math.radians(45)), -math.sin(math.radians(45)))   # the one cut direction, rising right
TAPER = 20      # how far a curve end narrows to its point
OV = 1.0        # round letters overshoot the x-height and baseline
shapes = []

def unit(a, b):
    d = math.dist(a, b); return ((b[0]-a[0])/d, (b[1]-a[1])/d)
def meet(p, u, q, v):
    """Where the line p+s*u meets q+t*v."""
    s = ((q[0]-p[0])*v[1] - (q[1]-p[1])*v[0]) / (u[0]*v[1] - u[1]*v[0])
    return (p[0] + u[0]*s, p[1] + u[1]*s)

def stroke(pts, end0='cut', end1='cut'):
    """A W-wide stroke along pts. An end is 'cut' (sliced along FACET), 'point' (narrows to a needle over TAPER) or
    'flat' (square, where strokes join)."""
    q = [pts[0]]
    for p in pts[1:]:
        if math.dist(p, q[-1]) > 1e-6: q.append(p)
    run = [0.0]
    for a, b in zip(q, q[1:]): run.append(run[-1] + math.dist(a, b))
    def width(k):
        w = W
        for end, d in ((end0, run[k]), (end1, run[-1] - run[k])):
            if end == 'point' and d < TAPER: w *= math.sin(d / TAPER * math.pi / 2) ** 0.8   # round shoulder, needle tip
        return w
    left, right = [], []
    for k, p in enumerate(q):
        u = unit(q[max(k-1, 0)], q[min(k+1, len(q)-1)]); n = (-u[1], u[0]); w = width(k) / 2
        left.append((p[0] + n[0]*w, p[1] + n[1]*w)); right.append((p[0] - n[0]*w, p[1] - n[1]*w))
    for end, i in ((end0, 0), (end1, -1)):
        if end != 'cut': continue
        p = q[i]; u = unit(q[0], q[1]) if i == 0 else unit(q[-2], q[-1]); n = (-u[1], u[0])
        f = FACET if abs(u[0]*FACET[1] - u[1]*FACET[0]) > 0.5 else (FACET[1], -FACET[0])   # never cut nearly along the stroke
        left[i] = meet((p[0] + n[0]*h, p[1] + n[1]*h), u, p, f)
        right[i] = meet((p[0] - n[0]*h, p[1] - n[1]*h), u, p, f)
    shapes.append(poly(left + right[::-1]))

def seg(p, q, n=12): return [(p[0] + (q[0]-p[0])*k/n, p[1] + (q[1]-p[1])*k/n) for k in range(n+1)]
xr = (B - X)/2 - h + OV   # a bowl's radius to the stroke's centre

def c_(x):
    cx, cy = x + xr + h, (X + B)/2
    stroke(arc(cx, cy, xr, xr, -50, -310), 'point', 'point'); return 2*xr + W - xr*0.3
def e_(x):
    cx, cy = x + xr + h, (X + B)/2
    stroke(seg((cx - xr, cy), (cx + xr, cy)), 'flat', 'flat')
    stroke(arc(cx, cy, xr, xr, 14, -312), 'flat', 'point'); return 2*xr + W - xr*0.12
def l_(x): stroke(seg((x + h, ASC - OV), (x + h, B))); return W
def s_(x):
    top, bot = X + h - OV, B - h + OV; hg = bot - top; ru = hg*0.235; rl = hg/2 - ru; k = 1.12   # upper bowl the smaller
    cx = x + rl*k + h
    stroke(arc(cx, top + ru, ru*k, ru, -32, -270, 48) + arc(cx, bot - rl, rl*k, rl, -90, 148, 56)[1:], 'point', 'point')
    return 2*rl*k + W
def t_(x):
    sx, hr = x + h + 6, 9
    stroke(seg((sx, X - 16), (sx, B - h - hr)) + arc(sx + hr, B - h - hr, hr, hr, 180, 90, 24)[1:] + seg((sx + hr, B - h), (sx + hr + 4, B - h))[1:], 'cut', 'point')
    stroke(seg((sx - 7, X + h), (sx + 8, X + h))); return 6 + h + hr + 7
def i_(x):
    stroke(seg((x + h, X), (x + h, B)))
    cy = X - W*0.9 - 4   # a faceted tittle: a diamond
    shapes.append(poly([(x + h, cy - W*0.9), (x + h + W*0.7, cy), (x + h, cy + W*0.9), (x + h - W*0.7, cy)])); return W
def n_(x):
    sx, rr = x + h, xr*0.95
    stroke(seg((sx, X), (sx, B)))
    stroke(seg((sx, X + h + rr + 6), (sx, X + h + rr)) + arc(sx + rr, X + h + rr, rr, rr, 180, 360, 40)[1:] + seg((sx + 2*rr, X + h + rr), (sx + 2*rr, B))[1:], 'flat', 'cut')
    return 2*rr + W

# Optical spacing: the gap between two letters by their facing sides, straight (s), round (o) or open (c).
SIDES = {'c': 'oc', 'e': 'oc', 'l': 'ss', 's': 'oo', 't': 'sc', 'i': 'ss', 'n': 'ss'}
SPACE = {'ss': 12, 'so': 9.6, 'os': 9.6, 'oo': 7.4, 'cs': 8.6, 'co': 6.6, 'sc': 10.2, 'oc': 7.2, 'cc': 6}
LETTER = {'c': c_, 'e': e_, 'l': l_, 's': s_, 't': t_, 'i': i_, 'n': n_}
x = 0.0
for k, ch in enumerate('celestine'):
    x += LETTER[ch](x)
    if k < 8: x += SPACE[SIDES[ch][1] + SIDES['celestine'[k+1]][0]]
NAME_W = x

def logo(ink, star):
    """Symbol and name side by side on a 256-tall canvas: the name's ascender height is 62% of the symbol's, centred on it."""
    k = 256*0.62/(B - ASC); y0 = 128 - (ASC + B)/2*k; x0 = 256*1.12
    name = ''.join(f'<path fill="{ink}" d="{d}"/>' for d in shapes)
    w = x0 + (NAME_W + xr*0.12 + 4)*k  # the last e's bowl runs past its advance
    return w, f'{symbol(ink, star)}<g transform="translate({x0:.2f} {y0:.2f}) scale({k:.4f})">{name}</g>'

def svg(w, h, body): return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w:.0f} {h}" width="{w:.0f}" height="{h}"><title>Celestine</title>{body}</svg>\n'
open('docs/brand/celestine-mark.svg', 'w').write(svg(256, 256, symbol(TEXT, STAR)))
w, body = logo(TEXT, STAR); open('docs/brand/celestine-logo.svg', 'w').write(svg(w, 256, body))
w, black = logo('#000', '#000'); open('docs/brand/celestine-logo-black.svg', 'w').write(svg(w, 256, black))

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
