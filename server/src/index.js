import { DurableObject } from "cloudflare:workers";

// The sync server for the AI Companion plugin. Everyone has a short code. When two people have both added each other's
// code, it passes messages between them. It keeps each code with a scrambled key, so nobody can use someone else's code,
// and nothing else. Mod files only pass through.

const MOST_PEOPLE = 300;
const MOST_FRIENDS = 30;
const MOST_CODES = 20000;
const BIGGEST = 512 * 1024;
const PER_SECOND = 600;
const BYTES_PER_SECOND = 6 * 1024 * 1024;
const FILES = 0x11;
const CODE = /^[A-HJ-KMNP-Z2-9]{6}$/;

export class Room extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.rates = new WeakMap();
    ctx.storage.sql.exec("CREATE TABLE IF NOT EXISTS codes (code TEXT PRIMARY KEY, lock TEXT NOT NULL)");
  }

  async fetch(request) {
    const code = new URL(request.url).searchParams.get("code") ?? "";
    const key = request.headers.get("Authorization") ?? "";
    if (!CODE.test(code) || !/^[0-9a-f]{64}$/.test(key)) return new Response("That isn't a code.", { status: 400 });
    const lock = [...new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(key)))].map((b) => b.toString(16).padStart(2, "0")).join("");
    // The first one to use a code keeps it.
    const sql = this.ctx.storage.sql;
    const known = sql.exec("SELECT lock FROM codes WHERE code = ?", code).toArray()[0];
    if (known && known.lock !== lock) return new Response("Someone else has that code.", { status: 403 });
    if (this.ctx.getWebSockets().length >= MOST_PEOPLE) return new Response("The server is full.", { status: 503 });
    if (!known) {
      if (sql.exec("SELECT COUNT(*) AS n FROM codes").one().n >= MOST_CODES) return new Response("The server is full.", { status: 503 });
      sql.exec("INSERT INTO codes (code, lock) VALUES (?, ?)", code, lock);
    }
    // Back again before the old connection was noticed to be gone.
    const old = this.ctx.getWebSockets(code);
    const [client, server] = Object.values(new WebSocketPair());
    this.ctx.acceptWebSocket(server, [code]);
    server.serializeAttachment({ code, friends: [] });
    for (const s of old) { s.serializeAttachment(null); this.end(s, 4000, "Connected somewhere else"); }
    return new Response(null, { status: 101, webSocket: client });
  }

  webSocketMessage(from, message) {
    const me = from.deserializeAttachment();
    if (!me) return;
    const now = Date.now();
    const rate = this.rates.get(from) ?? { since: now, count: 0, bytes: 0 };
    if (now - rate.since >= 1000) { rate.since = now; rate.count = 0; rate.bytes = 0; }
    rate.count++;
    rate.bytes += message.byteLength ?? message.length;
    this.rates.set(from, rate);

    if (typeof message === "string") {
      if (rate.count > PER_SECOND) return this.end(from, 1008, "Too many messages");
      if (!message.startsWith("friends ") || message.length > 1000) return;
      const friends = [...new Set(message.slice(8).split(","))].filter((c) => CODE.test(c) && c !== me.code).slice(0, MOST_FRIENDS);
      from.serializeAttachment({ code: me.code, friends });
      const both = this.both(me.code, friends);
      // So everyone sends what the others have missed.
      for (const [, s] of both) this.tell(s, "join");
      if (both.length > 0) this.tell(from, "join");
      this.whosHere([me.code, ...friends, ...me.friends]);
      return;
    }
    if (message.byteLength > BIGGEST) return this.end(from, 1009, "Too big");
    // Too many at once: left out.
    if (rate.count > PER_SECOND || rate.bytes > BYTES_PER_SECOND) return;
    // Pieces of files are for one friend only.
    const data = new Uint8Array(message);
    if (data[0] === FILES) {
      if (data.length < 8) return;
      const to = new TextDecoder().decode(data.subarray(1, 7));
      const friend = me.friends.includes(to) && this.both(me.code, [to])[0];
      if (!friend) return;
      const signed = new Uint8Array(data.length - 1);
      signed.set(new TextEncoder().encode(me.code));
      signed.set(data.subarray(7), 6);
      this.tell(friend[1], signed);
      return;
    }
    // The server says who it's from, so nobody can pretend to be someone else.
    const signed = new Uint8Array(6 + message.byteLength);
    signed.set(new TextEncoder().encode(me.code));
    signed.set(data, 6);
    for (const [, s] of this.both(me.code, me.friends)) this.tell(s, signed);
  }

  webSocketClose(ws, code) {
    this.end(ws, code === 1005 || code === 1006 ? 1000 : code, "Bye");
    this.left(ws);
  }

  webSocketError(ws) {
    this.end(ws, 1011, "Error");
    this.left(ws);
  }

  left(ws) {
    const me = ws.deserializeAttachment();
    if (!me) return;
    ws.serializeAttachment(null);
    this.whosHere(me.friends);
  }

  /** The connection someone has right now, if any. */
  of(code) {
    for (const s of this.ctx.getWebSockets(code)) {
      const their = s.deserializeAttachment();
      if (their) return [their, s];
    }
  }

  /** The ones who are here and have added this person back. */
  both(code, friends) {
    return friends.map((f) => this.of(f)).filter((f) => f?.[0].friends.includes(code));
  }

  whosHere(codes) {
    for (const code of new Set(codes)) {
      const one = this.of(code);
      if (one) this.tell(one[1], "here " + this.both(code, one[0].friends).map(([their]) => their.code).join(","));
    }
  }

  tell(s, message) {
    try { s.send(message); } catch { }
  }

  end(s, code, why) {
    try { s.close(code, why); } catch { }
  }
}

export default {
  async fetch(request, env) {
    if (new URL(request.url).pathname !== "/sync") return new Response("The AI Companion sync server is running.");
    if (request.headers.get("Upgrade")?.toLowerCase() !== "websocket") return new Response("This is only for the plugin.", { status: 426 });
    return env.ROOMS.get(env.ROOMS.idFromName("everyone")).fetch(request);
  },
};
