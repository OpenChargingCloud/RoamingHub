/**
 * Whether the store of a roaming network keeps growing as its compaction waits for witnesses: read from what the hub
 * says, and shown as a card only where it waits.
 */

import '../../test/hub.ts';

import { strict as assert }  from 'node:assert';
import { describe, it }      from 'node:test';

const { compactionCard, trustListWitnessesOf } = await import('./poiCompaction.ts');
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
        assert.equal(root.querySelector('.poi-trust-list-witnesses'), null);

    });

    it('shows the witnesses of the trust lists approved for it, and whether each counts', () => {

        const trustLists = [ {
                                 issuerId:   'DE-TL',
                                 witnesses:  [
                                     { id: 'WITNESS-A', organization: 'A', status: 'counts',  networks: [ 'QN' ], text: "It counts, of the organization 'A', for 'QN'." },
                                     { id: 'WITNESS-B', organization: 'B', status: 'warning', networks: [ 'qn' ], text: "It counts for nothing until it is named in 'allowWarnings'." },
                                     { id: 'WITNESS-C', organization: 'C', status: 'counts',  networks: [ 'XY' ], text: "It counts, of the organization 'C', for 'XY'." },
                                     { id: 'WITNESS-D',                    status: 'noList',  networks: [],       text: 'It counts for nothing: no list of its curator was accepted yet.' }
                                 ]
                             } ];

        const witnesses = trustListWitnessesOf(trustLists, 'QN');

        assert.deepEqual(witnesses.map(witness => witness.id), [ 'WITNESS-A', 'WITNESS-B', 'WITNESS-D' ]);

        const root = document.createElement('div');

        render(root, compactionCard({ witnessed: 0, requiredWitnesses: 1, text: 'Its store keeps growing.', trustListWitnesses: witnesses }));

        const text = root.textContent ?? '';

        assert.match(text, /Witnesses of trust lists/);
        assert.match(text, /WITNESS-A\s*\(DE-TL\)\s*It counts, of the organization 'A'/);
        assert.match(text, /WITNESS-B\s*\(DE-TL\)\s*It counts for nothing until/);
        assert.doesNotMatch(text, /WITNESS-C/);
        assert.equal(root.querySelectorAll('.poi-trust-list-witness.ok').length,   1);
        assert.equal(root.querySelectorAll('.poi-trust-list-witness.warn').length, 2);

    });

});
