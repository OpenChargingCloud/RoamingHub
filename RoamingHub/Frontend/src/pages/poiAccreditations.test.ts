/**
 * The accreditations of a calibration laboratory: shown on its page, each with whether it is valid now, and for
 * whoever may edit the points of interest stated, ended now or removed, all of them sent at once to the hub, which
 * signs them as the roaming network operator - or says they wait for the other holders of its keys.
 */

import { asked, open, refused, said, submit, type, until, type Asked } from '../../test/hub.ts';

import { strict as assert }  from 'node:assert';
import { describe, it }      from 'node:test';

const { poiEntityPages }                                          = await import('./poiEntities.ts');
const { poiListPages, sections, partyKinds }                      = await import('./poi.ts');
const { accreditationState, accreditationsOf, sameAccreditation } = await import('./poiAccreditations.ts');

const laboratoryPage = poiEntityPages['/poi/RNs/:rn/CLs/:cl']!;


const valid   = { accreditationBody: 'DAkkS', number: 'D-K-12345-01-00', standard: 'ISO/IEC 17025:2017', itemTypes: [ 'ChargingStation', 'EnergyMeter' ],
                  scope: { en: 'Electrical energy meters' }, scopeURL: 'https://www.dakks.de/em-lab',
                  validFrom: '2025-03-01T00:00:00.000Z', validUntil: '2099-02-28T23:59:59.999Z' };

const ended   = { accreditationBody: 'Akkreditierung Austria', number: 'AA-0815', standard: 'ISO/IEC 17025:2017', itemTypes: [ 'EnergyMeter' ],
                  validFrom: '2020-01-01T00:00:00.000Z', validUntil: '2024-12-31T23:59:59.999Z' };

/** The laboratory EM-LAB of rn1 as the POI API answers, and the hub stating its accreditations as told. */
function poiAPI(stated: (one: Asked) => unknown = () => ({ message: 'changed', revision: 7, commitId: 'c7' })) {

    return (one: Asked): unknown => {

        if (one.method === 'PUT' && one.path === '/poi/RNs/rn1/CLs/EM-LAB/accreditations')
            return stated(one);

        if (one.method === 'GET' && one.path === '/poi/RNs/rn1/CLs/EM-LAB')
            return new Response(JSON.stringify({ '@id': 'EM-LAB', name: { en: 'EM Lab' }, accreditations: [ valid, ended ] }),
                                { status: 200, headers: { 'Content-Type': 'application/json', ETag: '"json:sha256:hex:lab"' } });

        return undefined;

    };

}

const drawn = (root: HTMLElement) => root.querySelector('.poi-accreditations') !== null;


