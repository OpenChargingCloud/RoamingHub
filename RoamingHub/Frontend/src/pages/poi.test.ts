/**
 * The points of interest drawn, in a document of happy-dom, against a stand-in POI API: a list at the URL of the
 * page, searched and paged by asking that URL again, and counted by what the API says in X-Total-Count and
 * X-Filtered-Count. And a new roaming network, made below their list by whoever may, and a new party of one.
 */

import { asked, field, open, refused, submit, type, until, type Asked } from '../../test/hub.ts';

import { strict as assert }  from 'node:assert';
import { describe, it }      from 'node:test';

const { addressLine, gridOperatorOf, keysOf, listPathOf, poiCertificatesPage, poiChargingPoolsPage, poiChargingStationModelsPage, poiEnergyMeterModelsPage, poiGridConnectionPointsPage, poiReleasesPage, poiGridEnergyMeterGroupsPage, poiGridEnergyMeterTemplatesPage, poiListPages, poiNetworksPage, poiOperatorListPages, poiOperatorsPage, poiParkingListPages, poiProviderListPages, queryOf, roamingNetworkOf } = await import('./poi.ts');


/** A part of a list, as the POI API answers: the entries, with the counts in the headers. */
function listOf(entries: unknown[], total: number, filtered = total): Response {
    return new Response(JSON.stringify(entries), {
               status:   200,
               headers:  { 'Content-Type': 'application/json', 'X-Total-Count': String(total), 'X-Filtered-Count': String(filtered) }
           });
}

const pools = [
    { '@id': 'DE*EXA*P1', name: { de: 'Jena Nord' },     chargingStationOperator: { '@id': 'DE*EXA', name: { en: 'Example Charging' } },
      address: { street: 'Nordstraße', houseNumber: '1', postalCode: '07743', city: { de: 'Jena' }, country: 'DEU' },
      chargingStations: [ { '@id': 'DE*EXA*S1', EVSEs: [ { '@id': 'DE*EXA*E1*1' }, { '@id': 'DE*EXA*E1*2' } ] } ] },
    { '@id': 'DE*GEF*P1', name: { de: 'Jena Paradies' }, chargingStationOperator: { '@id': 'DE*GEF', name: { en: 'GraphDefined' } } },
    { '@id': 'DE*GEF*P2', name: { de: 'Berlin Mitte' },  chargingStationOperator: { '@id': 'DE*GEF', name: { en: 'GraphDefined' } } }
];

const operators = [
    { '@id': 'DE*EXA', name: { en: 'Example Charging' } },
    { '@id': 'DE*GEF', name: { en: 'GraphDefined' } }
];

/** The stand-in POI API: the pools searched by name and operator, narrowed to an operator, and paged. */
function poiAPI({ path, query }: Asked): unknown {

    if (path === '/poi/RNs')
        return listOf([ { '@id': 'rn1', name: { en: 'Roaming Network 1' } } ], 1);

    if (path === '/poi/RNs/rn1/CSOs')
        return listOf(operators, 2);

    if (path === '/poi/RNs/rn1/CPs')
    {

        const words     = (query.get('match') ?? '').toLowerCase().split(' ').filter(Boolean);
        const operator  = query.get('operatorId');
        const matching  = pools.filter(pool => (!operator || pool.chargingStationOperator['@id'] === operator) &&
                                               words.every(word => JSON.stringify(pool).toLowerCase().includes(word)));
        const offset    = Number(query.get('offset') ?? 0);
        const limit     = Number(query.get('limit')  ?? 1000);

        return listOf(matching.slice(offset, offset + limit), pools.length, matching.length);

    }

    if (path === '/poi/RNs/rn1/GOs/DE*NET/GCPs')
        return listOf([ { '@id': 'GCP1', name: { de: 'Netzanschluss 1' }, voltageLevel: 'LowVoltage',
                          address: { street: 'Netzweg', houseNumber: '1', postalCode: '07743', city: { de: 'Jena' }, country: 'DEU' } } ], 1);

    if (path === '/poi/RNs/rn1/CSMs/GraphDefined/models')
        return listOf([ { '@id': 'GD-DC300', name: { en: 'GraphDefined DC 300' }, versions: [ '1.0', '1.1' ], maxPower: 300000 } ], 1);

    if (path === '/poi/RNs/rn1/EMMs/KERNBERG/models')
        return listOf([ { '@id': 'KDM-500', versions: [ '2.1' ], accuracyClass: 'B' } ], 1);

    if (path === '/poi/RNs/rn1/TSMs/GraphDefined/TSs')
        return listOf([ { '@id': 'chargy-1.5.0', name: { en: 'Chargy' }, version: '1.5.0', supportUntil: '2031-12-31T23:59:59.999Z' } ], 1);

    if (path === '/poi/RNs/rn1/CABs/PTB/TSCs')
        return listOf([ { '@id': 'PTB-2026-0042', chargingStationModel: 'GD-DC300', chargingStationModelVersion: '1.0', legislation: 'MID',
                          verifiedTransparencySoftwareIds: [ 'chargy-1.5.0' ], compatibleTransparencySoftwareIds: [] } ], 1);

    if (path === '/poi/RNs/rn1/GOs/DE*NET/EMTs')
        return listOf([ { '@id': 'net-grid-meters', name: { en: 'Grid meters' }, manufacturerId: 'ZAP', modelId: 'ZAP-1' } ], 1);

    if (path === '/poi/RNs/rn1/GOs/DE*NET/EMGs')
        return listOf([ { '@id': 'net-all-grid-meters', name: { en: 'All grid meters' }, energyMeterIds: [ 'grid-meter-1', 'grid-meter-2' ] } ], 1);

    if (path === '/poi/RNs/rn1/CSOs/DE*GEF/EVSEGs')
        return listOf([ { '@id': 'DE*GEF*EG1', EVSEIds: [ 'DE*GEF*E1*1', 'DE*GEF*E1*2' ] } ], 1);

    if (path === '/poi/RNs/rn1/EMPs/DE-GDF/CTOs')
        return listOf([ { '@id': 'gdf-hpc-39', name: { de: 'HPC für 39 ct/kWh' }, chargingTariff: { currency: 'EUR' }, notBefore: '2026-10-01T00:00:00.000Z' } ], 1);

    if (path === '/poi/RNs/rn1/POs/DE*PAR/PSs')
        return listOf([ { '@id': 'space-1', name: { en: 'By the door' }, parkingGarageId: 'garage-1', chargingStationIds: [ 'S1', 'S2' ] } ], 1);

    if (path === '/poi/RNs/rn2/CSOs')
        return new Response(JSON.stringify({ description: "The roaming network 'rn2' is unknown!" }),
                            { status: 404, headers: { 'Content-Type': 'application/json' } });

    return undefined;

}

