// Pure time arithmetic. Used by the page, by the room on Cloudflare, and by the tests,
// so that everyone agrees on where a video is.

// Fastest speed YouTube's player offers.
export const FAST = 2;

/** Is second t inside one of the gameplay stretches? play = sorted [[start, end], ...] */
export function inPlay(play, t) {
  if (!play) return false;
  let lo = 0, hi = play.length - 1;
  while (lo <= hi) {
    const mid = (lo + hi) >> 1;
    if (t < play[mid][0]) hi = mid - 1;
    else if (t >= play[mid][1]) lo = mid + 1;
    else return true;
  }
  return false;
}

/** Where a video is after dt real seconds, starting at pos. With fast on, gameplay runs at FAST. */
export function advance(play, pos, dt, rate, fast) {
  if (!(dt > 0)) return pos;
  if (!fast || !play || !play.length || rate >= FAST) return pos + dt * rate;
  let i = 0, left = dt;
  while (left > 0) {
    while (i < play.length && play[i][1] <= pos) i++;
    if (i >= play.length) return pos + left * rate;
    const inside = pos >= play[i][0];
    const edge = inside ? play[i][1] : play[i][0];
    const speed = inside ? FAST : rate;
    const need = (edge - pos) / speed;
    if (need >= left) return pos + left * speed;
    left -= need;
    pos = edge;
  }
  return pos;
}

/** Real seconds from t to the end of the video. */
export function wallLeft(play, length, t, rate, fast) {
  if (!fast || !play || rate >= FAST) return Math.max(0, length - t) / rate;
  let sum = 0, pos = t;
  for (const [a, b] of play) {
    if (b <= pos) continue;
    if (a > pos) { sum += (a - pos) / rate; pos = a; }
    sum += (b - pos) / FAST;
    pos = b;
  }
  return sum + Math.max(0, length - pos) / rate;
}

/** 3754 -> "1:02:34" */
export function clock(s) {
  s = Math.max(0, Math.floor(s));
  const two = (n) => String(n).padStart(2, "0");
  return Math.floor(s / 3600) + ":" + two(Math.floor(s % 3600 / 60)) + ":" + two(s % 60);
}

/** 3754 -> "1 h 3 min" */
export function rough(s) {
  const m = Math.round(s / 60);
  if (m < 1) return "under a minute";
  if (m < 60) return m + " min";
  const h = Math.floor(m / 60), r = m % 60;
  return h + " h" + (r ? " " + r + " min" : "");
}
