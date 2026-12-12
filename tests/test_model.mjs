// TZ=UTC node tests/test_model.js
import {readFileSync} from 'node:fs';
import assert from 'node:assert/strict';
import {view} from '../ubuntu/extension/model.js';

const cases = JSON.parse(readFileSync(new URL('cases.json', import.meta.url)));
for (const c of cases) {
    const v = view(c.status, c.stats, c.now, c.work);
    v.tips = v.tips.map(t => [t.title, t.detail, t.button]);
    for (const [k, want] of Object.entries(c.expect))
        assert.deepEqual(v[k], want, `${c.name}: ${k}`);
}
console.log(`${cases.length} model cases passed`);
