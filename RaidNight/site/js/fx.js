// The drifting background behind the page: one small particle field per theme, drawn on a fixed canvas.
// It stops when the tab is hidden, and never starts if the visitor asked their system for reduced motion.

const TAU = Math.PI * 2;
const rnd = (a, b) => a + Math.random() * (b - a);
const pick = (a) => a[(Math.random() * a.length) | 0];

// Each effect: how many particles, how one is born, how it moves and how it is drawn.
const FX = {
  aether: {
    n: 46, colors: ['#8fd0ff', '#6cb6ff', '#e3c27a', '#c7e8ff'],
    make: (w, h) => ({ x: rnd(0, w), y: rnd(0, h), r: rnd(1, 3.2), vy: -rnd(0.08, 0.35), vx: rnd(-0.08, 0.08), ph: rnd(0, TAU), shard: Math.random() < 0.22 }),
    step(p, t) { p.y += p.vy; p.x += p.vx + Math.sin(t * 0.0006 + p.ph) * 0.12; },
    draw(c, p, t) {
      const a = 0.35 + 0.35 * Math.sin(t * 0.0015 + p.ph);
      c.globalAlpha = a;
      if (p.shard) { c.beginPath(); c.moveTo(p.x, p.y - p.r * 3.2); c.lineTo(p.x + p.r * 1.3, p.y); c.lineTo(p.x, p.y + p.r * 3.2); c.lineTo(p.x - p.r * 1.3, p.y); c.closePath(); c.fill(); }
      else glow(c, p.x, p.y, p.r * 3);
    },
  },
  embers: {
    n: 40, colors: ['#ff4a2e', '#c8102e', '#ffb14a', '#d6a84a'],
    make: (w, h) => ({ x: rnd(0, w), y: rnd(0, h), r: rnd(0.8, 2.4), vy: -rnd(0.25, 0.9), vx: rnd(0.05, 0.5), ph: rnd(0, TAU) }),
    step(p, t) { p.y += p.vy; p.x += p.vx + Math.sin(t * 0.002 + p.ph) * 0.3; },
    draw(c, p, t) { c.globalAlpha = 0.25 + 0.6 * Math.abs(Math.sin(t * 0.003 + p.ph)); c.fillRect(p.x, p.y, p.r, p.r * 2.2); },
  },
  lifestream: {
    n: 26, colors: ['#35f0b4', '#7dffd6', '#19c98f', '#b7ffe6'],
    make: (w, h) => ({ x: rnd(0, w), y: rnd(0, h), r: rnd(0.8, 1.8), vy: -rnd(0.35, 1), len: rnd(40, 140), ph: rnd(0, TAU), amp: rnd(8, 26) }),
    step(p) { p.y += p.vy; },
    draw(c, p, t) {
      c.globalAlpha = 0.28; c.lineWidth = p.r; c.lineCap = 'round'; c.beginPath();
      for (let i = 0; i <= 8; i++) {
        const yy = p.y + (p.len * i) / 8, xx = p.x + Math.sin(yy * 0.012 + t * 0.0008 + p.ph) * p.amp;
        if (i) c.lineTo(xx, yy); else c.moveTo(xx, yy);
      }
      c.stroke();
      c.globalAlpha = 0.8; glow(c, p.x + Math.sin(p.y * 0.012 + t * 0.0008 + p.ph) * p.amp, p.y, p.r * 3.5);
    },
    stroke: true,
  },
  stars: {
    n: 54, colors: ['#fff7c9', '#ffe27a', '#ffc6e6', '#ffffff', '#c9b8ff'],
    make: (w, h) => ({ x: rnd(0, w), y: rnd(0, h), r: rnd(1.2, 5), vy: rnd(0.02, 0.12), vx: rnd(-0.05, 0.05), ph: rnd(0, TAU), moon: Math.random() < 0.08 }),
    step(p) { p.y += p.vy; p.x += p.vx; },
    draw(c, p, t) {
      const s = 0.45 + 0.55 * Math.abs(Math.sin(t * 0.0012 + p.ph));
      c.globalAlpha = 0.25 + 0.7 * s;
      if (p.moon) {
        const r = p.r * 2.2;
        c.beginPath(); c.arc(p.x, p.y, r, 0.5, TAU - 0.5); c.arc(p.x + r * 0.45, p.y, r * 0.78, TAU - 0.95, 0.95, true); c.closePath(); c.fill();
      } else star4(c, p.x, p.y, p.r * s);
    },
  },
  pixels: {
    n: 34, colors: ['#ffb7d5', '#ffffff', '#ffd76a', '#8fd16a', '#ff9bb8'],
    make: (w, h) => ({ x: rnd(0, w), y: rnd(0, h), r: pick([3, 4, 4, 6]), vy: rnd(0.2, 0.6), vx: rnd(0.15, 0.6), ph: rnd(0, TAU) }),
    step(p, t) { p.y += p.vy; p.x += p.vx + Math.sin(t * 0.001 + p.ph) * 0.4; },
    // Snapped to a coarse grid so it moves like sprite art.
    draw(c, p) { c.globalAlpha = 0.85; const x = Math.round(p.x / 3) * 3, y = Math.round(p.y / 3) * 3; c.fillRect(x, y, p.r, p.r); c.fillRect(x + p.r, y - p.r / 2, p.r / 2, p.r / 2); },
  },
  dust: {
    n: 60, colors: ['#d8b26a', '#f0d9a6', '#27e0d8', '#ff3b5c', '#d8b26a'],
    make: (w, h) => { const red = Math.random() < 0.14; return { x: rnd(0, w), y: rnd(0, h), r: rnd(0.6, 1.8), vx: red ? rnd(-0.1, 0.1) : rnd(0.4, 1.6), vy: red ? -rnd(0.2, 0.6) : rnd(-0.08, 0.12), ph: rnd(0, TAU), red }; },
    step(p, t) { p.x += p.vx; p.y += p.vy + Math.sin(t * 0.001 + p.ph) * 0.08; },
    draw(c, p, t) {
      if (p.red) { c.fillStyle = '#ff3b5c'; c.globalAlpha = 0.5 + 0.4 * Math.sin(t * 0.003 + p.ph); glow(c, p.x, p.y, p.r * 3.5); }
      else { c.globalAlpha = 0.35; c.fillRect(p.x, p.y, p.r * 5, p.r * 0.7); }
    },
  },
  leaves: {
    n: 26, colors: ['#d9792b', '#b5451b', '#e0a83a', '#8a3b12', '#c98a2b'],
    make: (w, h) => ({ x: rnd(0, w), y: rnd(0, h), r: rnd(5, 11), vy: rnd(0.25, 0.8), vx: rnd(-0.2, 0.5), ph: rnd(0, TAU), rot: rnd(0, TAU), vr: rnd(-0.02, 0.02) }),
    step(p, t) { p.y += p.vy; p.x += p.vx + Math.sin(t * 0.001 + p.ph) * 0.7; p.rot += p.vr + Math.sin(t * 0.0013 + p.ph) * 0.01; },
    draw(c, p) {
      c.globalAlpha = 0.75; c.save(); c.translate(p.x, p.y); c.rotate(p.rot); c.scale(1, 0.55 + 0.4 * Math.sin(p.rot * 1.7));
      c.beginPath(); c.moveTo(0, -p.r); c.bezierCurveTo(p.r * 0.9, -p.r * 0.5, p.r * 0.8, p.r * 0.6, 0, p.r); c.bezierCurveTo(-p.r * 0.8, p.r * 0.6, -p.r * 0.9, -p.r * 0.5, 0, -p.r); c.fill();
      c.restore();
    },
  },
  hearts: {
    n: 30, colors: ['#ff3fa4', '#ff8fc7', '#ffffff', '#b06bff', '#ffd1ea'],
    make: (w, h) => ({ x: rnd(0, w), y: rnd(0, h), r: rnd(4, 11), vy: -rnd(0.15, 0.55), vx: rnd(-0.12, 0.12), ph: rnd(0, TAU), spark: Math.random() < 0.4 }),
    step(p, t) { p.y += p.vy; p.x += p.vx + Math.sin(t * 0.0012 + p.ph) * 0.35; },
    draw(c, p, t) {
      c.globalAlpha = 0.3 + 0.45 * Math.abs(Math.sin(t * 0.001 + p.ph));
      if (p.spark) star4(c, p.x, p.y, p.r * 0.6);
      else {
        const r = p.r; c.beginPath(); c.moveTo(p.x, p.y + r * 0.9);
        c.bezierCurveTo(p.x - r * 1.5, p.y - r * 0.2, p.x - r * 0.7, p.y - r * 1.2, p.x, p.y - r * 0.35);
        c.bezierCurveTo(p.x + r * 0.7, p.y - r * 1.2, p.x + r * 1.5, p.y - r * 0.2, p.x, p.y + r * 0.9); c.fill();
      }
    },
  },
  ash: {
    n: 50, colors: ['#d8d2c4', '#8a8478', '#5c5850', '#b8b0a0'],
    make: (w, h) => ({ x: rnd(0, w), y: rnd(0, h), r: rnd(0.7, 2.6), vy: rnd(0.12, 0.5), vx: rnd(-0.15, 0.15), ph: rnd(0, TAU) }),
    step(p, t) { p.y += p.vy; p.x += p.vx + Math.sin(t * 0.0007 + p.ph) * 0.3; },
    draw(c, p, t) { c.globalAlpha = 0.18 + 0.3 * Math.abs(Math.sin(t * 0.0008 + p.ph)); c.beginPath(); c.arc(p.x, p.y, p.r, 0, TAU); c.fill(); },
  },
  confetti: {
    n: 44, colors: ['#e40303', '#ff8c00', '#ffed00', '#00a651', '#39a0ff', '#8e44d6', '#f5a9b8', '#5bcefa'],
    make: (w, h) => ({ x: rnd(0, w), y: rnd(0, h), r: rnd(3, 7), vy: rnd(0.25, 0.85), vx: rnd(-0.25, 0.25), ph: rnd(0, TAU), rot: rnd(0, TAU), vr: rnd(-0.05, 0.05) }),
    step(p, t) { p.y += p.vy; p.x += p.vx + Math.sin(t * 0.0012 + p.ph) * 0.5; p.rot += p.vr; },
    draw(c, p) { c.globalAlpha = 0.7; c.save(); c.translate(p.x, p.y); c.rotate(p.rot); c.scale(1, Math.cos(p.rot * 2.3)); c.fillRect(-p.r, -p.r * 0.45, p.r * 2, p.r * 0.9); c.restore(); },
  },
};
function glow(c, x, y, r) {
  const g = c.createRadialGradient(x, y, 0, x, y, r);
  g.addColorStop(0, c.fillStyle); g.addColorStop(1, 'transparent');
  const keep = c.fillStyle; c.fillStyle = g; c.beginPath(); c.arc(x, y, r, 0, TAU); c.fill(); c.fillStyle = keep;
}
function star4(c, x, y, r) {
  c.beginPath();
  for (let i = 0; i < 8; i++) { const a = (i * TAU) / 8, rr = i % 2 ? r * 0.32 : r * 1.5; c.lineTo(x + Math.cos(a) * rr, y + Math.sin(a) * rr); }
  c.closePath(); c.fill();
}

