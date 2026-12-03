import test from 'node:test';
import assert from 'node:assert/strict';
import { createRelay } from '../src/server.js';
import { Store } from '../src/store.js';

const TOKEN = 'a-long-enough-test-token';
const H = { authorization: `Bearer ${TOKEN}`, 'content-type': 'application/json' };

async function start(opts = {}) {
  const r = createRelay({ token: TOKEN, syncMs: 50, ...opts });
  await new Promise(res => r.server.listen(0, '127.0.0.1', res));
  r.url = `http://127.0.0.1:${r.server.address().port}`;
  return r;
}
const post = (r, path, body) => fetch(r.url + path, { method: 'POST', headers: H, body: JSON.stringify(body ?? {}) });
const get = (r, path) => fetch(r.url + path, { headers: H }).then(x => x.json());

test('rejects missing/wrong token and browser origins', async () => {
  const r = await start();
  assert.equal((await fetch(r.url + '/v1/items')).status, 401);
  assert.equal((await fetch(r.url + '/v1/items', { headers: { authorization: 'Bearer nope' } })).status, 401);
  assert.equal((await fetch(r.url + '/v1/items', { headers: { ...H, origin: 'http://evil' } })).status, 403);
  r.close();
});

test('goal: a notification is listed, and answering it marks it done everywhere and delivers the reply once', async () => {
  const r = await start();
  const { id } = await (await post(r, '/v1/items', { text: 'Ship it?', source: 'claude-code', expectsReply: true })).json();
  assert.equal((await get(r, '/v1/items')).items.length, 1);
  await post(r, `/v1/items/${id}/reply`, { text: 'yes', by: 'iphone' });
  assert.equal((await get(r, '/v1/items')).items.length, 0);           // no longer open
  const first = await (await post(r, '/v1/replies/take', { source: 'claude-code' })).json();
  assert.deepEqual(first.replies.map(x => x.text), ['yes']);
  const second = await (await post(r, '/v1/replies/take', { source: 'claude-code' })).json();
  assert.equal(second.replies.length, 0);                                // delivered exactly once
  r.close();
});

test('same id posted twice creates one item (retries and dual relays are safe)', async () => {
  const r = await start();
  await post(r, '/v1/items', { id: 'x1', text: 'hello' });
  assert.equal((await post(r, '/v1/items', { id: 'x1', text: 'hello' })).status, 200);
  assert.equal((await get(r, '/v1/items')).items.length, 1);
  r.close();
});

test('goal: two relays converge, and either alone keeps working', async () => {
  const a = await start({ nodeId: 'A' });
  const b = await start({ nodeId: 'B' });
  const a2 = createRelay({ token: TOKEN, nodeId: 'A', store: a.store, peers: [b.url], syncMs: 50 });
  const b2 = createRelay({ token: TOKEN, nodeId: 'B', store: b.store, peers: [a.url], syncMs: 50 });
  // Write to A while B is "down" from A's view (just don't sync yet), and write to B independently.
  const { id } = await (await post(a, '/v1/items', { text: 'from a', source: 's' })).json();
  await post(b, '/v1/items', { text: 'from b', source: 's' });
  await post(b, `/v1/items/${id}/done`, { by: 'phone' }).catch(() => {}); // unknown on B yet: 404, fine
  await a2.syncOnce(); await b2.syncOnce(); await a2.syncOnce(); await b2.syncOnce();
  for (const r of [a, b]) assert.equal((await get(r, '/v1/items')).items.length, 2);
  await post(b, `/v1/items/${id}/done`, { by: 'phone' });
  await a2.syncOnce(); await b2.syncOnce();
  for (const r of [a, b]) assert.deepEqual((await get(r, '/v1/items')).items.map(i => i.text), ['from b']);
  [a, b, a2, b2].forEach(r => r.close());
});

test('store survives restart and ignores a torn last line', async () => {
  const fs = await import('node:fs'); const os = await import('node:os'); const path = await import('node:path');
  const f = path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'relay-')), 'r.ndjson');
  const s1 = new Store(f);
  s1.add([s1.newOp('i1', 'create', { text: 'hi', source: 's' })]);
  fs.appendFileSync(f, '{"opId":"torn');
  const s2 = new Store(f);
  assert.equal(s2.items().length, 1);
});