const rows   = (root: HTMLElement) => [ ...root.querySelectorAll('tbody tr') ].map(row => row.querySelector('code')!.textContent);
const count  = (root: HTMLElement) => root.querySelector('#poi-count')!.textContent!.trim();


describe('the points of interest', () => {

    it('read the roaming network and the query of a page from its URL', () => {

        const url = new URL('http://127.0.0.1/poi/RNs/rn%201/CPs?match=jena&offset=50&limit=10&operatorId=DE*GEF');

        assert.equal(roamingNetworkOf(url), 'rn 1');
        assert.deepEqual(queryOf(url), { match: 'jena', offset: 50, limit: 10, operatorId: 'DE*GEF' });
        assert.deepEqual(queryOf(new URL('http://127.0.0.1/poi/RNs/rn1/CPs?offset=-3&limit=x')),
                         { match: '', offset: 0, limit: 25, operatorId: undefined });

        assert.equal(addressLine({ street: 'Am Paradiesbahnhof', houseNumber: '1', postalCode: '07743', city: { de: 'Jena' }, country: 'DEU' }),
                     'Am Paradiesbahnhof 1, 07743 Jena, DEU');

    });

    it('list the roaming networks, each leading to its page', async () => {

        const root = await open(poiNetworksPage, '/poi/RNs', null, poiAPI, root => root.querySelector('tbody') !== null);

        assert.deepEqual(rows(root), [ 'rn1' ]);
        assert.equal(root.querySelector<HTMLAnchorElement>('tbody a')!.getAttribute('href'), '/poi/RNs/rn1');
        assert.equal(count(root), '1 - 1 of 1');
        assert.equal(asked[0]!.query.get('limit'), '25');

        // Nothing waits there, or the hub does not say: no word of it.
        assert.equal(root.querySelector('.poi-waits'), null);

    });

    it('say in the list of the roaming networks what waits for somebody at this hub', async () => {

        const root = await open(poiNetworksPage, '/poi/RNs', null,
                                one => one.path === '/poi/waiting'
                                           ? { waiting: { rn1: [ "Admitting 'Gamma' waits for somebody at this hub, 'roamingNetworks rn1 admit Gamma'." ] } }
                                           : one.path === '/poi/RNs'
                                                 ? listOf([ { '@id': 'rn1', name: { en: 'Roaming Network 1' } }, { '@id': 'rn2', name: { en: 'Roaming Network 2' } } ], 2)
                                                 : poiAPI(one),
                                root => root.querySelector('tbody') !== null);

        assert.deepEqual(rows(root), [ 'rn1', 'rn2' ]);

        const [ first, second ] = [ ...root.querySelectorAll('tbody tr') ];

        assert.equal(first!.querySelector('.poi-waits')!.textContent!.trim(), 'waits for somebody here');
        assert.match(first!.querySelector('.poi-waiting')!.textContent!, /Admitting 'Gamma' waits for somebody at this hub/);
        assert.equal(second!.querySelector('.poi-waits'),   null);
        assert.equal(second!.querySelector('.poi-waiting'), null);

    });

    it('say in the list of the roaming networks whose store keeps growing as its compaction waits for witnesses', async () => {

        const root = await open(poiNetworksPage, '/poi/RNs', null,
                                one => one.path === '/poi/compaction'
                                           ? { compaction: { rn2: { witnessed: 1, requiredWitnesses: 2, text: 'Its store keeps growing: commits are kept until a checkpoint carrying the quorum of the operator is signed by 2 trusted witness organizations, the latest one is signed by 1.' } } }
                                           : one.path === '/poi/RNs'
                                                 ? listOf([ { '@id': 'rn1', name: { en: 'Roaming Network 1' } }, { '@id': 'rn2', name: { en: 'Roaming Network 2' } } ], 2)
                                                 : poiAPI(one),
                                root => root.querySelector('tbody') !== null);

        const [ first, second ] = [ ...root.querySelectorAll('tbody tr') ];

        assert.equal(first!.querySelector('.poi-store-grows'),  null);
        assert.equal(first!.querySelector('.poi-witnesses'),    null);
        assert.equal(second!.querySelector('.poi-store-grows')!.textContent!.trim(), 'store keeps growing');
        assert.match(second!.querySelector('.poi-witnesses')!.textContent!, /signed by 2 trusted witness organizations, the latest one is signed by 1/);
        assert.equal(second!.querySelector('.poi-waits'),       null, 'nothing waits for somebody here');

    });

    it('say in the list of the roaming networks whose pushed commits each takes, and which takes those of anybody', async () => {

        const root = await open(poiNetworksPage, '/poi/RNs', null,
                                one => one.path === '/poi/pushes'
                                           ? { pushes: { rn1: { takes: true,  anybody: true,  text: "takes the commits pushed by anybody: 'poi.pushesFrom' names no peers for it" },
                                                         rn2: { takes: true,  anybody: false, from: [ 'DE-HBB_OTHER' ], text: 'takes pushed commits from DE-HBB_OTHER only' },
                                                         rn3: { takes: false, anybody: false, from: [ 'DE-HBC_OTHER' ], text: 'takes no pushed commits' } },
                                               tokens: [ 'https://hub-a.example/poi' ] }
                                           : one.path === '/poi/RNs'
                                                 ? listOf([ { '@id': 'rn1' }, { '@id': 'rn2' }, { '@id': 'rn3' } ], 3)
                                                 : poiAPI(one),
                                root => root.querySelector('tbody') !== null);

        const [ first, second, third ] = [ ...root.querySelectorAll('tbody tr') ];

        assert.equal(first!.querySelector('.poi-pushes-anybody')!.textContent!.trim(), 'takes pushes from anybody');
        assert.match(first!.querySelector('.poi-pushes')!.textContent!, /^Pushed commits: it takes the commits pushed by anybody/);
        assert.equal(second!.querySelector('.poi-pushes-anybody'), null);
        assert.equal(second!.querySelector('.poi-pushes')!.textContent, 'Pushed commits: it takes pushed commits from DE-HBB_OTHER only.');
        assert.equal(third!.querySelector('.poi-pushes'), null, 'one taking none is not noted');

    });

    it('list the charging pools of every operator, with their operators, addresses and EVSEs', async () => {

        const root = await open(poiChargingPoolsPage, '/poi/RNs/rn1/CPs', null, poiAPI, root => root.querySelector('tbody') !== null);

        assert.deepEqual(rows(root), [ 'DE*EXA*P1', 'DE*GEF*P1', 'DE*GEF*P2' ]);
        assert.equal(count(root), '1 - 3 of 3');

        const first = root.querySelector('tbody tr')!.textContent!.replace(/\s+/g, ' ');
        assert.match(first, /Jena Nord/);
        assert.match(first, /Example Charging DE\*EXA/);
        assert.match(first, /Nordstraße 1, 07743 Jena, DEU/);
        assert.match(first, / 1 2 $/, 'one station with two EVSEs');

        // Each pool leading to its page, below its operator, and its operator to its own.
        assert.deepEqual([ ...root.querySelectorAll<HTMLAnchorElement>('tbody tr:first-child a') ].map(link => link.getAttribute('href')),
                         [ '/poi/RNs/rn1/CSOs/DE*EXA/CPs/DE*EXA*P1', '/poi/RNs/rn1/CSOs/DE*EXA' ]);

        // The operators to narrow the list to, beside every operator.
        assert.deepEqual([ ...root.querySelectorAll('#poi-operator option') ].map(option => option.textContent!.trim()),
                         [ 'every operator', 'Example Charging', 'GraphDefined' ]);

        // The sections of the roaming network, the charging pools marked.
        assert.equal(root.querySelector('.poi-sections a.active')!.textContent!.trim(), 'Charging pools');

    });

    it('search as the API does, and say how many were found among all', async () => {

        const root   = await open(poiChargingPoolsPage, '/poi/RNs/rn1/CPs', null, poiAPI, root => root.querySelector('tbody') !== null);
        const search = root.querySelector<HTMLInputElement>('#poi-search')!;

        search.value = 'jena';
        search.dispatchEvent(new Event('search'));

        await until(() => rows(root).length === 2, 'the search did not narrow the list');

        assert.deepEqual(rows(root), [ 'DE*EXA*P1', 'DE*GEF*P1' ]);
        assert.equal(count(root), '1 - 2 of 2, found among 3');
        assert.equal(asked.at(-1)!.query.get('match'), 'jena');
        assert.equal(asked.at(-1)!.query.get('offset'), null, 'a new search starts at the first page');

        // The address bar says what is shown.
        assert.equal(location.pathname + location.search, '/poi/RNs/rn1/CPs?match=jena');

        search.value = 'hamburg';
        search.dispatchEvent(new Event('search'));

        await until(() => root.querySelector('.hint') !== null, 'a search finding nothing said nothing');
        assert.match(root.querySelector('.hint')!.textContent!, /Nothing matches the search/);

    });

    it('narrow to an operator, and turn the pages', async () => {

        const root = await open(poiChargingPoolsPage, '/poi/RNs/rn1/CPs', null, poiAPI, root => root.querySelector('#poi-operator option[value="DE*GEF"]') !== null);

        const operator = root.querySelector<HTMLSelectElement>('#poi-operator')!;
        operator.value = 'DE*GEF';
        operator.dispatchEvent(new Event('change'));

        await until(() => rows(root).join() === 'DE*GEF*P1,DE*GEF*P2', 'the operator did not narrow the list');
        assert.equal(asked.at(-1)!.query.get('operatorId'), 'DE*GEF');

        const limit = root.querySelector<HTMLSelectElement>('#poi-limit')!;
        limit.value = '10';
        limit.dispatchEvent(new Event('change'));

        await until(() => asked.at(-1)!.query.get('limit') === '10', 'the size of a page was not asked for');

        const previous  = () => root.querySelector<HTMLButtonElement>('#poi-previous')!;
        const next      = () => root.querySelector<HTMLButtonElement>('#poi-next')!;

        await until(() => !next().disabled || rows(root).length === 2, 'the list was not drawn again');
        assert.ok(previous().disabled, 'there is no page before the first');
        assert.ok(next().disabled,     'there is no page after the last');

    });

    it('say why a list could not be loaded, in the words of the API', async () => {

        const root = await open(poiOperatorsPage, '/poi/RNs/rn2/CSOs', null, poiAPI, root => root.querySelector('.error-box') !== null);

        assert.match(root.querySelector('.error-box')!.textContent!, /The roaming network 'rn2' is unknown!/);

    });

    it('list the grid connection points of a grid operator, each leading to its page', async () => {

        assert.equal(gridOperatorOf(new URL('http://127.0.0.1/poi/RNs/rn1/GOs/DE*NET/GCPs')), 'DE*NET');

        const root = await open(poiGridConnectionPointsPage, '/poi/RNs/rn1/GOs/DE*NET/GCPs', null, poiAPI, root => root.querySelector('tbody') !== null);

        assert.equal(root.querySelector('h1')!.textContent!.trim(), 'Grid connection points of DE*NET');
        assert.deepEqual([ ...root.querySelectorAll('tbody tr td') ].map(cell => cell.textContent!.trim()),
                         [ 'GCP1', 'Netzanschluss 1', 'LowVoltage', 'Netzweg 1, 07743 Jena, DEU' ]);
        assert.equal(root.querySelector<HTMLAnchorElement>('tbody a')!.getAttribute('href'), '/poi/RNs/rn1/GOs/DE*NET/GCPs/GCP1');
        assert.equal(root.querySelector('.poi-sections a.active')!.textContent!.trim(), 'Grid operators');

    });

    it('list the models of a charging station and of an energy meter manufacturer, each leading to its page', async () => {

        assert.equal(poiListPages['/poi/RNs/:rn/CSMs/:csm/models'],  poiChargingStationModelsPage);
        assert.equal(poiListPages['/poi/RNs/:rn/EMMs/:emm/models'],  poiEnergyMeterModelsPage);

        const stations = await open(poiChargingStationModelsPage, '/poi/RNs/rn1/CSMs/GraphDefined/models', null, poiAPI, root => root.querySelector('tbody') !== null);

        assert.equal(stations.querySelector('h1')!.textContent!.trim(), 'Models of GraphDefined');
        assert.deepEqual([ ...stations.querySelectorAll('tbody tr td') ].map(cell => cell.textContent!.trim()),
                         [ 'GD-DC300', 'GraphDefined DC 300', '1.0, 1.1', '300 kW' ]);
        assert.equal(stations.querySelector<HTMLAnchorElement>('tbody a')!.getAttribute('href'), '/poi/RNs/rn1/CSMs/GraphDefined/models/GD-DC300');
        assert.equal(stations.querySelector('.poi-sections a.active')!.textContent!.trim(), 'Charging station manufacturers');

        const meters = await open(poiEnergyMeterModelsPage, '/poi/RNs/rn1/EMMs/KERNBERG/models', null, poiAPI, root => root.querySelector('tbody') !== null);

        assert.equal(meters.querySelector('h1')!.textContent!.trim(), 'Models of KERNBERG');
        assert.deepEqual([ ...meters.querySelectorAll('tbody tr td') ].map(cell => cell.textContent!.trim()),
                         [ 'KDM-500', '', '2.1', 'B' ]);
        assert.equal(meters.querySelector('.poi-sections a.active')!.textContent!.trim(), 'Energy meter manufacturers');

    });

    it('list the releases of a transparency software manufacturer and the certificates of a conformity assessment body, each leading to its page', async () => {

        assert.equal(poiListPages['/poi/RNs/:rn/TSMs/:tsm/TSs'],   poiReleasesPage);
        assert.equal(poiListPages['/poi/RNs/:rn/CABs/:cab/TSCs'],  poiCertificatesPage);

        const releases = await open(poiReleasesPage, '/poi/RNs/rn1/TSMs/GraphDefined/TSs', null, poiAPI, root => root.querySelector('tbody') !== null);

        assert.equal(releases.querySelector('h1')!.textContent!.trim(), 'Releases of GraphDefined');
        assert.deepEqual([ ...releases.querySelectorAll('tbody tr td') ].map(cell => cell.textContent!.trim()),
                         [ 'chargy-1.5.0', 'Chargy', '1.5.0', '2031-12-31T23:59:59.999Z' ]);
        assert.equal(releases.querySelector<HTMLAnchorElement>('tbody a')!.getAttribute('href'), '/poi/RNs/rn1/TSMs/GraphDefined/TSs/chargy-1.5.0');
        assert.equal(releases.querySelector('.poi-sections a.active')!.textContent!.trim(), 'Transparency software manufacturers');

        const certificates = await open(poiCertificatesPage, '/poi/RNs/rn1/CABs/PTB/TSCs', null, poiAPI, root => root.querySelector('tbody') !== null);

        assert.equal(certificates.querySelector('h1')!.textContent!.trim(), 'Certificates of PTB');
        assert.deepEqual([ ...certificates.querySelectorAll('tbody tr td') ].map(cell => cell.textContent!.trim()),
                         [ 'PTB-2026-0042', '', 'GD-DC300 1.0', 'MID' ]);
        assert.equal(certificates.querySelector<HTMLAnchorElement>('tbody a')!.getAttribute('href'), '/poi/RNs/rn1/CABs/PTB/TSCs/PTB-2026-0042');
        assert.equal(certificates.querySelector('.poi-sections a.active')!.textContent!.trim(), 'Conformity assessment bodies');

    });

    it('list the energy meter templates and groups of a grid operator and of a charging station operator, each leading to its page', async () => {

        assert.equal(poiListPages['/poi/RNs/:rn/GOs/:go/EMTs'],   poiGridEnergyMeterTemplatesPage);
        assert.equal(poiListPages['/poi/RNs/:rn/GOs/:go/EMGs'],   poiGridEnergyMeterGroupsPage);
        assert.ok   (poiOperatorListPages['/poi/RNs/:rn/CSOs/:cso/EMTs'] !== undefined);
        assert.ok   (poiOperatorListPages['/poi/RNs/:rn/CSOs/:cso/EMGs'] !== undefined);

        const templates = await open(poiGridEnergyMeterTemplatesPage, '/poi/RNs/rn1/GOs/DE*NET/EMTs', null, poiAPI, root => root.querySelector('tbody') !== null);

        assert.equal(templates.querySelector('h1')!.textContent!.trim(), 'Energy meter templates of DE*NET');
        assert.deepEqual([ ...templates.querySelectorAll('tbody tr td') ].map(cell => cell.textContent!.trim()),
                         [ 'net-grid-meters', 'Grid meters', 'ZAP', 'ZAP-1' ]);
        assert.equal(templates.querySelector<HTMLAnchorElement>('tbody a')!.getAttribute('href'), '/poi/RNs/rn1/GOs/DE*NET/EMTs/net-grid-meters');
        assert.equal(templates.querySelector('.poi-sections a.active')!.textContent!.trim(), 'Grid operators');

        // A group collects meters, and gives them nothing.
        const groups = await open(poiGridEnergyMeterGroupsPage, '/poi/RNs/rn1/GOs/DE*NET/EMGs', null, poiAPI, root => root.querySelector('tbody') !== null);

        assert.equal(groups.querySelector('h1')!.textContent!.trim(), 'Energy meter groups of DE*NET');
        assert.deepEqual([ ...groups.querySelectorAll('tbody tr td') ].map(cell => cell.textContent!.trim()),
                         [ 'net-all-grid-meters', 'All grid meters', '2' ]);

    });

    it('list the EVSE groups of a charging station operator, each leading to its page', async () => {

        const root = await open(poiOperatorListPages['/poi/RNs/:rn/CSOs/:cso/EVSEGs']!, '/poi/RNs/rn1/CSOs/DE*GEF/EVSEGs', null, poiAPI, root => root.querySelector('tbody') !== null);

        assert.equal(root.querySelector('h1')!.textContent!.trim(), 'EVSE groups of DE*GEF');
        assert.deepEqual([ ...root.querySelectorAll('tbody tr td') ].map(cell => cell.textContent!.trim()),
                         [ 'DE*GEF*EG1', '', '2' ]);
        assert.equal(root.querySelector<HTMLAnchorElement>('tbody a')!.getAttribute('href'), '/poi/RNs/rn1/CSOs/DE*GEF/EVSEGs/DE*GEF*EG1');
        assert.equal(root.querySelector('.poi-sections a.active')!.textContent!.trim(), 'Charging station operators');

    });

    it('list the charging tariff offers of an e-mobility provider, each leading to its page', async () => {

        const root = await open(poiProviderListPages['/poi/RNs/:rn/EMPs/:emp/CTOs']!, '/poi/RNs/rn1/EMPs/DE-GDF/CTOs', null, poiAPI, root => root.querySelector('tbody') !== null);

        assert.equal(poiListPages['/poi/RNs/:rn/EMPs/:emp/CTOs'], poiProviderListPages['/poi/RNs/:rn/EMPs/:emp/CTOs']);
        assert.equal(root.querySelector('h1')!.textContent!.trim(), 'Charging tariff offers of DE-GDF');
        assert.deepEqual([ ...root.querySelectorAll('tbody tr td') ].map(cell => cell.textContent!.trim()),
                         [ 'gdf-hpc-39', 'HPC für 39 ct/kWh', 'a price in EUR', '2026-10-01T00:00:00.000Z', '' ]);
        assert.equal(root.querySelector<HTMLAnchorElement>('tbody a')!.getAttribute('href'), '/poi/RNs/rn1/EMPs/DE-GDF/CTOs/gdf-hpc-39');

    });

    it('list the parking spaces of a parking operator, each leading to its page', async () => {

        const root = await open(poiParkingListPages['/poi/RNs/:rn/POs/:po/PSs']!, '/poi/RNs/rn1/POs/DE*PAR/PSs', null, poiAPI, root => root.querySelector('tbody') !== null);

        assert.equal(root.querySelector('h1')!.textContent!.trim(), 'Parking spaces of DE*PAR');
        assert.deepEqual([ ...root.querySelectorAll('tbody tr td') ].map(cell => cell.textContent!.trim()),
                         [ 'space-1', 'By the door', 'garage-1', '0', '2' ]);
        assert.equal(root.querySelector<HTMLAnchorElement>('tbody a')!.getAttribute('href'), '/poi/RNs/rn1/POs/DE*PAR/PSs/space-1');
        assert.equal(root.querySelector('.poi-sections a.active')!.textContent!.trim(), 'Parking operators');

    });

    it('lead from a list in short to the page of each entry', async () => {

        const root = await open(poiOperatorsPage, '/poi/RNs/rn1/CSOs', null, poiAPI, root => root.querySelector('tbody') !== null);

        assert.deepEqual([ ...root.querySelectorAll<HTMLAnchorElement>('tbody a') ].map(link => link.getAttribute('href')),
                         [ '/poi/RNs/rn1/CSOs/DE*EXA', '/poi/RNs/rn1/CSOs/DE*GEF' ]);

    });

});


