// Operation-log store. Every change is an immutable op with a unique id. State is derived by replaying ops
// in (ts, opId) order. Because ops are only ever added (never edited), merging two instances is a set union,
// so two relays converge no matter the order they hear about ops. This is the standard "grow-only op set" CRDT.
import fs from 'node:fs';
import crypto from 'node:crypto';

export const OP_TYPES = ['create', 'done', 'reply', 'dismiss', 'taken', 'setting', 'prune'];
export const SETTINGS_ITEM = '__settings__';
export const MIN_RETENTION_HOURS = 1, MAX_RETENTION_HOURS = 24 * 365;
export const validRetentionHours = v => typeof v === 'number' && Number.isFinite(v) && v >= MIN_RETENTION_HOURS && v <= MAX_RETENTION_HOURS;
const validSetting = d => d && d.key === 'retentionHours' && validRetentionHours(d.value);

export class Store {
  constructor(file = null) {
    this.file = file;
    this.ops = new Map();   // opId -> op
    this.seq = 0;           // local arrival counter, used as a sync cursor (per instance)
    this.listeners = new Set();
    this.pruned = new Set(); // itemIds removed by retention; their ops are never accepted again (no resurrection)
    if (file && fs.existsSync(file)) {
      for (const line of fs.readFileSync(file, 'utf8').split('\n')) {
        if (!line.trim()) continue;
        try {
          const op = JSON.parse(line);
          if (op.type === 'prune') this.pruned.add(op.itemId);
          this.#insert(op);
        } catch { /* skip a torn last line */ }
      }
      // A prune op may sit after the item's ops in an older file: drop them now.
      for (const [id, op] of this.ops) if (op.type !== 'prune' && this.pruned.has(op.itemId)) this.ops.delete(id);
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
    let removed = false;
    for (const o of ops) {
      if (!o || typeof o.opId !== 'string' || typeof o.itemId !== 'string' || !OP_TYPES.includes(o.type)) continue;
      const op = { opId: o.opId, itemId: o.itemId, type: o.type, ts: Number(o.ts) || Date.now(), data: o.data ?? {}, origin: o.origin ?? 'local' };
      if (op.type === 'setting' && !validSetting(op.data)) continue;
      // Ops for an item that retention already removed are dropped, so a late sync cannot bring it back.
      if (op.type !== 'prune' && this.pruned.has(op.itemId)) continue;
      if (op.type === 'prune') {
        if (this.ops.has(op.opId) || this.pruned.has(op.itemId)) { this.pruned.add(op.itemId); if (!this.ops.has(op.opId)) this.#insert(op); continue; }
        this.pruned.add(op.itemId);
        for (const [id, x] of this.ops) if (x.type !== 'prune' && x.itemId === op.itemId) { this.ops.delete(id); removed = true; }
      }
      if (this.#insert(op)) fresh.push(op);
    }
    if (fresh.length || removed) {
      if (this.file) {
        if (removed) this.#compact();
        else fs.appendFileSync(this.file, fresh.map(o => JSON.stringify(o)).join('\n') + '\n');
      }
      if (fresh.length) for (const l of this.listeners) l(fresh);
    }
    return fresh;
  }

  /** Rewrites the file with only the ops still held (atomic: temp file, then rename). */
  #compact() {
    const tmp = this.file + '.tmp';
    const ops = [...this.ops.values()].sort((a, b) => a.seq - b.seq);
    fs.writeFileSync(tmp, ops.length ? ops.map(o => JSON.stringify(o)).join('\n') + '\n' : '');
    fs.renameSync(tmp, this.file);
  }

  isPruned(itemId) { return this.pruned.has(itemId); }

  /** Replicated settings: the last setting op per key wins, in (ts, opId) order, so every relay agrees. */
  settings() {
    const out = {};
    const sorted = [...this.ops.values()].filter(o => o.type === 'setting').sort((a, b) => a.ts - b.ts || (a.opId < b.opId ? -1 : 1));
    for (const o of sorted) out[o.data.key] = o.data.value;
    return out;
  }

  /**
   * Removes handled items whose handledAt is at or before `now - retentionMs`. Open items are never removed, and
   * neither is an item with a reply that was not collected yet. The prune op id is derived from the item id, so two
   * relays pruning the same item produce the same op and merge without duplicates.
   */
  prune(now, retentionMs, nodeId = 'local') {
    const cutoff = now - retentionMs;
    const doomed = this.items({ includeDone: true })
      .filter(i => i.handledAt !== undefined && i.handledAt <= cutoff && i.replies.every(r => r.taken));
    if (!doomed.length) return [];
    return this.add(doomed.map(i => ({ opId: `prune:${i.id}`, itemId: i.id, type: 'prune', ts: now, data: {}, origin: nodeId })));
  }

  newOp(itemId, type, data = {}, origin = 'local') {
    return { opId: crypto.randomUUID(), itemId, type, ts: Date.now(), data, origin };
  }

  opsSince(seq) { return [...this.ops.values()].filter(o => o.seq > seq); }

  /** Derived items, oldest first. */
  items({ includeDone = false } = {}) {
    const byItem = new Map();
    const sorted = [...this.ops.values()].sort((a, b) => a.ts - b.ts || (a.opId < b.opId ? -1 : 1));
    // Pass 1: every create first. An op can carry the same timestamp as its create (or an earlier one, with clock
    // skew between two machines), and replaying it before the create would silently drop it.
    for (const o of sorted) {
      if (o.type === 'create' && !byItem.has(o.itemId))
        byItem.set(o.itemId, { id: o.itemId, ...o.data, createdAt: o.ts, status: 'open', replies: [], taken: [] });
    }
    // Pass 2: everything else, in (ts, opId) order.
    for (const o of sorted) {
      const it = byItem.get(o.itemId);
      if (!it || o.type === 'create') continue;
      if (o.type === 'done') { it.status = 'done'; it.doneAt = o.ts; it.doneBy = o.data.by ?? null; it.handledAt = Math.min(it.handledAt ?? o.ts, o.ts); }
      else if (o.type === 'dismiss') { it.status = 'dismissed'; it.doneAt = o.ts; it.doneBy = o.data.by ?? null; it.handledAt = Math.min(it.handledAt ?? o.ts, o.ts); }
      else if (o.type === 'reply') it.replies.push({ id: o.opId, text: String(o.data.text ?? ''), at: o.ts, by: o.data.by ?? null, taken: false });
      else if (o.type === 'taken') for (const r of it.replies) if (r.id === o.data.replyId) r.taken = true;
    }
    const all = [...byItem.values()];
    return includeDone ? all : all.filter(i => i.status === 'open');
  }
}
