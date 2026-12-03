# Reaching it from another machine, phone or container

## Today: same PC only **[master]**

The local API binds to `127.0.0.1` / `::1` only. It rejects requests with an `Origin` header (no browsers), a `Host`
other than localhost, and anything without the bearer token. **Do not expose it to the network or port-forward it.**
A caller on another machine cannot reach it directly, by design.

## The designed way across machines: the relay **[PR 45], not merged**

A small relay server sits between agents, the Windows app and the iPhone. All of them are clients of the relay.
This keeps the PC app's own API local while still letting a phone or a remote agent reach Kevin.

```
agent / Windows app --POST /v1/items--> relay A <--sync--> relay B <--POST /v1/items-- agent
                                           ^                  ^
                         iPhone (tries A, then B) ------------+
```

- Source: `relay/` (Node 20+, no dependencies, tiny Docker image). Listens on port 47900.
- Run: `cd relay && TTS_RELAY_TOKEN=<16+ chars> node src/main.js`, or
  `docker run -d -p 47900:47900 -v tts-relay:/data -e TTS_RELAY_TOKEN=... -e TTS_RELAY_PEERS=http://other-machine:47900 tts-relay`.
  Env: `TTS_RELAY_TOKEN` (required), `TTS_RELAY_PEERS` (comma list), `TTS_RELAY_DATA`, `TTS_RELAY_HOST`, `PORT`.
- Send a test with plain HTTP: `curl -H "Authorization: Bearer $TTS_RELAY_TOKEN" -H "Content-Type: application/json" -d '{"text":"Does this work?","source":"test","expectsReply":true}' http://localhost:47900/v1/items`. (The design doc mentions a `tts-send` CLI; it is not in the PR 45 branch listing I checked, so verify before relying on it.)
- Two instances (Kevin's two machines) replicate by merging an append-only operation log (set union), so either one
  alone is enough and they converge when both are up. No leader election.

### Relay protocol (v1), all calls need `Authorization: Bearer <relay token>`, no `Origin` header, 1 MB body cap

| Call | Meaning |
|---|---|
| `POST /v1/items` `{id?, text, source, window?, expectsReply?, pauses?, kind?}` | create a notification. Idempotent on `id` (201 new, 200 existing). |
| `GET /v1/items` (`?all=1` includes done) | open items |
| `POST /v1/items/{id}/reply` `{text, by}` | answer; marks the item done everywhere |
| `POST /v1/items/{id}/done`, `/dismiss` `{by}` | done on all devices / remove everywhere |
| `POST /v1/replies/take` `{source?, waitSeconds<=60}` | the calling agent collects replies, long poll, each delivered once |
| `GET /v1/events` | SSE of changes |
| `GET/POST /v1/sync` | peer replication (`since` cursor, ops list) |
| `GET /v1/status` | node id, counts, peers |

The Windows app side is `RelayForwarder` (`TextToSpeech.Api/Relay`): it posts reads to the relay, tries each relay URL
in order and never fails local reading when a relay is down. Wiring it into the tray app (and embedding a relay in
it) is **[planned]**. Design and open questions: `docs/design/ios-companion.md` **[PR 45]**.

## Tailscale-first **[design, assumed]**

- Local network first; Tailscale gives remote use (phone away from home). Public internet access is a possible
  future feature, not planned now.
- Bind the relay only to the LAN or Tailscale interface (publish the container port on that address, or use
  `TTS_RELAY_HOST=<tailscale ip>`). Reach peers and the phone at the machine's Tailscale name or `100.x` address.
- One shared bearer token for now; per-client scoped tokens are **[planned]**. Tailscale ACLs can restrict who
  reaches port 47900.
- Hosts assumed for the two relay instances: Kevin's Macs "build-a-bot" and "Winnipeg" (to confirm).

## Caller on a different machine: what to do today

Post to the relay (**[PR 45]** once merged; until then run the branch) with `POST /v1/items`, and collect replies with
`replies/take`. Do not tunnel into the PC app's API.