let canvas, ctx, raf = 0, cur = null, items = [], W = 0, H = 0, dpr = 1, palette = null, on = true;
const still = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

function resize() {
  dpr = Math.min(2, devicePixelRatio || 1);
  W = innerWidth; H = innerHeight;
  canvas.width = W * dpr; canvas.height = H * dpr;
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
}
function frame(t) {
  raf = 0;
  if (!cur || !on || document.hidden) return;
  ctx.clearRect(0, 0, W, H);
  const colors = palette || cur.colors;
  for (const p of items) {
    cur.step(p, t);
    if (p.y < -160) { p.y = H + 20; p.x = rnd(0, W); } else if (p.y > H + 160) { p.y = -20; p.x = rnd(0, W); }
    if (p.x < -60) p.x = W + 40; else if (p.x > W + 60) p.x = -40;
    ctx.fillStyle = ctx.strokeStyle = colors[p.c % colors.length];
    cur.draw(ctx, p, t);
  }
  ctx.globalAlpha = 1;
  raf = requestAnimationFrame(frame);
}
function kick() { if (!raf && cur && on && !document.hidden && !still()) raf = requestAnimationFrame(frame); }

/** Start (or switch to) a theme's effect. `colors` overrides the effect's own palette (the Pride flags use it). */
export function setFx(name, colors) {
  if (!canvas) {
    canvas = document.getElementById('fx');
    if (!canvas) return;
    ctx = canvas.getContext('2d');
    addEventListener('resize', () => { resize(); kick(); });
    document.addEventListener('visibilitychange', kick);
    resize();
  }
  cur = FX[name] || null;
  palette = colors && colors.length ? colors : null;
  ctx.clearRect(0, 0, W, H);
  if (!cur) { items = []; return; }
  // Fewer particles on small screens.
  const n = Math.round(cur.n * Math.min(1, Math.max(0.45, (W * H) / (1400 * 800))));
  items = Array.from({ length: n }, (_, i) => ({ ...cur.make(W, H), c: i }));
  kick();
}
export function fxEnabled(v) {
  on = v;
  if (canvas) { canvas.style.display = v ? '' : 'none'; if (!v) ctx.clearRect(0, 0, W, H); }
  kick();
}
