// Small DOM helpers: element builder, icons, toasts, dialogs, clipboard, local storage.

/** h('div.card#id', { onclick, class, style, data: {..} }, ...children). Strings become text nodes (never HTML). */
export function h(spec, attrs, ...kids) {
  if (attrs != null && (typeof attrs !== 'object' || attrs instanceof Node || Array.isArray(attrs))) { kids.unshift(attrs); attrs = null; }
  const [tagId, ...classes] = spec.split('.');
  const [tag, id] = tagId.split('#');
  const el = document.createElement(tag || 'div');
  if (id) el.id = id;
  if (classes.length) el.className = classes.join(' ');
  if (attrs) for (const [k, v] of Object.entries(attrs)) {
    if (v == null || v === false) continue;
    if (k.startsWith('on') && typeof v === 'function') el.addEventListener(k.slice(2), v);
    else if (k === 'class') el.className += (el.className ? ' ' : '') + v;
    else if (k === 'style' && typeof v === 'object') for (const [p, x] of Object.entries(v)) { if (p.startsWith('--')) el.style.setProperty(p, x); else el.style[p] = x; }
    else if (k === 'data') for (const [p, x] of Object.entries(v)) el.dataset[p] = x;
    else if (k === 'svg') el.innerHTML = v;                    // trusted icon markup from ICONS only
    else if (k === 'value' || k === 'checked' || k === 'selected' || k === 'disabled' || k === 'open') el[k] = v;
    else el.setAttribute(k, v === true ? '' : v);
  }
  add(el, kids);
  return el;
}
function add(el, kids) {
  for (const k of kids) {
    if (k == null || k === false || k === '') continue;
    if (Array.isArray(k)) add(el, k);
    else el.append(k instanceof Node ? k : document.createTextNode(String(k)));
  }
}
export const $ = (sel, root = document) => root.querySelector(sel);
export const $$ = (sel, root = document) => [...root.querySelectorAll(sel)];

