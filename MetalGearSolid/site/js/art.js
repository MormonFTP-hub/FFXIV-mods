// Original artwork, drawn by code. Every series has its own abstract motif and three colours;
// every entry gets its own variation of it. Nothing here copies a game's logo, characters or art.

// a = the field, b and c = the shapes. All fields are dark enough for white text.
export const COLOURS = {
  mgs: ["#1f4434", "#7fc8a0", "#f1e3b8"],
  zoe: ["#16267a", "#4fb7ff", "#ff8a3c"],
  sonic: ["#1450c8", "#ffd02e", "#dcebff"],
  jak: ["#55287f", "#ff9d45", "#6fe0c8"],
  diablo: ["#741414", "#e9d7b8", "#e2572f"],
  sc: ["#17384f", "#5bb0e6", "#f2b33d"],
  ff14: ["#2b2f78", "#e6c36a", "#a9b4ff"],
  ff6: ["#58214c", "#f0b26a", "#e08bbd"],
  ff7: ["#0e4b48", "#55e0b4", "#d7f26a"],
  ffx: ["#0a567a", "#7fe0ee", "#ff9fb8"],
  chrono: ["#7e2d1e", "#f3c25b", "#45b8ad"],
};

function random(seed) {
  let h = 2166136261;
  for (const ch of seed) h = Math.imul(h ^ ch.charCodeAt(0), 16777619);
  return () => {
    h = Math.imul(h ^ (h >>> 15), h | 1);
    h ^= h + Math.imul(h ^ (h >>> 7), h | 61);
    return ((h ^ (h >>> 14)) >>> 0) / 4294967296;
  };
}
const n = (x) => Math.round(x * 10) / 10;
const at = (cx, cy, r, deg) => n(cx + r * Math.cos(deg * Math.PI / 180)) + " " + n(cy + r * Math.sin(deg * Math.PI / 180));
const range = (k) => Array.from({ length: k }, (_, i) => i);
const path = (d, fill, o = 1) => `<path d="${d}" fill="${fill}" opacity="${o}"/>`;
const ring = (cx, cy, r, stroke, w, o = 1, extra = "") => `<circle cx="${n(cx)}" cy="${n(cy)}" r="${n(r)}" fill="none" stroke="${stroke}" stroke-width="${w}" opacity="${o}" ${extra}/>`;
const disc = (cx, cy, r, fill, o = 1) => `<circle cx="${n(cx)}" cy="${n(cy)}" r="${n(r)}" fill="${fill}" opacity="${o}"/>`;

