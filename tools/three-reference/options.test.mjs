import assert from 'node:assert/strict';
import test from 'node:test';
import { parseOptions } from './options.mjs';

test('the documented forms are read', () => {
  assert.deepEqual(parseOptions([]), {});
  assert.deepEqual(parseOptions(['--gallery', '--out', '/tmp/one']), { gallery: true, out: '/tmp/one' });
  assert.deepEqual(parseOptions(['--only', 'a,b', '--chrome', '/c', '--out', 'x']), { only: 'a,b', chrome: '/c', out: 'x' });
  assert.deepEqual(parseOptions(['--loader', '--chrome', '/c']), { loader: true, chrome: '/c' });
});

test('nothing that could render into the committed goldens by mistake is accepted', () => {
  for (const args of [['--out'], ['--out', ''], ['--out', ' '], ['--out', '--gallery'], ['--out=/tmp/one'], ['--out='], ['--ouput', 'x'],
    ['/tmp/one'], ['--out', 'a', '--out', 'b'], ['--only'], ['--loader', '--out', 'x'], ['--loader', '--gallery'], ['--only', 'a']]) {
    const all = args[0].startsWith('--loader') ? args : ['--gallery', ...args];
    assert.throws(() => parseOptions(all), Error, all.join(' '));
  }
});