const P = (d, extra = '') => `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" ${extra}>${d}</svg>`;
export const ICONS = {
  calendar: P('<rect x="3.5" y="5" width="17" height="15" rx="2.5"/><path d="M3.5 10h17M8 3v4M16 3v4"/>'),
  clock: P('<circle cx="12" cy="12" r="8.5"/><path d="M12 7.5V12l3 2"/>'),
  users: P('<circle cx="9" cy="8.5" r="3.2"/><path d="M3 19.5c.6-3.3 3-5 6-5s5.4 1.700 6 5"/><circle cx="17" cy="9.5" r="2.4"/><path d="M17.500 14.600c2 .3 3.200 1.700 3.600 4"/>'),
  grid: P('<rect x="3.5" y="3.5" width="7" height="7" rx="1.5"/><rect x="13.5" y="3.5" width="7" height="7" rx="1.5"/><rect x="3.5" y="13.5" width="7" height="7" rx="1.5"/><rect x="13.5" y="13.5" width="7" height="7" rx="1.5"/>'),
  flag: P('<path d="M5 21V4M5 4.500c5-2.500 7 2.500 13 0v9c-6 2.500-8-2.500-13 0"/>'),
  cog: P('<circle cx="12" cy="12" r="3"/><path d="M12 2.800v2.400M12 18.800v2.400M21.200 12h-2.400M5.200 12H2.800M18.500 5.500l-1.700 1.700M7.200 16.800l-1.700 1.700M18.500 18.500l-1.700-1.700M7.200 7.200 5.500 5.500"/>'),
  copy: P('<rect x="8.500" y="8.500" width="11.500" height="11.500" rx="2"/><path d="M15.500 5.500V5a1.500 1.500 0 0 0-1.500-1.500H5A1.500 1.500 0 0 0 3.500 5v9A1.500 1.500 0 0 0 5 15.500h.5"/>'),
  link: P('<path d="M10 14a4.500 4.500 0 0 0 6.400 0l3-3a4.500 4.500 0 0 0-6.400-6.400l-1 1"/><path d="M14 10a4.500 4.500 0 0 0-6.400 0l-3 3a4.500 4.500 0 0 0 6.400 6.400l1-1"/>'),
  check: P('<path d="m5 12.500 4.500 4.500L19 7.500"/>'),
  x: P('<path d="M6 6l12 12M18 6 6 18"/>'),
  plus: P('<path d="M12 5v14M5 12h14"/>'),
  trash: P('<path d="M4.500 7h15M9.500 7V4.500h5V7M6.500 7l.8 12.500h9.400L17.500 7"/>'),
  edit: P('<path d="M4 20h4L19.500 8.500a2.100 2.100 0 0 0-3-3L5 17v3z"/><path d="m14.500 7.500 3 3"/>'),
  palette: P('<path d="M12 3.500a8.500 8.500 0 1 0 0 17c1.400 0 2-.8 2-1.700 0-1.500-1.200-1.800-1.200-3 0-1 .8-1.800 2-1.800h1.700a4 4 0 0 0 4-4c0-3.600-3.800-6.500-8.500-6.500z"/><circle cx="7.800" cy="11.500" r="1" fill="currentColor"/><circle cx="10.500" cy="7.800" r="1" fill="currentColor"/><circle cx="15" cy="7.800" r="1" fill="currentColor"/>'),
  globe: P('<circle cx="12" cy="12" r="8.500"/><path d="M3.500 12h17M12 3.500c2.500 2.500 3.500 5.300 3.500 8.500s-1 6-3.500 8.500c-2.500-2.500-3.500-5.300-3.500-8.500s1-6 3.500-8.500z"/>'),
  spark: P('<path d="M12 3.500l1.700 5.300 5.300 1.700-5.300 1.700L12 17.500l-1.700-5.300L5 10.500l5.300-1.700z"/><path d="M18.500 16.500l.6 1.900 1.900.6-1.900.6-.6 1.900-.6-1.900-1.900-.6 1.900-.6z"/>'),
  left: P('<path d="m14.500 5.500-6.500 6.500 6.500 6.500"/>'),
  right: P('<path d="m9.500 5.500 6.500 6.500-6.500 6.500"/>'),
  down: P('<path d="m5.500 9.500 6.500 6.500 6.500-6.500"/>'),
  download: P('<path d="M12 4v11M7.500 11l4.500 4.500 4.500-4.500M4.500 19.500h15"/>'),
  send: P('<path d="M20.500 3.500 10 14M20.500 3.500l-6.500 17-4-6.500-6.500-4z"/>'),
  home: P('<path d="M4 11.500 12 4.500l8 7M6.500 10v9.500h11V10"/>'),
  eye: P('<path d="M2.500 12s3.500-6.500 9.500-6.500 9.500 6.500 9.500 6.500-3.500 6.500-9.500 6.500S2.500 12 2.500 12z"/><circle cx="12" cy="12" r="2.800"/>'),
  moon: P('<path d="M19.500 14.500A8 8 0 0 1 9.500 4.500a8 8 0 1 0 10 10z"/>'),
  lock: P('<rect x="5" y="10.500" width="14" height="9.500" rx="2"/><path d="M8.500 10.500V8a3.500 3.500 0 0 1 7 0v2.500"/>'),
  refresh: P('<path d="M19.500 12a7.500 7.500 0 1 1-2.200-5.300M19.500 4.500v4h-4"/>'),
  cube: P('<path d="M12 3.500 4.500 7.500v9l7.500 4 7.500-4v-9z"/><path d="M4.500 7.500 12 11.500l7.500-4M12 11.500v9"/>'),
  ext: P('<path d="M13.500 4.500h6v6M19.500 4.500l-8 8M17.500 13.500v5a1.500 1.500 0 0 1-1.500 1.500H6a1.500 1.500 0 0 1-1.500-1.500V8A1.500 1.500 0 0 1 6 6.500h5"/>'),
  // Role marks, drawn for this site.
  tank: P('<path d="M12 3.500 5 6v6c0 4.200 3 7.200 7 8.500 4-1.300 7-4.300 7-8.500V6z"/>'),
  healer: P('<path d="M9.500 4.500h5v5h5v5h-5v5h-5v-5h-5v-5h5z"/>'),
  dps: P('<path d="m5 19 2.500-2.500M6 13.500l4.500 4.500M9 15.500 19.500 5V3.500H18L7.500 14"/>'),
};
export const icon = (name, cls = '') => h('span.ico' + (cls ? '.' + cls : ''), { svg: ICONS[name] || '' });

