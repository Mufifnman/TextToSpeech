import http from 'node:http';
import crypto from 'node:crypto';
import { Store, SETTINGS_ITEM, validRetentionHours } from './store.js';

const MAX_BODY = 1_000_000;

function safeEqual(a, b) {
  const x = Buffer.from(a), y = Buffer.from(b);
  return x.length === y.length && crypto.timingSafeEqual(x, y);
}

/**
 * createRelay({ token, store, peers, nodeId }) -> { server, store, close() }
 * Auth: every call needs `Authorization: Bearer <token>`. Bind to a private interface (LAN/Tailscale) only.
 * Peers: other relay URLs (with the same token). Each instance pulls ops from peers and pushes its own.
 */
export function createRelay({ token, store = new Store(), peers = [], nodeId = crypto.randomUUID(), syncMs = 2000,
  retentionHours = 24, pruneMs = 60_000, now = () => Date.now() }) {
  if (!token || token.length < 16) throw new Error('token must be at least 16 characters');
  if (!validRetentionHours(retentionHours)) throw new Error('retentionHours must be between 1 and 8760');
  const sse = new Set();
  const effectiveRetention = () => store.settings().retentionHours ?? retentionHours;
  const pruneOnce = () => store.prune(now(), effectiveRetention() * 3_600_000, nodeId);
  const peerCursor = new Map(peers.map(p => [p, 0]));
  const peerPushed = new Map(peers.map(p => [p, 0]));

  store.onChange(ops => {
    for (const res of sse) res.write(`event: ops\ndata: ${JSON.stringify(ops)}\n\n`);
  });

  const json = (res, code, body) => { res.writeHead(code, { 'content-type': 'application/json' }); res.end(JSON.stringify(body)); };
  const readBody = req => new Promise((resolve, reject) => {
    let n = 0; const chunks = [];
    req.on('data', c => { n += c.length; if (n > MAX_BODY) { reject(Object.assign(new Error('too large'), { code: 413 })); req.destroy(); } else chunks.push(c); });
    req.on('end', () => { try { resolve(chunks.length ? JSON.parse(Buffer.concat(chunks)) : {}); } catch { reject(Object.assign(new Error('bad json'), { code: 400 })); } });
  });

  const server = http.createServer(async (req, res) => {
    try {
      // Browsers should never talk to this: no Origin header allowed, no CORS.
      if (req.headers.origin) return json(res, 403, { error: 'origin not allowed' });
      const auth = req.headers.authorization ?? '';
      if (!auth.startsWith('Bearer ') || !safeEqual(auth.slice(7), token)) return json(res, 401, { error: 'unauthorized' });
      const url = new URL(req.url, 'http://x');
      const parts = url.pathname.split('/').filter(Boolean); // v1, ...
      if (parts[0] !== 'v1') return json(res, 404, { error: 'not found' });
      const m = req.method;

      if (m === 'GET' && parts[1] === 'status')
        return json(res, 200, { nodeId, items: store.items().length, ops: store.ops.size, peers, retentionHours: effectiveRetention(), defaultRetentionHours: retentionHours });

      if (parts[1] === 'settings' && parts.length === 2) {
        if (m === 'GET') return json(res, 200, { retentionHours: effectiveRetention() });
        if (m === 'PUT') {
          const b = await readBody(req);
          if (!validRetentionHours(b.retentionHours)) return json(res, 400, { error: 'retentionHours must be a number from 1 to 8760' });
          store.add([store.newOp(SETTINGS_ITEM, 'setting', { key: 'retentionHours', value: b.retentionHours }, nodeId)]);
          pruneOnce();
          return json(res, 200, { retentionHours: effectiveRetention() });
        }
      }

      if (m === 'GET' && parts[1] === 'items' && parts.length === 2)
        return json(res, 200, { items: store.items({ includeDone: url.searchParams.get('all') === '1' }) });

      if (m === 'POST' && parts[1] === 'items' && parts.length === 2) {
        const b = await readBody(req);
        if (typeof b.text !== 'string' || !b.text.trim()) return json(res, 400, { error: 'text required' });
        const id = typeof b.id === 'string' && b.id ? b.id : crypto.randomUUID();
        // Idempotent: the same id sent twice (retry, or via both relays) creates one item.
        if (store.isPruned(id)) return json(res, 200, { id, pruned: true });   // already handled and removed by retention
        const existing = store.items({ includeDone: true }).find(i => i.id === id);
        if (!existing) store.add([store.newOp(id, 'create', {
          text: b.text, source: String(b.source ?? 'unknown'), window: b.window ?? null,
          expectsReply: !!b.expectsReply, pauses: Array.isArray(b.pauses) ? b.pauses : [], kind: b.kind ?? 'read' }, nodeId)]);
        return json(res, existing ? 200 : 201, { id });
      }

      if (m === 'POST' && parts[1] === 'items' && parts.length === 4) {
        const id = parts[2], action = parts[3];
        const item = store.items({ includeDone: true }).find(i => i.id === id);
        if (!item) return json(res, 404, { error: 'unknown item' });
        const b = await readBody(req);
        const by = String(b.by ?? 'unknown');
        if (action === 'done' || action === 'dismiss') store.add([store.newOp(id, action, { by }, nodeId)]);
        else if (action === 'reply') {
          if (typeof b.text !== 'string' || !b.text.trim()) return json(res, 400, { error: 'text required' });
          store.add([store.newOp(id, 'reply', { text: b.text, by }, nodeId)]);
          if (item.status === 'open') store.add([store.newOp(id, 'done', { by }, nodeId)]); // answered = handled everywhere (assumed, see goal record)
        } else return json(res, 404, { error: 'unknown action' });
        return json(res, 200, { ok: true });
      }

      // The PC app / agent collects replies: long poll, then marks them taken so they are delivered once.
      if (m === 'POST' && parts[1] === 'replies' && parts[2] === 'take') {
        const b = await readBody(req);
        const waitMs = Math.min(Number(b.waitSeconds ?? 0), 60) * 1000;
        const grab = () => {
          const out = [];
          for (const it of store.items({ includeDone: true }))
            if ((!b.source || it.source === b.source)) for (const r of it.replies) if (!r.taken) out.push({ itemId: it.id, replyId: r.id, text: r.text, at: r.at });
          return out;
        };
        let got = grab();
        const deadline = Date.now() + waitMs;
        while (!got.length && Date.now() < deadline) { await new Promise(r => setTimeout(r, 200)); got = grab(); }
        store.add(got.map(r => store.newOp(r.itemId, 'taken', { replyId: r.replyId }, nodeId)));
        return json(res, 200, { replies: got });
      }

      if (m === 'GET' && parts[1] === 'events') {
        res.writeHead(200, { 'content-type': 'text/event-stream', 'cache-control': 'no-cache', connection: 'keep-alive' });
        res.write(`event: hello\ndata: ${JSON.stringify({ nodeId })}\n\n`);
        sse.add(res);
        const ka = setInterval(() => res.write(': keepalive\n\n'), 15000);
        req.on('close', () => { clearInterval(ka); sse.delete(res); });
        return;
      }

      // Peer replication: pull ops after a cursor, push ops. Union merge, so order and repeats do not matter.
      if (m === 'GET' && parts[1] === 'sync') {
        const since = Number(url.searchParams.get('since') ?? 0);
        return json(res, 200, { nodeId, ops: store.opsSince(since), seq: store.seq });
      }
      if (m === 'POST' && parts[1] === 'sync') {
        const b = await readBody(req);
        store.add(Array.isArray(b.ops) ? b.ops : []);
        return json(res, 200, { ok: true });
      }
      return json(res, 404, { error: 'not found' });
    } catch (e) {
      json(res, e.code === 413 || e.code === 400 ? e.code : 500, { error: e.message });
    }
  });

  async function syncOnce() {
    for (const p of peers) {
      try {
        const h = { authorization: `Bearer ${token}`, 'content-type': 'application/json' };
        // Pull. We only advance the cursor on success; the peer's seq is its own arrival counter.
        const pull = await fetch(`${p}/v1/sync?since=${peerCursor.get(p)}`, { headers: h, signal: AbortSignal.timeout(5000) });
        if (pull.ok) { const d = await pull.json(); store.add(d.ops); peerCursor.set(p, d.seq); }
        // Push everything we have not pushed. Cursor here is our own seq.
        const mine = store.opsSince(peerPushed.get(p)).filter(o => o.origin === nodeId);
        const top = store.seq;
        if (mine.length) {
          const push = await fetch(`${p}/v1/sync`, { method: 'POST', headers: h, body: JSON.stringify({ ops: mine }), signal: AbortSignal.timeout(5000) });
          if (!push.ok) continue;
        }
        peerPushed.set(p, top);
      } catch { /* peer down: retry next tick; the phone and PC keep working against whichever relay is up */ }
    }
  }
  const timer = peers.length ? setInterval(syncOnce, syncMs) : null;
  timer?.unref();
  const pruneTimer = pruneMs > 0 ? setInterval(pruneOnce, pruneMs) : null;
  pruneTimer?.unref();
  pruneOnce();

  return { server, store, syncOnce, pruneOnce, close: () => { clearInterval(timer); clearInterval(pruneTimer); for (const r of sse) r.end(); server.close(); } };
}
