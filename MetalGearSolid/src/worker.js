// Story Watch on Cloudflare. Static files come from ./site; /ws connects a page to its room.
// A room is one Durable Object: it remembers how far everyone is and relays play / pause / jump.
// What a room accepts is decided in rules.js.
import { DurableObject } from "cloudflare:workers";
import { LATEST_PAGE, apply, freeze, fresh, roomName } from "./rules.js";
import { SHOWS, VIDEOS } from "./videos.gen.js";

const SAVE_EVERY_MS = 15000;
const MAX_VIEWERS = 60;
const MAX_MESSAGE = 600;
const BURST = { messages: 60, perMs: 10000 };   // per viewer; the page itself sends about one every 3 s
const LOGGED = new Set(["play", "pause", "rate", "fast"]);

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (url.pathname === "/ping") return new Response(null, { status: 204 });
    if (url.pathname === "/ws") {
      if (request.headers.get("Upgrade") !== "websocket") {
        return new Response("This address is for the page itself.", { status: 426, headers: { Upgrade: "websocket" } });
      }
      // Only our own pages may join from a browser. (Scripts send no Origin; the tests use that.)
      const origin = request.headers.get("Origin");
      if (origin && URL.parse(origin)?.host !== url.host) return new Response("Not from here.", { status: 403 });
      return env.ROOMS.get(env.ROOMS.idFromName(roomName(url.searchParams.get("room")))).fetch(request);
    }
    return env.ASSETS.fetch(request);
  },
};

export class Room extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.state = null;
    this.log = null;            // the last 80 requests, for finding sync problems
    this.saved = 0;
    this.dirty = false;
    this.bursts = new WeakMap();
  }

  async load() {
    if (!this.state) this.state = Object.assign(fresh(), (await this.ctx.storage.get("state")) || {});
    return this.state;
  }

  async loadLog() {
    if (!this.log) this.log = (await this.ctx.storage.get("log")) || [];
    return this.log;
  }

  async note(entry) {
    const log = await this.loadLog();
    log.push(entry);
    if (log.length > 80) log.splice(0, log.length - 80);
    await this.ctx.storage.put("log", log);
  }

  async save(now) {
    this.saved = now;
    this.dirty = false;
    await this.ctx.storage.put("state", this.state);
  }

  stateMessage(now, from) {
    return { type: "state", state: this.state, now, viewers: this.ctx.getWebSockets().length, from, page: LATEST_PAGE };
  }

  everyone(message, except) {
    const text = JSON.stringify(message);
    for (const ws of this.ctx.getWebSockets()) {
      if (ws === except) continue;
      try { ws.send(text); } catch { /* that viewer has gone */ }
    }
  }

  tooMany(ws, now) {
    let b = this.bursts.get(ws);
    if (!b || now - b.since > BURST.perMs) { b = { since: now, count: 0 }; this.bursts.set(ws, b); }
    return ++b.count > BURST.messages;
  }

  async fetch() {
    if (this.ctx.getWebSockets().length >= MAX_VIEWERS) return new Response("This room is full.", { status: 503 });
    const pair = new WebSocketPair();
    this.ctx.acceptWebSocket(pair[1]);
    const s = await this.load();
    const now = Date.now();
    const viewers = this.ctx.getWebSockets().length;
    if (viewers === 1 && freeze(s, now, VIDEOS, true)) {
      await this.save(now);
      await this.note([now, "freeze", "alone", s.video, Math.round(s.pos), "", 1]);
    }
    pair[1].send(JSON.stringify(this.stateMessage(now, "")));
    this.everyone({ type: "viewers", viewers }, pair[1]);
    return new Response(null, { status: 101, webSocket: pair[0] });
  }

  async webSocketMessage(ws, raw) {
    const now = Date.now();
    if (typeof raw !== "string" || raw.length > MAX_MESSAGE || this.tooMany(ws, now)) return;
    let m;
    try { m = JSON.parse(raw); } catch { return; }
    const s = await this.load();
    const result = apply(s, m, now, VIDEOS, SHOWS);
    if (!result) return;
    const from = typeof m.cid === "string" ? m.cid.slice(0, 24) : "";

    if (result === "hello") {
      ws.send(JSON.stringify(this.stateMessage(now, "")));
      if (m.log) ws.send(JSON.stringify({ type: "log", log: await this.loadLog(), now }));
      return;
    }
    if (result === "tick") {
      this.dirty = true;
      if (now - this.saved < SAVE_EVERY_MS) return;
    }
    await this.save(now);
    if (result === "state") {
      this.everyone(this.stateMessage(now, from));
      if (LOGGED.has(m.type)) {
        await this.note([now, m.type, String(m.why || "").slice(0, 10), s.video, Math.round(s.pos), from, this.ctx.getWebSockets().length]);
      }
    } else {
      this.everyone({ type: "progress", spot: s.spot, seen: s.seen }, ws);
    }
  }

  async webSocketClose(ws) { await this.left(ws); }
  async webSocketError(ws) { await this.left(ws); }

  async left(ws) {
    try { ws.close(); } catch { /* already closed */ }
    const now = Date.now();
    const viewers = this.ctx.getWebSockets().filter((w) => w !== ws).length;
    const s = await this.load();
    const stopped = viewers === 0 && freeze(s, now, VIDEOS, false);
    if (stopped || this.dirty) await this.save(now);
    this.everyone({ type: "viewers", viewers }, ws);
  }
}