describe('The accreditations of a calibration laboratory', () => {

    it('are a section and a party of a roaming network, with a list and a page', () => {

        assert.ok(sections.some(section => section.segment === 'CLs' && section.label === 'Calibration laboratories'));
        assert.ok(partyKinds.some(kind => kind.segment === 'CLs' && kind.label === 'Calibration laboratory'));
        assert.ok(poiListPages['/poi/RNs/:rn/CLs']);
        assert.ok(laboratoryPage);

    });

    it('are valid between their times, and one by their accreditation body and number without case', () => {

        assert.equal(accreditationState(valid, new Date('2025-02-28T23:59:59Z')), 'not valid yet');
        assert.equal(accreditationState(valid, new Date('2025-03-01T00:00:00Z')), 'valid');
        assert.equal(accreditationState(ended, new Date('2026-12-21T00:00:00Z')), 'ended');

        assert.ok (sameAccreditation(valid, { accreditationBody: 'dakks', number: 'd-k-12345-01-00' }));
        assert.ok(!sameAccreditation(valid, { accreditationBody: 'DAkkS', number: 'D-K-12345-01-01' }));

        assert.deepEqual(accreditationsOf({ accreditations: [ valid, 'no', { number: 'x' } ] }), [ valid ]);
        assert.deepEqual(accreditationsOf({}), []);

    });

    it('are shown on the page of the laboratory, without anything to change them for somebody who may not', async () => {

        const root  = await open(laboratoryPage, '/poi/RNs/rn1/CLs/EM-LAB', null, poiAPI(), drawn);
        const rows  = [ ...root.querySelectorAll('.poi-accreditations tbody tr') ].map(row => [ ...row.querySelectorAll('td') ].map(cell => cell.textContent!.replace(/\s+/g, ' ').trim()));

        assert.equal(root.querySelector('h1')!.textContent!.trim(), 'EM Lab');
        assert.deepEqual(rows, [
            [ 'DAkkS', 'D-K-12345-01-00', 'ISO/IEC 17025:2017', 'ChargingStation, EnergyMeter', '2025-03-01 to 2099-02-28 valid', 'Electrical energy meters register' ],
            [ 'Akkreditierung Austria', 'AA-0815', 'ISO/IEC 17025:2017', 'EnergyMeter', '2020-01-01 to 2024-12-31 ended', '' ]
        ]);
        assert.equal(root.querySelector<HTMLAnchorElement>('.poi-accreditations tbody a')!.getAttribute('href'), 'https://www.dakks.de/em-lab');

        // Not among its fields: a card of its own.
        assert.equal([ ...root.querySelectorAll('.poi-entity .k') ].find(key => key.textContent!.trim() === 'Accreditations'), undefined);
        assert.equal(root.querySelector('.poi-accreditation-form'),   null);
        assert.equal(root.querySelector('.poi-accreditation-remove'), null);

    });

    it('are stated, one of the same accreditation body and number replaced, all of them sent, the page loaded again', async () => {

        const root = await open(laboratoryPage, '/poi/RNs/rn1/CLs/EM-LAB', [ 'poi:edit' ], poiAPI(), drawn);
        const form = root.querySelector<HTMLFormElement>('.poi-accreditation-form')!;

        type(form.querySelector<HTMLInputElement>('[name="accreditationBody"]')!,  'dakks');
        type(form.querySelector<HTMLInputElement>('[name="number"]')!,             'd-k-12345-01-00');
        type(form.querySelector<HTMLInputElement>('[name="validFrom"]')!,          '2025-03-01');
        type(form.querySelector<HTMLInputElement>('[name="validUntil"]')!,         '2031-02-28');
        form.querySelector<HTMLInputElement>('[name="itemType-EnergyMeter"]')!.checked = true;

        submit(root, '.poi-accreditation-form');

        await until(() => asked.some(one => one.method === 'PUT'), 'the hub was not asked');
        await until(() => asked.filter(one => one.method === 'GET' && one.path === '/poi/RNs/rn1/CLs/EM-LAB').length === 2, 'the laboratory was not loaded again');

        assert.deepEqual(asked.find(one => one.method === 'PUT')!.body, [
            ended,
            { accreditationBody: 'dakks', number: 'd-k-12345-01-00', standard: 'ISO/IEC 17025:2017', itemTypes: [ 'EnergyMeter' ],
              validFrom: '2025-03-01T00:00:00.000Z', validUntil: '2031-02-28T23:59:59.999Z' }
        ]);

    });

    it('are for charging stations, energy meters or both, and say so before asking the hub', async () => {

        const root = await open(laboratoryPage, '/poi/RNs/rn1/CLs/EM-LAB', [ 'poi:edit' ], poiAPI(), drawn);
        const form = root.querySelector<HTMLFormElement>('.poi-accreditation-form')!;

        type(form.querySelector<HTMLInputElement>('[name="accreditationBody"]')!,  'DAkkS');
        type(form.querySelector<HTMLInputElement>('[name="number"]')!,             'D-K-2');
        type(form.querySelector<HTMLInputElement>('[name="validFrom"]')!,          '2025-03-01');
        type(form.querySelector<HTMLInputElement>('[name="validUntil"]')!,         '2031-02-28');

        submit(root, '.poi-accreditation-form');

        assert.match(root.querySelector('.poi-accreditations-error')!.textContent!, /charging stations, energy meters, or both/);
        assert.equal(asked.some(one => one.method === 'PUT'), false);

    });

    it('end now, kept with the time they ended, only where they are valid', async () => {

        const root = await open(laboratoryPage, '/poi/RNs/rn1/CLs/EM-LAB', [ 'poi:edit' ], poiAPI(), drawn);
        const ends = root.querySelectorAll<HTMLButtonElement>('.poi-accreditation-end');

        assert.equal(ends.length, 1);

        const before = Date.now();
        ends[0]!.click();

        await until(() => asked.some(one => one.method === 'PUT'), 'the hub was not asked');

        const body = asked.find(one => one.method === 'PUT')!.body as typeof valid[];

        assert.equal(body.length, 2);
        assert.deepEqual({ ...body[0], validUntil: '' }, { ...valid, validUntil: '' });
        assert.ok(Date.parse(body[0]!.validUntil) >= before - 1000 && Date.parse(body[0]!.validUntil) <= Date.now());
        assert.deepEqual(body[1], ended);

    });

    it('are removed once confirmed, and wait for the other holders of the keys of the operator, as the hub says', async () => {

        const root = await open(laboratoryPage, '/poi/RNs/rn1/CLs/EM-LAB', [ 'poi:edit' ],
                                poiAPI(() => ({ message: 'The accreditations wait for the other holders.', status: 'pending', changeSetId: 'cs1', missing: [ 'beta' ] })),
                                drawn);

        root.querySelectorAll<HTMLButtonElement>('.poi-accreditation-remove')[1]!.click();

        await until(() => asked.some(one => one.method === 'PUT'), 'the hub was not asked');
        await until(() => !root.querySelector<HTMLElement>('.poi-accreditations-pending')!.hidden, 'what it waits for was not shown');

        assert.match(said.at(-1)!, /Remove the accreditation AA-0815 of Akkreditierung Austria\?/);
        assert.deepEqual(asked.find(one => one.method === 'PUT')!.body, [ valid ]);
        assert.equal(root.querySelector('.poi-accreditations-pending')!.textContent, 'The accreditations wait for the other holders.');

    });

    it('say why the hub refused them, in its words', async () => {

        const root = await open(laboratoryPage, '/poi/RNs/rn1/CLs/EM-LAB', [ 'poi:edit' ],
                                poiAPI(() => refused(403, "This hub does not operate the roaming network 'rn1'!")),
                                drawn);

        root.querySelectorAll<HTMLButtonElement>('.poi-accreditation-remove')[0]!.click();

        await until(() => root.querySelector('.poi-accreditations-error')!.textContent !== '', 'the refusal was not shown');

        assert.match(root.querySelector('.poi-accreditations-error')!.textContent!, /does not operate the roaming network 'rn1'/);

    });

});
