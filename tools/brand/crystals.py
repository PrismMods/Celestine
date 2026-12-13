"""The Prism mods' crystals and icons, the buttons that open their menus from Celestine's: the PrismMods site's own WebGL
glass, or an outline like the site's mark, on a clear background. Writes src/Celestine.Core/Menu/crystals.rgba.z: deflated RGBA squares of SIZE, top row first, one
under another in the order of MODS (PrismMod.Crystal counts them). Needs macOS's swift, for a web view to draw in.
Run from the repo root: python3 tools/brand/crystals.py ../PrismWebsite/site.js [preview.png]
"""
import base64, json, subprocess, sys, zlib

SIZE = 160
# The site's crystal and its colour there, from red to purple. Then the mods without one, which the menu shows smaller, drawn
# as the site's own mark is (its favicon.svg): a thin white outline on a 32 x 32 grid, with one lit edge in the site's colours.
MODS = [
    ('CRYSTALS.quartz', '#e5484d'),  # its logo's red, as on its page
    ('CRYSTALS.topaz', '#f0703c'),
    ('CRYSTALS.sapphire', '#3a6ff0'),
    ('CRYSTALS.amethyst', '#8b5cf6'),
    # CamDisplay: a camera, its lens lit.
    ('{fill: "M1.5 7 20 7 20 25 1.5 25ZM3.5 23 18 23 18 9 3.5 9ZM18 12.5 30.5 6.4 28.5 9.6 20 13.75ZM30.5 25.6 18 19.5 20 18.25 28.5 22.4Z", lit: "M30.5 6.4 30.5 25.6 28.5 22.4 28.5 9.6Z", from: [30.5, 6.4], to: [30.5, 25.6]}', '#f1f2f5'),
    # Facet: a cut gem.
    ('{fill: "M16 30 1 12.5 9 3.5 23 3.5 31 12.5 28.35 12.52 22.1 5.5 9.9 5.5 3.65 12.52 16 26.93ZM2.5 11.5 28.3 11.5 28.3 13.5 2.5 13.5Z", lit: "M31 12.5 16 30 16 26.93 28.35 12.52Z", from: [31, 12.5], to: [16, 30]}', '#f1f2f5'),
]

PAGE = '''<body><script>
onerror = (e, _, line) => { document.title = `${e} (line ${line})`; };
</script><script>
const matchMedia = () => ({ matches: true }); // drawn once, turned as on the logos
%(site)s
const BIG = %(size)d * 4, canvas = (n) => Object.assign(document.createElement('canvas'), { width: n, height: n });
const out = canvas(%(size)d), to = out.getContext('2d', { willReadFrequently: true });
const shots = [%(mods)s].map(([spec, gem]) => {
  const el = canvas(BIG);
  el.style.cssText = `position:absolute;width:${BIG / devicePixelRatio}px;height:${BIG / devicePixelRatio}px;--ink:#e6e6e6;--is-dark:1;--gem:${gem}`;
  document.body.append(el);
  const flat = canvas(BIG), f = flat.getContext('2d');
  if (spec.fill) {
    f.scale(BIG / 32, BIG / 32);
    f.fillStyle = gem;
    f.fill(new Path2D(spec.fill));
    f.fillStyle = f.createLinearGradient(...spec.from, ...spec.to);
    ['#e8a3b4', '#f0703c', '#78aeda', '#3a6ff0', '#8b5cf6'].forEach((c, i) => f.fillStyle.addColorStop(i / 4, c));
    f.fill(new Path2D(spec.lit));
  } else {
    drawCrystal(el, spec);
    f.drawImage(el, 0, 0);
  }
  // Every crystal as large as the square lets it be, whatever its shape.
  const px = f.getImageData(0, 0, BIG, BIG).data;
  let x0 = BIG, y0 = BIG, x1 = 0, y1 = 0;
  for (let i = 3; i < px.length; i += 4) if (px[i] > 24) {
    const x = (i >> 2) %% BIG, y = (i >> 2) / BIG | 0;
    x0 = Math.min(x0, x); x1 = Math.max(x1, x); y0 = Math.min(y0, y); y1 = Math.max(y1, y);
  }
  const w = x1 - x0 + 1, h = y1 - y0 + 1, k = (%(size)d - 4) / Math.max(w, h);
  to.clearRect(0, 0, out.width, out.width);
  to.imageSmoothingQuality = 'high';
  to.drawImage(flat, x0, y0, w, h, (out.width - w * k) / 2, (out.width - h * k) / 2, w * k, h * k);
  return [btoa(Array.from(to.getImageData(0, 0, out.width, out.width).data, (b) => String.fromCharCode(b)).join('')), out.toDataURL()];
});
document.title = JSON.stringify(shots);
</script>'''

SWIFT = '''
import Cocoa
import WebKit
class Done: NSObject, WKNavigationDelegate {
    func webView(_ v: WKWebView, didFinish n: WKNavigation!) {
        v.evaluateJavaScript("document.title") { r, e in print(r as? String ?? "\\(String(describing: e))"); exit(0) }
    }
}
_ = NSApplication.shared
let done = Done(), view = WKWebView(frame: NSRect(x: 0, y: 0, width: 800, height: 800))
view.navigationDelegate = done
view.loadHTMLString(try! String(contentsOfFile: CommandLine.arguments[1], encoding: .utf8), baseURL: nil)
RunLoop.main.run(until: Date(timeIntervalSinceNow: 60))
exit(1)
'''

if __name__ == '__main__':
    import tempfile
    src = open(sys.argv[1], encoding='utf-8').read()
    site = src[src.index('const rgb ='):src.index("document.querySelectorAll('.gem[data-crystal]')")]
    mods = ', '.join(f'[{spec}, "{gem}"]' for spec, gem in MODS)
    with tempfile.NamedTemporaryFile('w', suffix='.html', encoding='utf-8') as page:
        page.write(PAGE % {'site': site, 'size': SIZE, 'mods': mods}); page.flush()
        got = subprocess.run(['swift', '-', page.name], input=SWIFT, capture_output=True, text=True)
    assert got.stdout.startswith('[['), (got.stdout[:300], got.stderr[-600:])
    shots = json.loads(got.stdout)
    rgba = b''.join(base64.b64decode(raw) for raw, _ in shots)
    assert len(rgba) == len(MODS) * SIZE * SIZE * 4 and all(any(rgba[i * SIZE * SIZE * 4 + 3:(i + 1) * SIZE * SIZE * 4:4]) for i in range(len(MODS)))
    z = zlib.compressobj(9, zlib.DEFLATED, -15)
    data = z.compress(rgba) + z.flush()
    open('src/Celestine.Core/Menu/crystals.rgba.z', 'wb').write(data)
    print(len(MODS), 'crystals,', len(data), 'bytes')
    if len(sys.argv) > 2:
        json.dump([url for _, url in shots], open(sys.argv[2], 'w'))