test('replies/take long-polls and returns as soon as a reply arrives', async () => {
  const r = await start();
  const { id } = await (await post(r, '/v1/items', { text: 'q?', source: 'agent-1' })).json();
  const pending = post(r, '/v1/replies/take', { source: 'agent-1', waitSeconds: 5 }).then(x => x.json());
  setTimeout(() => post(r, `/v1/items/${id}/reply`, { text: 'later', by: 'iphone' }), 300);
  const got = await pending;
  assert.deepEqual(got.replies.map(x => x.text), ['later']);
  r.close();
});

test('replies are only delivered to the source that asked', async () => {
  const r = await start();
  const { id } = await (await post(r, '/v1/items', { text: 'q?', source: 'agent-1' })).json();
  await post(r, `/v1/items/${id}/reply`, { text: 'x' });
  assert.equal((await (await post(r, '/v1/replies/take', { source: 'agent-2' })).json()).replies.length, 0);
  assert.equal((await (await post(r, '/v1/replies/take', { source: 'agent-1' })).json()).replies.length, 1);
  r.close();
});

test('rejects bad input: empty text, unknown item, oversized body, bad json', async () => {
  const r = await start();
  assert.equal((await post(r, '/v1/items', { text: '  ' })).status, 400);
  assert.equal((await post(r, '/v1/items/nope/done', {})).status, 404);
  assert.equal((await fetch(r.url + '/v1/items', { method: 'POST', headers: H, body: '{bad' })).status, 400);
  assert.equal((await fetch(r.url + '/v1/items', { method: 'POST', headers: H, body: 'x'.repeat(1_100_000) }).catch(() => ({ status: 413 }))).status, 413);
  r.close();
});

test('dismiss removes an item for everyone and a late reply to a dismissed item is still recorded once', async () => {
  const a = await start({ nodeId: 'A' }); const b = await start({ nodeId: 'B' });
  const a2 = createRelay({ token: TOKEN, nodeId: 'A', store: a.store, peers: [b.url], syncMs: 50 });
  const b2 = createRelay({ token: TOKEN, nodeId: 'B', store: b.store, peers: [a.url], syncMs: 50 });
  const { id } = await (await post(a, '/v1/items', { text: 'hi', source: 's' })).json();
  await a2.syncOnce(); await b2.syncOnce();
  await post(a, `/v1/items/${id}/dismiss`, { by: 'pc' });
  await post(b, `/v1/items/${id}/reply`, { text: 'ok', by: 'iphone' });   // concurrent with the dismiss
  for (let i = 0; i < 3; i++) { await a2.syncOnce(); await b2.syncOnce(); }
  for (const r of [a, b]) {
    assert.equal((await get(r, '/v1/items')).items.length, 0);
    const all = (await get(r, '/v1/items?all=1')).items;
    assert.equal(all[0].replies.length, 1);
  }
  [a, b, a2, b2].forEach(r => r.close());
});

test('a peer that is down does not break the other; it catches up when back', async () => {
  const a = await start({ nodeId: 'A' });
  const b = await start({ nodeId: 'B' });
  const a2 = createRelay({ token: TOKEN, nodeId: 'A', store: a.store, peers: ['http://127.0.0.1:1'], syncMs: 50 }); // dead peer
  await post(a, '/v1/items', { text: 'while b is away', source: 's' });
  await a2.syncOnce();                                              // must not throw
  assert.equal((await get(a, '/v1/items')).items.length, 1);
  const a3 = createRelay({ token: TOKEN, nodeId: 'A', store: a.store, peers: [b.url], syncMs: 50 });
  await a3.syncOnce();
  assert.equal((await get(b, '/v1/items')).items.length, 1);
  [a, b, a2, a3].forEach(r => r.close());
});

test('SSE announces new ops', async () => {
  const r = await start();
  const res = await fetch(r.url + '/v1/events', { headers: H });
  const reader = res.body.getReader();
  await post(r, '/v1/items', { text: 'ping', source: 's' });
  let buf = ''; const dec = new TextDecoder();
  while (!buf.includes('event: ops')) { const { value } = await reader.read(); buf += dec.decode(value); }
  assert.match(buf, /ping/);
  await reader.cancel(); r.close();
});

// ---- retention: handled items move to Read and are deleted after the retention time ----
const HOUR = 3_600_000;
const sleep = ms => new Promise(r => setTimeout(r, ms));
function clockedRelay(opts = {}) {
  const clock = { t: Date.now() };
  return start({ pruneMs: 0, now: () => clock.t, ...opts }).then(r => Object.assign(r, { clock }));
}
const ids = async (r, all = true) => (await get(r, `/v1/items${all ? '?all=1' : ''}`)).items.map(i => i.id).sort();