const MOTIFS = {
  // sight lines crossing in the dark
  mgs(r, b, c) {
    const beams = range(4).map((i) => {
      const x = r() < .5 ? -20 : 620, y = 60 + 130 * i + r() * 60, dir = x < 0 ? 0 : 180, tilt = (r() - .5) * 60, w = 9 + r() * 11;
      return path(`M${x} ${n(y)}L${at(x, y, 760, dir + tilt - w)}L${at(x, y, 760, dir + tilt + w)}Z`, i === 1 ? c : b, .2 + r() * .35);
    });
    return beams.join("") + disc(180 + r() * 240, 200 + r() * 200, 13, c);
  },
  // orbits
  zoe(r, b, c) {
    const cx = 200 + r() * 200, cy = 210 + r() * 160, tilt = n(r() * 70 - 35);
    return disc(cx, cy, 88 + r() * 40, c) + `<g transform="rotate(${tilt} ${n(cx)} ${n(cy)})">` +
      range(5).map((i) => `<ellipse cx="${n(cx)}" cy="${n(cy)}" rx="${170 + i * 62}" ry="${46 + i * 25}" fill="none" stroke="${b}" stroke-width="${i === 1 ? 14 : 3}" opacity="${n(1 - i * .14)}"/>`).join("") + "</g>";
  },
  // broad bands sweeping past each other
  sonic(r, b, c) {
    const turn = r() * 50 - 25, x = 60 + r() * 120;
    return `<g transform="rotate(${n(turn)} 300 300)">` + range(6).map((i) => ring(x + i * 14, 640 - i * 10, 190 + i * 74, i === 3 ? c : b, i === 3 ? 16 : 46, n(1 - i * .15))).join("") + "</g>";
  },
  // stepped stone and a low sun
  jak(r, b, c) {
    const sx = 170 + r() * 260;
    return disc(sx, 190 + r() * 60, 92, b) + range(4).map((i) => {
      const top = 300 + i * 70, step = 70 + r() * 50, shift = r() * 80;
      let d = `M-40 620V${n(top + r() * 40)}`;
      for (let x = -40 + shift; x < 640; x += step) d += `H${n(x)}V${n(top + (r() - .3) * 90)}`;
      return path(d + "H640V620Z", i === 2 ? c : "#000", i === 2 ? .85 : .2);
    }).join("");
  },
  // arches going down
  diablo(r, b, c) {
    const cx = 220 + r() * 160;
    return range(6).map((i) => {
      const w = 270 - i * 45, top = 90 + i * 52 + r() * 14;
      return path(`M${n(cx - w)} 640V${n(top + w * .9)}Q${n(cx - w)} ${n(top + w * .2)} ${n(cx)} ${n(top)}Q${n(cx + w)} ${n(top + w * .2)} ${n(cx + w)} ${n(top + w * .9)}V640Z`, i === 5 ? c : i % 2 ? "#000" : b, i === 5 ? 1 : i % 2 ? .45 : .13 + i * .07);
    }).join("");
  },
  // three planes meeting
  sc(r, b, c) {
    const x = 270 + r() * 70, y = 250 + r() * 90, turn = r() * 120;
    return range(3).map((i) => path(`M${at(x, y, 26, turn + i * 120)}L${at(x, y, 390, turn + i * 120 - 44)}L${at(x, y, 330, turn + i * 120 + 30 + r() * 24)}Z`, [b, c, "#fff"][i], [.85, .9, .22][i])).join("") +
      range(3).map((i) => ring(x, y, 150 + i * 110, "#fff", 2, .16)).join("");
  },
  // light through folded paper
  ff14(r, b, c) {
    const x = 220 + r() * 160, y = 230 + r() * 90, k = 7 + Math.floor(r() * 4), turn = r() * 90;
    return range(k * 2).map((i) => path(`M${n(x)} ${n(y)}L${at(x, y, i % 2 ? 620 : 540, turn + i * 180 / k)}L${at(x, y, 540, turn + (i + .42) * 180 / k)}Z`, i % 3 ? c : b, i % 3 ? .15 : .34)).join("") +
      range(3).map((i) => ring(x, y, 60 + i * 38, b, 16 - i * 5, 1, `stroke-dasharray="${n(90 + r() * 200)} ${n(24 + r() * 40)}"`)).join("");
  },
  // a row of tall voices
  ff6(r, b, c) {
    return range(13).map((i) => {
      const h = 130 + 260 * Math.abs(Math.sin(i * .55 + r() * .7));
      return `<rect x="${i * 48 - 8}" y="${n(330 - h / 2)}" width="30" height="${n(h)}" rx="15" fill="${i % 4 === 1 ? c : b}" opacity="${n(.45 + .55 * r())}"/>`;
    }).join("");
  },
  // overlapping leaves of light
  ff7(r, b, c) {
    const x = 240 + r() * 120, turn = r() * 24 - 12, lit = 1 + Math.floor(r() * 4);
    return range(6).map((i) => {
      const a = turn + (i - 2.5) * 27, H = 400 + r() * 90, w = 62;
      return `<path transform="rotate(${n(a)} ${n(x)} 640)" d="M${n(x)} 640Q${n(x - w)} ${n(640 - H * .55)} ${n(x)} ${n(640 - H)}Q${n(x + w)} ${n(640 - H * .55)} ${n(x)} 640Z" fill="${i === lit ? c : b}" opacity="${i === lit ? .95 : n(.35 + .4 * r())}"/>`;
    }).join("");
  },
  // a sun on water
  ffx(r, b, c) {
    const x = 190 + r() * 220, y = 230 + r() * 50;
    return disc(x, y, 116, c) + range(7).map((i) => {
      const top = y + 24 + i * 52, a = 14 + r() * 16, f = 60 + r() * 60;
      let d = `M-40 ${n(top)}`;
      for (let k = -40, up = 1; k < 660; k += f, up = -up) d += `q${n(f / 2)} ${n(up * a)} ${n(f)} 0`;
      return `<path d="${d}V700H-40Z" fill="${i % 2 ? "#063f5b" : b}" opacity="${i % 2 ? .75 : n(.6 - i * .05)}"/>`;
    }).join("");
  },
  // half circles from different days
  chrono(r, b, c) {
    return range(4).map((row) => range(4).map((k) => {
      const R = 76, x = k * 152 + 72 + (row % 2 ? 76 : 0) - 40, y = 130 + row * 118, up = r() < .5, on = r() < .24;
      return path(`M${n(x - R)} ${y}A${R} ${R} 0 0 ${up ? 1 : 0} ${n(x + R)} ${y}Z`, on ? b : c, on ? 1 : n(.22 + r() * .4));
    }).join("")).join("");
  },
};

/** SVG for a series (entry = "") or one entry of it. Decoration only: hidden from screen readers. */
export function art(theme, entry = "") {
  const [a, b, c] = COLOURS[theme] || COLOURS.mgs;
  const draw = MOTIFS[theme] || MOTIFS.mgs;
  return `<svg class="art" viewBox="0 0 600 600" preserveAspectRatio="xMidYMid slice" aria-hidden="true" focusable="false"><rect width="600" height="600" fill="${a}"/>${draw(random(theme + ":" + entry), b, c)}</svg>`;
}