describe('a new roaming network', () => {

    /** The stand-in POI API, and the hub making a roaming network as it is asked to - or saying why not. */
    function making(answer: (body: unknown) => unknown) {
        return (one: Asked): unknown => one.method === 'POST' && one.path === '/poi/RNs'
                                            ? answer(one.body)
                                            : poiAPI(one);
    }

    const listed = (root: HTMLElement) => root.querySelector('tbody') !== null;

    it('is offered below the list to whoever may make one, and to nobody else', async () => {

        const nobody   = await open(poiNetworksPage, '/poi/RNs', null,                  poiAPI, listed);
        assert.equal(nobody.querySelector('#network-form'), null, 'offered to nobody signed in');

        const viewer   = await open(poiNetworksPage, '/poi/RNs', [ 'peers:read' ],      poiAPI, listed);
        assert.equal(viewer.querySelector('#network-form'), null, 'offered to somebody who may not make one');

        const admin    = await open(poiNetworksPage, '/poi/RNs', [ 'poi:edit' ],        poiAPI, listed);
        assert.ok(admin.querySelector('#network-form'), 'not offered to whoever may make one');

    });

    it('reads the keys typed in, one per line, as Base64 or as POI writes a key', () => {

        assert.deepEqual(keysOf('pAECIAEh\n\n  {"key": "pAECIAMh", "notAfter": "2036-01-01T00:00:00.000Z"}  \n', 'identity key'),
                         [ 'pAECIAEh', { key: 'pAECIAMh', notAfter: '2036-01-01T00:00:00.000Z' } ]);

        assert.throws(() => keysOf('{"key": ', 'signing key'), /The signing key 1 begins like JSON and is none/);

    });

    it('is asked for with what was typed in, without keys, and the form emptied once it is made', async () => {

        const root = await open(poiNetworksPage, '/poi/RNs', [ 'poi:edit' ],
                                making(() => ({ message: 'made', roamingNetwork: { '@id': 'QA' }, revision: 0, commitId: 'c0' })),
                                listed);

        assert.equal(root.querySelector('#network-form [name="signingKeys"]'), null, 'asked for keys: its operator is this hub');

        type(field(root, '#network-form', 'id'),    'QA');
        type(field(root, '#network-form', 'name'),  'Quality assurance');

        submit(root, '#network-form');

        await until(() => asked.some(one => one.method === 'POST'), 'the hub was not asked');
        await until(() => field(root, '#network-form', 'id').value === '', 'the form was not emptied');

        assert.deepEqual(asked.find(one => one.method === 'POST')!.body, {
                             '@id':  'QA',
                             name:   { en: 'Quality assurance' }
                         });

    });

    it('says why the hub did not make it, and keeps what was typed in', async () => {

        const root = await open(poiNetworksPage, '/poi/RNs', [ 'poi:edit' ],
                                making(() => refused(409, "This hub serves a roaming network 'QA' already.")),
                                listed);

        type(field(root, '#network-form', 'id'),  'QA');

        submit(root, '#network-form');

        await until(() => root.querySelector('#network-error')!.textContent !== '', 'nothing was said');

        assert.match(root.querySelector('#network-error')!.textContent!, /serves a roaming network 'QA' already/);
        assert.equal(field(root, '#network-form', 'id').value, 'QA');

    });

});


