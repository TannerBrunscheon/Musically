#!/usr/bin/env node
// AC4 legacy-naming audit gate for mission #123.
// Scans production, test, load-test, and script trees for pre-GameRound
// wire/state names that were removed in Slice 3. Patterns are assembled from
// fragments so this audit script does not match its own source text.

import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative } from 'node:path';

const root = process.cwd();
const scopes = ['Musically.API', 'Musically.Web', 'Musically.Tests', 'Musically.LoadTest', 'scripts'];
const skippedDirs = new Set(['bin', 'obj', 'node_modules', 'dist', '.git', 'coverage']);

const denyPatterns = [
  { label: ['Last', 'Round', 'Points'].join(''), regex: new RegExp(['\\bLast', 'RoundPoints\\b'].join('')) },
  { label: ['last', 'Round', 'Points'].join(''), regex: new RegExp(['\\blast', 'RoundPoints\\b'].join('')) },
  { label: ['Current', 'Mask'].join(''), regex: new RegExp(['\\bCurrent', 'Mask\\b'].join('')) },
  { label: ['current', 'Mask'].join(''), regex: new RegExp(['\\bcurrent', 'Mask\\b'].join('')) },
  { label: ['HasSolved', 'CurrentRound'].join(''), regex: new RegExp(['\\bHasSolved', 'CurrentRound\\b'].join('')) },
  { label: ['Round', 'Ended'].join(''), regex: new RegExp(['\\bRound', 'Ended\\b'].join('')) },
  { label: ['clamp', 'TotalRounds'].join(''), regex: new RegExp(['\\bclamp', 'TotalRounds\\b'].join('')) },
  { label: ['MIN_', 'TOTAL_ROUNDS'].join(''), regex: new RegExp(['\\bMIN_', 'TOTAL_ROUNDS\\b'].join('')) },
  { label: ['MAX_', 'TOTAL_ROUNDS'].join(''), regex: new RegExp(['\\bMAX_', 'TOTAL_ROUNDS\\b'].join('')) },
  { label: ['DEFAULT_', 'TOTAL_ROUNDS'].join(''), regex: new RegExp(['\\bDEFAULT_', 'TOTAL_ROUNDS\\b'].join('')) },
  { label: ['show-last-', 'round-points'].join(''), regex: new RegExp(['show-last-', 'round-points'].join('')) },
  { label: ['last-', 'round-points'].join(''), regex: new RegExp(['\\blast-', 'round-points\\b'].join('')) },
  { label: ['apply', 'Round', 'Ended'].join(''), regex: new RegExp(['\\bapply', 'Round', 'Ended\\b'].join('')) },
  { label: ['Get', 'Current', 'Mask'].join(''), regex: new RegExp(['\\bGet', 'Current', 'Mask\\b'].join('')) },
  { label: ['legacy', 'Top', '15'].join(''), regex: new RegExp(['\\blegacy', 'Top', '15\\b'].join('')) },
  { label: ['Round', 'Leaderboard', 'Top15'].join(''), regex: new RegExp(['\\bRound', 'Leaderboard', 'Top15\\b'].join('')) },
];

const replayRoundNumberFiles = new Set([
  'Musically.API/Contracts/Replay/ReplayContracts.cs',
  'Musically.API/Game/Events/GameTapeAccumulator.cs',
  'Musically.API/Game/Events/GameTapeReplayBuilder.cs',
  'Musically.Web/src/types/replay.ts',
  'Musically.Web/src/utils/replayFrame.ts',
  'Musically.Web/src/views/ReplayView.vue',
].map((p) => p.split('/').join('/')));

const replayRoundNumberPatterns = [
  { label: 'replay.round' + 'Number', regex: new RegExp(['\\bround', 'Number\\b'].join('')) },
  { label: 'replay.Round' + 'Number', regex: new RegExp(['\\bRound', 'Number\\b'].join('')) },
];

const violations = [];

function walk(dir) {
  for (const entry of readdirSync(dir)) {
    if (skippedDirs.has(entry)) {
      continue;
    }
    const full = join(dir, entry);
    const st = statSync(full);
    if (st.isDirectory()) {
      walk(full);
      continue;
    }
    if (!st.isFile() || st.size > 5 * 1024 * 1024) {
      continue;
    }
    const content = readFileSync(full);
    if (content.includes(0)) {
      continue;
    }
    const text = content.toString('utf8');
    const rel = relative(root, full).split('\\').join('/');
    const lines = text.split('\n');

    for (const pattern of denyPatterns) {
      for (let i = 0; i < lines.length; i++) {
        if (pattern.regex.test(lines[i])) {
          violations.push(`${rel}:${i + 1}: ${pattern.label}`);
        }
      }
    }

    if (replayRoundNumberFiles.has(rel)) {
      for (const pattern of replayRoundNumberPatterns) {
        for (let i = 0; i < lines.length; i++) {
          if (pattern.regex.test(lines[i])) {
            violations.push(`${rel}:${i + 1}: ${pattern.label}`);
          }
        }
      }
    }
  }
}

for (const scope of scopes) {
  walk(join(root, scope));
}

if (violations.length > 0) {
  console.error(`AC4 legacy-naming audit FAILED with ${violations.length} match(es):`);
  for (const violation of violations) {
    console.error(`  ${violation}`);
  }
  process.exit(1);
}

console.log(`AC4 legacy-naming audit PASSED: 0 matches for ${denyPatterns.length} deny patterns + replay round-number checks.`);
