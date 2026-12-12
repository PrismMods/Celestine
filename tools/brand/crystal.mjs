// Draws Celestine's crystal, the one on the PrismMods site, as flat facets: one opaque polygon per face, in the
// colour the site's glass has there. Writes docs/brand/celestine-mark.svg and celestine-mark-gray.svg (for light backgrounds);
// logo.py makes the rest from them. Run from the repo root: node tools/brand/crystal.mjs ../PrismWebsite/site.js
// A second path also writes Celestine Client's icon there (its icon.svg).
import { readFileSync, writeFileSync } from 'node:fs';

const src = readFileSync(process.argv[2], 'utf8');
// Only the geometry: the vector helpers through CRYSTALS, LIGHT, FOCAL, rotation and fit.
const cut = (from, to) => src.slice(src.indexOf(from), src.indexOf(to));
const { spec, LIGHT, FOCAL, rotation, fit, sub, dot, unit, add, scale, mean } = new Function(
  `${cut('const sub =', '// Turns a crystal:')}${cut('const rotation =', '// One program draws')}
  return { spec: CRYSTALS.celestine, LIGHT, FOCAL, rotation, fit, sub, dot, unit, add, scale, mean };`)();

const GEM = [0x78, 0xae, 0xda], BEHIND = [0x2a, 0x5f, 0x88]; // the glass, and what shows through it
const { mid, scale: S } = fit(spec), R = rotation(0, spec.pitch);
const turn = (p) => R.map((row) => dot(row, p)), eye = [0, 0, -FOCAL / S];
const mix = (a, b, t) => a.map((v, i) => v + (b[i] - v) * t), clamp = (x) => Math.min(1, Math.max(0, x));
const step = (a, b, x) => { const t = clamp((x - a) / (b - a)); return t * t * (3 - 2 * t); };

// The site's shader at a face's middle, front faces only, laid over BEHIND.
const shade = (n, at, tint) => {
  const v = unit(sub(eye, at)), facing = dot(n, v), lit = Math.max(dot(n, LIGHT), 0);
  const r = sub(scale(n, 2 * facing), v), glint = (to, k) => Math.max(dot(r, unit(to)), 0) ** k;
  const shown = 1.5 * glint([-0.5, 0.65, -0.55], 8) + 1.2 * glint([0.9, 0.1, -0.4], 30) + 0.8 * glint([-0.95, -0.1, -0.3], 40)
    + 0.4 * step(0.1, 0.8, r[1]) + 0.12 * step(-0.3, 0.2, r[1]) * (1 - step(0.2, 0.7, r[1]));
  const shine = Math.max(dot(n, unit(add(LIGHT, v))), 0) ** 48, grazing = (1 - Math.abs(facing)) ** 3;
  const mirror = (0.55 + 0.9 * grazing) * (1 - 0.45 * spec.milk);
  const white = spec.pale * (1 - 0.6 * tint) + 0.45 * lit ** 1.5 + 0.8 * shine + mirror * shown;
  const a = 0.22 + 0.34 * lit + 0.4 * shine + 0.35 * (1 - spec.milk) * grazing + 0.12 * tint + 0.28 * spec.milk + 0.5 * mirror * shown;
  return mix(BEHIND, mix(GEM, [255, 255, 255], clamp(white)), clamp(a));
};

// What a view of these crystals shows: the far ones first, each its front faces, fitted into a 256 square with 6 clear
// all round.
const view = (parts) => {
  const crystals = parts.map((part) => part.faces.map((f) => {
    const pts = f.pts.map((p) => turn(sub(p, mid))), n = turn(f.n), at = mean(pts);
    const xy = pts.map(([x, y, z]) => { const k = FOCAL / (FOCAL + z * S); return [x * k, -y * k]; });
    return { xy, n, at, rgb: shade(n, at, mean(f.tint.map((t) => [t, t, t]))[0]) };
  })).sort((a, b) => mean(b.map((f) => f.at))[2] - mean(a.map((f) => f.at))[2])
    .map((part) => part.filter((f) => dot(f.n, sub(eye, f.at)) > 0));
  const all = crystals.flat().flatMap((f) => f.xy), lo = [0, 1].map((k) => Math.min(...all.map((p) => p[k])));
  const hi = [0, 1].map((k) => Math.max(...all.map((p) => p[k]))), k = 244 / Math.max(hi[0] - lo[0], hi[1] - lo[1]);
  for (const f of crystals.flat()) f.xy = f.xy.map((p) => p.map((v, i) => 128 + (v - (lo[i] + hi[i]) / 2) * k));
  return crystals;
};

const facets = view(spec.parts).flat();
const path = (pts) => 'M' + pts.map((p) => p.map((v) => v.toFixed(1)).join(',')).join(' ') + 'Z', d = (f) => path(f.xy);
const hex = (c) => '#' + c.map((v) => Math.round(v).toString(16).padStart(2, '0')).join('');
const svg = (body) => `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256"><title>Celestine</title>${body}</svg>\n`;
// Each facet is stroked in its own colour, so no seam shows between two.
const draw = (colour) => `<g stroke-width="0.8" stroke-linejoin="round">${
  facets.map((f) => `<path fill="${hex(colour(f))}" stroke="${hex(colour(f))}" d="${d(f)}"/>`).join('')}</g>`;
const crystal = draw((f) => f.rgb);
writeFileSync('docs/brand/celestine-mark.svg', svg(crystal));
// In greys, spread from near black to a light grey so the white faces still show on a white page.
const light = ({ rgb }) => dot(rgb, [0.2126, 0.7152, 0.0722]), tones = facets.map(light), low = Math.min(...tones), high = Math.max(...tones);
writeFileSync('docs/brand/celestine-mark-gray.svg', svg(draw((f) => Array(3).fill(24 + (light(f) - low) / (high - low) * 176))));

// The icon: the crystal on the site's blue tile, with a long shadow falling down and to the left, on macOS's grid (an
// 824 square in 1024).
if (process.argv[3]) {
  const hull = (pts) => { // convex, by gift wrapping
    const out = []; let p = pts.reduce((a, b) => (b[0] < a[0] || (b[0] === a[0] && b[1] < a[1]) ? b : a));
    do {
      out.push(p);
      p = pts.reduce((q, c) => { const t = (q[0] - p[0]) * (c[1] - p[1]) - (q[1] - p[1]) * (c[0] - p[0]); return q === p || t < 0 ? c : q; }, p);
    } while (p !== out[0] && out.length <= pts.length);
    return out;
  };
  const shadow = facets.map((f) => path(hull([...f.xy, ...f.xy.map(([x, y]) => [x - 400, y + 400])]))).join('');
  writeFileSync(process.argv[3], `<svg xmlns="http://www.w3.org/2000/svg" width="1024" height="1024" viewBox="0 0 1024 1024"><title>Celestine Client</title>
<!-- Written by Celestine's tools/brand/crystal.mjs; icon.png is this at 1024 px. -->
<clipPath id="t"><rect x="100" y="100" width="824" height="824" rx="185"/></clipPath>
<g clip-path="url(#t)"><rect x="100" y="100" width="824" height="824" fill="#164364"/><rect x="116" y="116" width="792" height="792" rx="169" fill="#22577e"/>
<g transform="translate(512 506) scale(2.4) translate(-128 -128)"><path fill="#164364" d="${shadow}"/>${crystal}</g></g></svg>
`);
}
