// Copies the shared Node client, CLI and MCP server from integrations/ (the source) into plugins/tts/ (a self-contained
// copy: a Claude plugin cannot reach outside its own folder). plugins/tts/test/plugin.test.mjs fails when they differ.
// Usage: node scripts/sync-plugin.mjs
import { copyFileSync, mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const repo = join(dirname(fileURLToPath(import.meta.url)), '..');
for (const file of ['tts-client.mjs', 'cli/tts.mjs', 'mcp/tts-mcp.mjs']) {
  const target = join(repo, 'plugins', 'tts', file);
  mkdirSync(dirname(target), { recursive: true });
  copyFileSync(join(repo, 'integrations', file), target);
  console.log('copied', file);
}
