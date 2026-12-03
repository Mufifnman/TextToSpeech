// Local check (no CI): every goal in docs/goals/*.md has a test, a hand check or a reason,
// and every goal id used in a test exists. Usage: node scripts/check-goals.mjs
import { readFileSync, readdirSync, statSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const errors = [];

// goals
const goals = new Map();
const goalDir = join(root, 'docs', 'goals');
for (const f of readdirSync(goalDir).filter(f => f.endsWith('.md'))) {
  for (const line of readFileSync(join(goalDir, f), 'utf8').split('\n')) {
    const m = line.match(/^- \*\*([A-Z]+-\d+)\*\* \[(auto|manual|deferred|retired)(?::\s*([^\]]*))?\]/);
    if (!m) continue;
    const [, id, status, reason] = m;
    if (goals.has(id)) errors.push(`${id}: defined twice`);
    goals.set(id, { status, reason: (reason || '').trim(), file: f });
  }
}

// walk files
function walk(dir, out = []) {
  for (const n of readdirSync(dir)) {
    if (['.git', 'bin', 'obj', 'node_modules'].includes(n)) continue;
    const p = join(dir, n);
    statSync(p).isDirectory() ? walk(p, out) : out.push(p);
  }
  return out;
}
const files = walk(root);
const tested = new Set();
for (const p of files.filter(p => p.endsWith('.cs'))) {
  for (const m of readFileSync(p, 'utf8').matchAll(/Trait\(\s*"Goal"\s*,\s*"([A-Z]+-\d+)"\s*\)/g)) {
    tested.add(m[1]);
    if (!goals.has(m[1])) errors.push(`${p.slice(root.length + 1)}: test names unknown goal ${m[1]}`);
  }
}

// the one goal this script checks itself (PRJ-4): the removed identifiers must not return
const scriptChecked = new Set(['PRJ-4']);
for (const p of files.filter(p => /\.(cs|xaml)$/.test(p) && /[\\/](TextToSpeech|TextToSpeech\.Core|TextToSpeech\.Api)[\\/]/.test(p))) {
  if (/QuestionList|DetectQuestion/.test(readFileSync(p, 'utf8'))) errors.push(`${p.slice(root.length + 1)}: question detection identifier found (PRJ-4)`);
}

const testingDoc = readFileSync(join(root, 'docs', 'testing.md'), 'utf8');
for (const [id, g] of goals) {
  if (g.status === 'auto' && !tested.has(id) && !scriptChecked.has(id)) errors.push(`${id}: [auto] but no test has Trait("Goal", "${id}")`);
  if (g.status === 'manual' && !new RegExp(`\\b${id}\\b`).test(testingDoc)) errors.push(`${id}: [manual] but not in the hand checklist in docs/testing.md`);
  if ((g.status === 'deferred' || g.status === 'retired') && !g.reason) errors.push(`${id}: [${g.status}] needs a reason`);
}

const counts = {};
for (const g of goals.values()) counts[g.status] = (counts[g.status] || 0) + 1;
console.log(`${goals.size} goals:`, counts, `| ${tested.size} goal ids have tests`);
if (errors.length) { console.error(errors.map(e => '  ✗ ' + e).join('\n')); process.exit(1); }
console.log('goals OK');
