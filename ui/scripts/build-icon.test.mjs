// @vitest-environment node
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, test } from 'vitest';

const here = fileURLToPath(new URL('.', import.meta.url));

test('app.ico has 9 images in the required sizes', () => {
  const buf = readFileSync(resolve(here, '../../src/PcCleaner.App/app.ico'));
  expect(buf.readUInt16LE(2)).toBe(1); expect(buf.readUInt16LE(4)).toBe(9);
  const sizes = [...Array(9)].map((_, i) => buf[6 + i * 16] || 256).sort((a, b) => a - b);
  expect(sizes).toEqual([16, 20, 24, 32, 40, 48, 64, 128, 256]);
});
test('logo.svg exists and is the main icon', () => { expect(readFileSync(resolve(here, '../public/logo.svg'), 'utf8')).toContain('viewBox="0 0 256 256"'); });
