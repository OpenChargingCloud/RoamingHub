/**
 * Whether the store of a roaming network keeps growing as its compaction waits for witnesses: read from what the hub
 * says, and shown as a card only where it waits.
 */

import '../../test/hub.ts';

import { strict as assert }  from 'node:assert';
import { describe, it }      from 'node:test';

const { compactionCard } = await import('./poiCompaction.ts');
const { render } = await import('@node/view');


describe('the compaction of a roaming network', () => {

    it('shows how many witness organizations signed and how many must', () => {

        const root = document.createElement('div');

        render(root, compactionCard({ witnessed: 1, requiredWitnesses: 2, text: 'Its store keeps growing: commits are kept until a checkpoint carrying the quorum of the operator is signed by 2 trusted witness organizations, the latest one is signed by 1.' }));

        const text = root.textContent ?? '';

        assert.match(text,  /Compaction waits for witnesses/);
        assert.match(text,  /Its store keeps growing/);
        assert.match(text,  /Witness organizations required\s*2/);
        assert.match(text,  /Signed the latest checkpoint\s*1/);
        assert.ok(root.querySelector('.notice.warn'));

    });

});