// ---- toasts ----
export function toast(msg, kind = '') {
  let box = $('#toasts');
  if (!box) { box = h('div#toasts', { 'aria-live': 'polite' }); document.body.append(box); }
  const t = h('div.toast' + (kind ? '.' + kind : ''), msg);
  box.append(t);
  setTimeout(() => t.classList.add('out'), 3200);
  setTimeout(() => t.remove(), 3700);
}
export async function copyText(text, done = 'Copied') {
  try { await navigator.clipboard.writeText(text); toast(done, 'good'); }
  catch {
    const ta = h('textarea', { style: { position: 'fixed', opacity: 0 } }, text);
    document.body.append(ta); ta.select();
    try { document.execCommand('copy'); toast(done, 'good'); } catch { toast('Could not copy. Select the text and copy it yourself.', 'bad'); }
    ta.remove();
  }
}
export function download(name, text, type = 'text/plain') {
  const a = h('a', { href: URL.createObjectURL(new Blob([text], { type })), download: name });
  document.body.append(a); a.click();
  setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 500);
}

// ---- dialogs ----
let openModal = null;
export function modal(title, content, opts = {}) {
  closeModal();
  const box = h('div.modal' + (opts.wide ? '.wide' : ''), { role: 'dialog', 'aria-modal': 'true', 'aria-label': title },
    h('header.modal-head', h('h2', title), h('button.icon-btn', { onclick: () => closeModal(), 'aria-label': 'Close', title: 'Close' }, icon('x'))),
    h('div.modal-body', content));
  const veil = h('div.veil', { onmousedown: (e) => { if (e.target === veil && !opts.sticky) closeModal(); } }, box);
  document.body.append(veil);
  document.body.classList.add('modal-open');
  openModal = { veil, onclose: opts.onclose };
  const first = box.querySelector('[autofocus], input:not([type=hidden]), select, textarea, button.primary');
  if (first) setTimeout(() => first.focus(), 30);
  return box;
}
export function closeModal() {
  if (!openModal) return;
  const m = openModal; openModal = null;
  m.veil.remove();
  document.body.classList.remove('modal-open');
  if (m.onclose) m.onclose();
}
export const modalOpen = () => !!openModal;
document.addEventListener('keydown', (e) => { if (e.key === 'Escape') { closeModal(); closePop(); } });

export function confirmBox(title, text, yes, danger) {
  return new Promise((res) => {
    let answered = false;
    modal(title, [
      h('p.lead', text),
      h('div.row.end', h('button.btn', { onclick: () => closeModal() }, 'Cancel'),
        h('button.btn.primary' + (danger ? '.danger' : ''), { onclick: () => { answered = true; closeModal(); res(true); } }, yes)),
    ], { onclose: () => { if (!answered) res(false); } });
  });
}

// ---- popovers (theme picker, time zone picker, grid cell details) ----
let pop = null;
export function popover(anchor, content, opts = {}) {
  closePop();
  const el = h('div.pop' + (opts.cls ? '.' + opts.cls : ''), content);
  document.body.append(el);
  const r = anchor.getBoundingClientRect(), w = el.offsetWidth, hh = el.offsetHeight;
  let x = opts.align === 'left' ? r.left : r.right - w;
  x = Math.max(8, Math.min(x, innerWidth - w - 8));
  let y = r.bottom + 8;
  if (y + hh > innerHeight - 8 && r.top - hh - 8 > 8) y = r.top - hh - 8;
  el.style.left = x + scrollX + 'px';
  el.style.top = y + scrollY + 'px';
  pop = { el, anchor };
  setTimeout(() => document.addEventListener('mousedown', outside), 0);
  return el;
}
function outside(e) { if (pop && !pop.el.contains(e.target) && !pop.anchor.contains(e.target)) closePop(); }
export function closePop() {
  if (!pop) return;
  pop.el.remove(); pop = null;
  document.removeEventListener('mousedown', outside);
}
export const popOpenFor = (anchor) => !!pop && pop.anchor === anchor;

// ---- local storage (may be unavailable in private windows) ----
export const store = {
  get(k, d) { try { const v = localStorage.getItem('rn:' + k); return v == null ? d : JSON.parse(v); } catch { return d; } },
  set(k, v) { try { localStorage.setItem('rn:' + k, JSON.stringify(v)); } catch { /* private window */ } },
};

export const debounce = (fn, ms) => { let t; const d = (...a) => { clearTimeout(t); t = setTimeout(() => fn(...a), ms); }; d.flush = (...a) => { clearTimeout(t); fn(...a); }; return d; };
export const plural = (n, one, many) => `${n} ${n === 1 ? one : many || one + 's'}`;
export const initials = (name) => (name || '?').trim().split(/\s+/).slice(0, 2).map((w) => [...w][0] || '').join('').toUpperCase();