test('retention: handled items get handledAt, stay listed as read, and unread items are never pruned', async () => {
  const r = await clockedRelay({ retentionHours: 24 });
  await post(r, '/v1/items', { id: 'open', text: 'still waiting' });
  await post(r, '/v1/items', { id: 'read1', text: 'handled' });
  await post(r, '/v1/items/read1/done', { by: 'phone' });
  const read = (await get(r, '/v1/items?all=1')).items.find(i => i.id === 'read1');
  assert.equal(read.status, 'done');
  assert.ok(read.handledAt > 0);
  r.clock.t += 23 * HOUR; r.pruneOnce();
  assert.deepEqual(await ids(r), ['open', 'read1']);               // inside retention: still listed as read
  r.clock.t += 2 * HOUR; r.pruneOnce();                            // 25 h after handled
  assert.deepEqual(await ids(r), ['open']);                        // read item deleted
  r.clock.t += 1000 * HOUR; r.pruneOnce();
  assert.deepEqual(await ids(r), ['open']);                        // unread never pruned, however old
  r.close();
});

test('retention: dismissed and answered items count as read; an uncollected reply is never lost', async () => {
  const r = await clockedRelay({ retentionHours: 1 });
  await post(r, '/v1/items', { id: 'd', text: 'dismiss me' });
  await post(r, '/v1/items/d/dismiss', { by: 'phone' });
  await post(r, '/v1/items', { id: 'a', text: 'answer me', source: 'agent', expectsReply: true });
  await post(r, '/v1/items/a/reply', { text: 'yes', by: 'phone' });
  r.clock.t += 2 * HOUR; r.pruneOnce();
  assert.deepEqual(await ids(r), ['a']);                           // dismissed pruned; answered kept: reply not collected yet
  const took = await (await post(r, '/v1/replies/take', { source: 'agent' })).json();
  assert.deepEqual(took.replies.map(x => x.text), ['yes']);        // the agent still gets it exactly once
  r.pruneOnce();
  assert.deepEqual(await ids(r), []);                              // collected, so now it can go
  r.close();
});

test('retention setting: PUT validates, status reads it, and the new value applies at once', async () => {
  const r = await clockedRelay({ retentionHours: 24 });
  assert.equal((await get(r, '/v1/status')).retentionHours, 24);
  assert.equal((await fetch(r.url + '/v1/settings', { method: 'PUT', headers: H, body: JSON.stringify({ retentionHours: 0 }) })).status, 400);
  assert.equal((await fetch(r.url + '/v1/settings', { method: 'PUT', headers: H, body: JSON.stringify({ retentionHours: 'x' }) })).status, 400);
  assert.equal((await fetch(r.url + '/v1/settings', { method: 'PUT', headers: H, body: JSON.stringify({ retentionHours: 99999 }) })).status, 400);
  await post(r, '/v1/items', { id: 'h', text: 'handled' });
  await post(r, '/v1/items/h/done', { by: 'phone' });
  r.clock.t += 3 * HOUR;
  assert.deepEqual(await ids(r), ['h']);                            // 24 h default: kept
  const put = await fetch(r.url + '/v1/settings', { method: 'PUT', headers: H, body: JSON.stringify({ retentionHours: 1 }) });
  assert.equal(put.status, 200);
  assert.equal((await get(r, '/v1/status')).retentionHours, 1);
  assert.deepEqual(await ids(r), []);                               // 1 h now: pruned immediately by the PUT
  r.close();
});

test('retention setting replicates between two relays, last writer wins', async () => {
  const a = await clockedRelay({ nodeId: 'A' }), b = await clockedRelay({ nodeId: 'B' });
  const a2 = createRelay({ token: TOKEN, nodeId: 'A', store: a.store, peers: [b.url], syncMs: 50, pruneMs: 0 });
  const b2 = createRelay({ token: TOKEN, nodeId: 'B', store: b.store, peers: [a.url], syncMs: 50, pruneMs: 0 });
  await fetch(a.url + '/v1/settings', { method: 'PUT', headers: H, body: JSON.stringify({ retentionHours: 6 }) });
  await a2.syncOnce(); await b2.syncOnce();
  assert.equal((await get(b, '/v1/status')).retentionHours, 6);     // propagated
  await sleep(5);
  await fetch(b.url + '/v1/settings', { method: 'PUT', headers: H, body: JSON.stringify({ retentionHours: 72 }) });
  await b2.syncOnce(); await a2.syncOnce(); await b2.syncOnce();
  for (const r of [a, b]) assert.equal((await get(r, '/v1/status')).retentionHours, 72);   // later write wins on both
  a2.close(); b2.close(); a.close(); b.close();
});

