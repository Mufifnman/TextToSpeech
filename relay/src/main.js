import { createRelay } from './server.js';
import { Store } from './store.js';

const token = process.env.TTS_RELAY_TOKEN;
if (!token) { console.error('Set TTS_RELAY_TOKEN (at least 16 characters).'); process.exit(1); }
const peers = (process.env.TTS_RELAY_PEERS ?? '').split(',').map(s => s.trim()).filter(Boolean);
const relay = createRelay({
  token, peers,
  store: new Store(process.env.TTS_RELAY_DATA ?? '/data/relay.ndjson'),
  nodeId: process.env.TTS_RELAY_NODE_ID,
  retentionHours: Number(process.env.TTS_RELAY_RETENTION_HOURS ?? 24),   // initial default; the phone can change it (replicated setting)
});
const port = Number(process.env.PORT ?? 47900);
const host = process.env.TTS_RELAY_HOST ?? '0.0.0.0'; // inside a container; publish only on a private/Tailscale interface
relay.server.listen(port, host, () => console.log(`tts-relay listening on ${host}:${port}, peers: ${peers.join(', ') || 'none'}`));
for (const s of ['SIGINT', 'SIGTERM']) process.on(s, () => { relay.close(); process.exit(0); });
