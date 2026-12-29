import { DurableObject } from "cloudflare:workers";

// The sync server for the AI Companion plugin. It passes messages between friends who share a sync code, and that's all.
// Everything is encrypted by the plugin before it gets here, so it can't read any of it, and nothing is stored.

const MOST_PEOPLE = 16;
const BIGGEST = 64 * 1024;
const PER_SECOND = 30;

export class Room extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.rates = new WeakMap();
    // Answered without waking the room up.
    this.ctx.setWebSocketAutoResponse(new WebSocketRequestResponsePair("ping", "pong"));
  }

  async fetch() {
    const here = this.ctx.getWebSockets();
    if (here.length >= MOST_PEOPLE) return new Response("This group is full.", { status: 503 });
    const [client, server] = Object.values(new WebSocketPair());
    this.ctx.acceptWebSocket(server);
    // So the others send what the new one has missed.
    this.tell(here, "join");
    return new Response(null, { status: 101, webSocket: client });
  }

  webSocketMessage(from, message) {
    if (typeof message === "string") return;
    if (message.byteLength > BIGGEST) return from.close(1009, "Too big");
    const now = Date.now();
    const rate = this.rates.get(from) ?? { since: now, count: 0 };
    if (now - rate.since >= 1000) { rate.since = now; rate.count = 0; }
    rate.count++;
    this.rates.set(from, rate);
    // Too many at once: left out.
    if (rate.count > PER_SECOND) return;
    this.tell(this.ctx.getWebSockets().filter((s) => s !== from), message);
  }

  webSocketClose(ws, code) {
    try { ws.close(code === 1005 || code === 1006 ? 1000 : code, "Bye"); } catch { }
  }

  webSocketError(ws) {
    try { ws.close(1011, "Error"); } catch { }
  }

  tell(sockets, message) {
    for (const s of sockets) try { s.send(message); } catch { }
  }
}

export default {
  async fetch(request, env) {
    const room = new URL(request.url).pathname.match(/^\/room\/([0-9a-f]{64})$/)?.[1];
    if (!room) return new Response("The AI Companion sync server is running. Paste this page's address into the plugin's Sync Code box.");
    if (request.headers.get("Upgrade")?.toLowerCase() !== "websocket") return new Response("This is only for the plugin.", { status: 426 });
    return env.ROOMS.get(env.ROOMS.idFromName(room)).fetch(request);
  },
};