test('retention: two relays converge after pruning and a late sync never resurrects an item', async () => {
  const a = await clockedRelay({ nodeId: 'A', retentionHours: 1 }), b = await clockedRelay({ nodeId: 'B', retentionHours: 1 });
  const a2 = createRelay({ token: TOKEN, nodeId: 'A', store: a.store, peers: [b.url], syncMs: 50, pruneMs: 0 });
  const b2 = createRelay({ token: TOKEN, nodeId: 'B', store: b.store, peers: [a.url], syncMs: 50, pruneMs: 0 });
  await post(a, '/v1/items', { id: 'x', text: 'to read' });
  await post(a, '/v1/items', { id: 'keep', text: 'unread' });
  await a2.syncOnce(); await b2.syncOnce();
  await post(b, '/v1/items/x/done', { by: 'phone' });
  await a2.syncOnce(); await b2.syncOnce();
  for (const r of [a, b]) assert.deepEqual(await ids(r), ['keep', 'x']);
  // Only A's clock moves on and prunes; B has not pruned yet and still holds every op for x.
  a.clock.t += 2 * HOUR; a.pruneOnce();
  assert.deepEqual(await ids(a), ['keep']);
  // B (old ops, cursor reset as after a restart) syncs with A: the prune wins, x must not come back on either side.
  const b3 = createRelay({ token: TOKEN, nodeId: 'B', store: b.store, peers: [a.url], syncMs: 50, pruneMs: 0 });
  await b3.syncOnce(); await a2.syncOnce(); await b3.syncOnce(); await a2.syncOnce();
  for (const r of [a, b]) assert.deepEqual(await ids(r), ['keep']);
  // Even a direct push of the old ops is ignored.
  const old = [...b.store.ops.values()];
  assert.equal(a.store.add([{ opId: 'late-create', itemId: 'x', type: 'create', ts: Date.now(), data: { text: 'zombie' } }]).length, 0);
  assert.equal(old.some(o => o.itemId === 'x' && o.type !== 'prune'), false);
  // And re-posting the same id does not create it again.
  const again = await (await post(a, '/v1/items', { id: 'x', text: 'to read' })).json();
  assert.equal(again.pruned, true);
  assert.deepEqual(await ids(a), ['keep']);
  a2.close(); b2.close(); b3.close(); a.close(); b.close();
});

test('retention: pruning survives a restart (file compacted, tombstone kept) and shrinks the file', async () => {
  const fs = await import('node:fs'), os = await import('node:os'), path = await import('node:path');
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'relay-'));
  const file = path.join(dir, 'relay.ndjson');
  const store = new Store(file);
  const r = await clockedRelay({ store, retentionHours: 1 });
  await post(r, '/v1/items', { id: 'g', text: 'x'.repeat(2000) });
  await post(r, '/v1/items/g/done', { by: 'phone' });
  const before = fs.statSync(file).size;
  r.clock.t += 2 * HOUR; r.pruneOnce();
  assert.ok(fs.statSync(file).size < before / 2, 'file was compacted');
  r.close();
  const reopened = new Store(file);
  assert.equal(reopened.isPruned('g'), true);
  assert.deepEqual(reopened.items({ includeDone: true }), []);
  assert.equal(reopened.add([{ opId: 'z', itemId: 'g', type: 'create', ts: Date.now(), data: { text: 'again' } }]).length, 0);
  fs.rmSync(dir, { recursive: true, force: true });
});

test('ops with the same timestamp as their create, or an earlier one, are never lost (replay order)', () => {
  for (let i = 0; i < 50; i++) {
    const store = new Store();
    const ts = 1_000_000;
    store.add([
      { opId: `z-${i}`, itemId: 'x', type: 'dismiss', ts, data: { by: 'phone' } },      // sorts before the create by opId
      { opId: `a-${i}`, itemId: 'x', type: 'create', ts, data: { text: 'hi' } },
      { opId: `m-${i}`, itemId: 'y', type: 'done', ts: ts - 5000, data: { by: 'pc' } },  // earlier clock than the create
      { opId: `n-${i}`, itemId: 'y', type: 'create', ts, data: { text: 'yo' } },
    ]);
    const items = store.items({ includeDone: true });
    assert.deepEqual(items.map(x => [x.id, x.status]).sort(), [['x', 'dismissed'], ['y', 'done']]);
    assert.equal(store.items().length, 0);                       // both handled, none open
  }
});
