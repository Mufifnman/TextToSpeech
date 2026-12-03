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
