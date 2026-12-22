// Fails when the patient pages need more than 200 KB of compressed JavaScript (NFR-7 in docs/02-requirements.md).
// It counts every script of the build, so the real first load is smaller.
import { readdirSync, readFileSync } from 'node:fs';
import { gzipSync } from 'node:zlib';

const LIMIT_KB = 200;
const folder = new URL('dist/clinic/browser/', import.meta.url);

const scripts = readdirSync(folder).filter((name) => name.endsWith('.js'));
const size = scripts.reduce(
  (sum, name) => sum + gzipSync(readFileSync(new URL(name, folder))).length,
  0,
);
const kilobytes = Math.ceil(size / 1024);
console.log(`${scripts.length} scripts, ${kilobytes} KB compressed, limit ${LIMIT_KB} KB`);
if (scripts.length === 0 || kilobytes > LIMIT_KB) process.exit(1);
