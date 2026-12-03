// Operation-log store. Every change is an immutable op with a unique id. State is derived by replaying ops
// in (ts, opId) order. Because ops are only ever added (never edited), merging two instances is a set union,
// so two relays converge no matter the order they hear about ops. This is the standard "grow-only op set" CRDT.
import fs from 'node:fs';
import crypto from 'node:crypto';

export class Store {
  constructor(file = null) {
    this.file = file;
    this.ops = new Map();   // opId -> op
    this.seq = 0;           // local arrival counter, used as a sync cursor (per instance)
    this.listeners = new Set();
    if (file && fs.existsSync(file)) {
      for (const line of fs.readFileSync(file, 'utf8').split('\n')) {
        if (!line.trim()) continue;
        try { this.#insert(JSON.parse(line)); } catch { /* skip a torn last line */ }
      }
    }
  }
  onChange(fn) { this.listeners.add(fn); return () => this.listeners.delete(fn); }

  #insert(op) {
    if (this.ops.has(op.opId)) return false;
    op.seq = ++this.seq;
    this.ops.set(op.opId, op);
    return true;
  }

  /** Adds ops (local or from a peer). Returns the ops that were new. */
  add(ops) {
    const fresh = [];
    for (const o of ops) {
      if (!o || typeof o.opId !== 'string' || typeof o.itemId !== 'string' || !['create', 'done', 'reply', 'dismiss', 'taken'].includes(o.type)) continue;
      const op = { opId: o.opId, itemId: o.itemId, type: o.type, ts: Number(o.ts) || Date.now(), data: o.data ?? {}, origin: o.origin ?? 'local' };
      if (this.#insert(op)) fresh.push(op);
    }
    if (fresh.length) {
      if (this.file) fs.appendFileSync(this.file, fresh.map(o => JSON.stringify(o)).join('\n') + '\n');
      for (const l of this.listeners) l(fresh);
    }
    return fresh;
  }

  newOp(itemId, type, data = {}, origin = 'local') {
    return { opId: crypto.randomUUID(), itemId, type, ts: Date.now(), data, origin };
  }

  opsSince(seq) { return [...this.ops.values()].filter(o => o.seq > seq); }

  /** Derived items, oldest first. */
  items({ includeDone = false } = {}) {
    const byItem = new Map();
    const sorted = [...this.ops.values()].sort((a, b) => a.ts - b.ts || (a.opId < b.opId ? -1 : 1));
    for (const o of sorted) {
      let it = byItem.get(o.itemId);
      if (o.type === 'create') {
        if (!it) byItem.set(o.itemId, it = { id: o.itemId, ...o.data, createdAt: o.ts, status: 'open', replies: [], taken: [] });
        continue;
      }
      if (!it) continue; // op for an item we have not heard of yet; replay order fixes it on next merge
      if (o.type === 'done') { it.status = 'done'; it.doneAt = o.ts; it.doneBy = o.data.by ?? null; }
      else if (o.type === 'dismiss') { it.status = 'dismissed'; it.doneAt = o.ts; it.doneBy = o.data.by ?? null; }
      else if (o.type === 'reply') it.replies.push({ id: o.opId, text: String(o.data.text ?? ''), at: o.ts, by: o.data.by ?? null, taken: false });
      else if (o.type === 'taken') for (const r of it.replies) if (r.id === o.data.replyId) r.taken = true;
    }
    const all = [...byItem.values()];
    return includeDone ? all : all.filter(i => i.status === 'open');
  }
}