describe('a new manufacturer of a roaming network', () => {

    it('goes, once added, to the list of its kind, as a new party does', () => {
        assert.equal(listPathOf('QA', 'EMMs'),       '/poi/RNs/QA/EMMs');
        assert.equal(listPathOf('Q A', 'CSOs'),      '/poi/RNs/Q%20A/CSOs');
    });

    const listed = (root: HTMLElement) => root.querySelector('tbody') !== null;

    it('is a party: added with the card of a new party, which offers both kinds, and with no card of its own', async () => {

        const admin = await open(poiNetworksPage, '/poi/RNs', [ 'poi:edit' ], poiAPI, listed);

        assert.equal(admin.querySelector('#manufacturer-form'), null, 'a card of its own');
        assert.deepEqual([ ...field<HTMLSelectElement>(admin, '#party-form', 'kind').options ].map(option => option.value).filter(value => value.endsWith('Ms')),
                         [ 'CSMs', 'EMMs', 'TSMs' ]);

    });

});


describe('a new party of a roaming network', () => {

    /** The stand-in POI API, and the hub adding a party as it is asked to - or saying why not. */
    function adding(answer: (one: Asked) => unknown) {
        return (one: Asked): unknown => one.method === 'POST' && one.path.startsWith('/poi/RNs/')
                                            ? answer(one)
                                            : poiAPI(one);
    }

    const listed = (root: HTMLElement) => root.querySelector('tbody') !== null;

    it('is offered below the list to whoever may add one, and to nobody else', async () => {

        const viewer   = await open(poiNetworksPage, '/poi/RNs', [ 'peers:read' ],  poiAPI, listed);
        assert.equal(viewer.querySelector('#party-form'), null, 'offered to somebody who may not add one');

        const admin    = await open(poiNetworksPage, '/poi/RNs', [ 'poi:edit' ],    poiAPI, listed);
        assert.ok(admin.querySelector('#party-form'), 'not offered to whoever may add one');

    });

    it('is asked for at the list of its kind, with its public keys, and the form emptied once it is added', async () => {

        const root = await open(poiNetworksPage, '/poi/RNs', [ 'poi:edit' ],
                                adding(() => ({ message: 'added', revision: 1, commitId: 'c1' })),
                                listed);

        type(field(root, '#party-form', 'roamingNetwork'),                       'QA');
        type(field(root, '#party-form', 'id'),                                   'DE*QAC');
        type(field(root, '#party-form', 'name'),                                 'QA Charging');
        type(field<HTMLTextAreaElement>(root, '#party-form', 'signingKeys'),     'pAECIAEh');
        type(field<HTMLTextAreaElement>(root, '#party-form', 'identityKeys'),    'pAECIAMh1\npAECIAMh2');

        submit(root, '#party-form');

        await until(() => asked.some(one => one.method === 'POST'), 'the hub was not asked');
        await until(() => field(root, '#party-form', 'id').value === '', 'the form was not emptied');

        const post = asked.find(one => one.method === 'POST')!;

        assert.equal(post.path, '/poi/RNs/QA/CSOs');
        assert.deepEqual(post.body, {
                             '@id':         'DE*QAC',
                             name:          { en: 'QA Charging' },
                             signingKeys:   [ 'pAECIAEh' ],
                             identityKeys:  [ 'pAECIAMh1', 'pAECIAMh2' ]
                         });

    });

    it('says that it waits for the signatures of its identity keys, as the proof that it holds them', async () => {

        const root = await open(poiNetworksPage, '/poi/RNs', [ 'poi:edit' ],
                                adding(() => ({ message: 'DE*QAC is added once it signed the change set cs1', status: 'pending', changeSetId: 'cs1', missing: [ 'its identity key' ] })),
                                listed);

        type(field(root, '#party-form', 'roamingNetwork'),                       'QA');
        type(field(root, '#party-form', 'id'),                                   'DE*QAC');
        type(field<HTMLTextAreaElement>(root, '#party-form', 'signingKeys'),     'pAECIAEh');
        type(field<HTMLTextAreaElement>(root, '#party-form', 'identityKeys'),    'pAECIAMh1');

        submit(root, '#party-form');

        const pending = root.querySelector<HTMLElement>('#party-pending')!;

        await until(() => !pending.hidden, 'it was not said that it waits');

        assert.equal(pending.textContent, 'DE*QAC is added once it signed the change set cs1');
        assert.equal(field(root, '#party-form', 'id').value, '', 'the form was not emptied');

    });

    it('adds a grid operator not taking part without keys', async () => {

        const root = await open(poiNetworksPage, '/poi/RNs', [ 'poi:edit' ],
                                adding(() => ({ message: 'added', revision: 1, commitId: 'c1' })),
                                listed);

        type(field(root, '#party-form', 'roamingNetwork'),  'QA');
        type(field(root, '#party-form', 'id'),              'DE*NET');

        const kind = field<HTMLSelectElement>(root, '#party-form', 'kind');
        kind.value = 'GOs';
        kind.dispatchEvent(new Event('change', { bubbles: true }));

        submit(root, '#party-form');

        await until(() => asked.some(one => one.method === 'POST'), 'the hub was not asked');

        const post = asked.find(one => one.method === 'POST')!;

        assert.equal(post.path, '/poi/RNs/QA/GOs');
        assert.deepEqual(post.body, { '@id': 'DE*NET' });

    });

    it('adds a conformity assessment body not taking part without keys, and a transparency software manufacturer with them', async () => {

        const root = await open(poiNetworksPage, '/poi/RNs', [ 'poi:edit' ],
                                adding(() => ({ message: 'added', revision: 1, commitId: 'c1' })),
                                listed);

        type(field(root, '#party-form', 'roamingNetwork'),  'QA');
        type(field(root, '#party-form', 'id'),              'BSI');

        const kind = field<HTMLSelectElement>(root, '#party-form', 'kind');
        kind.value = 'CABs';
        kind.dispatchEvent(new Event('change', { bubbles: true }));

        submit(root, '#party-form');

        await until(() => asked.some(one => one.method === 'POST'), 'the hub was not asked');

        const post = asked.find(one => one.method === 'POST')!;

        assert.equal(post.path, '/poi/RNs/QA/CABs');
        assert.deepEqual(post.body, { '@id': 'BSI' });

        // A transparency software manufacturer comes with its keys, even when none were typed in: the hub refuses it then;
        // so does a charging station or energy meter manufacturer, below.
        asked.length = 0;

        type(field(root, '#party-form', 'roamingNetwork'),  'QA');
        type(field(root, '#party-form', 'id'),              'GraphDefined');
        kind.value = 'TSMs';
        kind.dispatchEvent(new Event('change', { bubbles: true }));

        submit(root, '#party-form');

        await until(() => asked.some(one => one.method === 'POST'), 'the hub was not asked');

        const software = asked.find(one => one.method === 'POST')!;

        assert.equal(software.path, '/poi/RNs/QA/TSMs');
        assert.deepEqual(software.body, { '@id': 'GraphDefined', signingKeys: [], identityKeys: [] });

        asked.length = 0;

        type(field(root, '#party-form', 'roamingNetwork'),  'QA');
        type(field(root, '#party-form', 'id'),              'KERNBERG');
        kind.value = 'EMMs';
        kind.dispatchEvent(new Event('change', { bubbles: true }));

        submit(root, '#party-form');

        await until(() => asked.some(one => one.method === 'POST'), 'the hub was not asked');

        const meters = asked.find(one => one.method === 'POST')!;

        assert.equal(meters.path, '/poi/RNs/QA/EMMs');
        assert.deepEqual(meters.body, { '@id': 'KERNBERG', signingKeys: [], identityKeys: [] });

    });

    it('says why the hub did not add it, and keeps what was typed in', async () => {

        const root = await open(poiNetworksPage, '/poi/RNs', [ 'poi:edit' ],
                                adding(() => refused(403, "The roaming network 'QA' is operated by 'Somebody', not by this hub.")),
                                listed);

        type(field(root, '#party-form', 'roamingNetwork'),                       'QA');
        type(field(root, '#party-form', 'id'),                                   'DE*QAC');
        type(field<HTMLTextAreaElement>(root, '#party-form', 'signingKeys'),     'pAECIAEh');
        type(field<HTMLTextAreaElement>(root, '#party-form', 'identityKeys'),    'pAECIAMh');

        submit(root, '#party-form');

        await until(() => root.querySelector('#party-error')!.textContent !== '', 'nothing was said');

        assert.match(root.querySelector('#party-error')!.textContent!, /is operated by 'Somebody', not by this hub/);
        assert.equal(field(root, '#party-form', 'id').value, 'DE*QAC');

    });

});
