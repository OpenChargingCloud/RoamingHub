/**
 * The accreditations of a calibration laboratory (SPECIFICATION.md of WWCP POI, 4.1): what it is accredited for, by
 * which accreditation body, under which number, after which standard, for which types of items, from when until when.
 *
 * - Its page shows them, each with whether it is valid now, not valid yet, or ended.
 * - They are the roaming network operator's, which vets the laboratory against the register of the accreditation body:
 *   whoever may edit the points of interest states one here, ends one now - which keeps the certificates signed while
 *   it held valid - or removes one given by mistake. This hub signs them, all of them at once, as the operator; where
 *   the roaming network takes more holders of its keys, they wait for the others.
 */

import { api, type Accreditation } from '../api/client';
import { auth } from '../auth';
import { must } from '@node/html';
import { errorMessage, field, isChecked } from '@node/ui';
import { anyFormTypedSinceDrawn, unsaved } from '@node/unsaved';
import { html, nothing, type TemplateResult } from '@node/view';


/** The types of items a laboratory calibrates, in their ordinal order, as an accreditation writes them. */
export const itemTypes = [ 'ChargingStation', 'EnergyMeter' ] as const;

/** Whether an accreditation holds at the given time, does not yet, or no longer. */
export function accreditationState(accreditation: Accreditation, now: Date): 'valid' | 'not valid yet' | 'ended' {

    if (now.getTime() < Date.parse(accreditation.validFrom))
        return 'not valid yet';

    if (now.getTime() > Date.parse(accreditation.validUntil))
        return 'ended';

    return 'valid';

}

/** Whether two accreditations are one: of the same accreditation body and number, compared without case. */
export function sameAccreditation(one: Pick<Accreditation, 'accreditationBody' | 'number'>, other: Pick<Accreditation, 'accreditationBody' | 'number'>): boolean {
    return one.accreditationBody.toUpperCase() === other.accreditationBody.toUpperCase() &&
           one.number.           toUpperCase() === other.number.           toUpperCase();
}

/** The accreditations of a laboratory, as POI writes them: none where it has none. */
export function accreditationsOf(entity: unknown): Accreditation[] {

    const accreditations = (entity as Record<string, unknown> | undefined)?.accreditations;

    return Array.isArray(accreditations)
               ? accreditations.filter((accreditation): accreditation is Accreditation =>
                     typeof accreditation === 'object' && accreditation !== null &&
                     typeof (accreditation as Accreditation).accreditationBody === 'string' &&
                     typeof (accreditation as Accreditation).number            === 'string')
               : [];

}

/** The day of a time as POI writes it, e.g. 2030-02-28: what a table needs. */
function dayOf(time: string): string {
    return time.slice(0, 10);
}

/**
 * What is typed into the form of a new accreditation held on the page that draws it into the given content: leaving
 * it asks first. The returned function lets go of it.
 */
export function holdAccreditations(content: ParentNode): () => void {
    return unsaved.heldBy(() => anyFormTypedSinceDrawn(content));
}

const stateClass: Record<ReturnType<typeof accreditationState>, string> = {
    'valid':          'badge ok',
    'not valid yet':  'badge',
    'ended':          'badge warn'
};


/**
 * The card of the accreditations of a calibration laboratory, and for whoever may edit the points of interest, what
 * states, ends or removes one: once done, changed() is called, to load the laboratory again.
 */
export function accreditationsCard(entity:            unknown,
                                   roamingNetworkId:  string,
                                   laboratoryId:      string,
                                   changed:           () => void): TemplateResult {

    const accreditations  = accreditationsOf(entity);
    const editing         = auth.can('poi', 'edit');
    const now             = new Date();

    /** The given accreditations stated by this hub, and what became of them, in the card; the form emptied once sent. */
    async function put(card: HTMLElement, list: Accreditation[], form?: HTMLFormElement): Promise<void> {

        const error    = must<HTMLElement>(card, '.poi-accreditations-error');
        const pending  = must<HTMLElement>(card, '.poi-accreditations-pending');
        error.textContent  = '';
        pending.hidden     = true;

        try
        {

            const stated = await api.poi.setAccreditations(roamingNetworkId, laboratoryId, list);

            form?.reset();

            // Where the roaming network takes more holders of the keys of its operator, it waits for the others.
            if (stated.status === 'pending')
            {
                pending.textContent  = stated.message;
                pending.hidden       = false;
                return;
            }

            changed();

        }
        catch (problem)
        {
            error.textContent = errorMessage(problem);
        }

    }

    function cardOf(event: Event): HTMLElement {
        return (event.currentTarget as HTMLElement).closest<HTMLElement>('.poi-accreditations')!;
    }

    /** The one of the form, in the place of one of the same accreditation body and number, if there is one. */
    function add(event: SubmitEvent): void {

        event.preventDefault();

        const form   = event.currentTarget as HTMLFormElement;
        const card   = cardOf(event);
        const error  = must<HTMLElement>(card, '.poi-accreditations-error');
        const types  = itemTypes.filter(type => isChecked(form, `itemType-${type}`));
        const from   = field(form, 'validFrom');
        const until  = field(form, 'validUntil');
        const scope  = field(form, 'scope');
        const url    = field(form, 'scopeURL');

        if (types.length === 0)
        {
            error.textContent = 'An accreditation is for charging stations, energy meters, or both.';
            return;
        }

        const accreditation: Accreditation = {
            accreditationBody:  field(form, 'accreditationBody'),
            number:             field(form, 'number'),
            standard:           'ISO/IEC 17025:2017',
            itemTypes:          [ ...types ],
            ...(scope ? { scope:    { en: scope } } : {}),
            ...(url   ? { scopeURL: url }           : {}),
            // A day from its beginning until its end, in UTC.
            validFrom:          `${from}T00:00:00.000Z`,
            validUntil:         `${until}T23:59:59.999Z`
        };

        void put(card, [ ...accreditations.filter(held => !sameAccreditation(held, accreditation)), accreditation ], form);

    }

    /** The given one ended now: kept, valid until now. */
    function end(event: Event, held: Accreditation): void {
        void put(cardOf(event), accreditations.map(accreditation => accreditation === held ? { ...held, validUntil: new Date().toISOString() } : accreditation));
    }

    /** The given one removed, given by mistake: the certificates naming it are no longer valid. */
    function remove(event: Event, held: Accreditation): void {

        if (!confirm(`Remove the accreditation ${held.number} of ${held.accreditationBody}? Certificates naming it are no longer valid then; to keep them, end it instead.`))
            return;

        void put(cardOf(event), accreditations.filter(accreditation => accreditation !== held));

    }

    return html`
        <section class="card poi-accreditations">

            <h2><i class="fa-solid fa-award"></i> Accreditations</h2>

            <p class="hint">
                Stated by the operator of the roaming network, which vets the laboratory against the register of the
                accreditation body; a calibration certificate counts where its code names one valid when it was signed.
            </p>

            ${accreditations.length === 0
                ? html`<p class="muted poi-accreditations-none">None: its certificates count only where a verifier does not require an accredited calibration.</p>`
                : html`
                    <div class="table-scroll">
                    <table class="table">
                        <thead><tr><th>Accreditation body</th><th>Number</th><th>Standard</th><th>Items</th><th>Valid</th><th>Scope</th>${editing ? html`<th></th>` : nothing}</tr></thead>
                        <tbody>
                            ${accreditations.map(accreditation => {
                                  const state = accreditationState(accreditation, now);
                                  return html`
                                      <tr>
                                          <td>${accreditation.accreditationBody}</td>
                                          <td><code>${accreditation.number}</code></td>
                                          <td>${accreditation.standard}</td>
                                          <td>${accreditation.itemTypes.join(', ')}</td>
                                          <td>${dayOf(accreditation.validFrom)} to ${dayOf(accreditation.validUntil)} <span class=${stateClass[state]}>${state}</span></td>
                                          <td>${accreditation.scope ? Object.values(accreditation.scope)[0] : ''}
                                              ${accreditation.scopeURL ? html` <a href=${accreditation.scopeURL} target="_blank" rel="noopener noreferrer">register</a>` : nothing}</td>
                                          ${editing
                                              ? html`<td class="actions">
                                                         ${state === 'valid'
                                                             ? html`<button type="button" class="btn small poi-accreditation-end" @click=${(event: Event) => end(event, accreditation)}>End now</button>`
                                                             : nothing}
                                                         <button type="button" class="btn small danger poi-accreditation-remove" @click=${(event: Event) => remove(event, accreditation)}>Remove</button>
                                                     </td>`
                                              : nothing}
                                      </tr>`;
                              })}
                        </tbody>
                    </table>
                    </div>`}

            ${editing
                ? html`
                    <form class="form-stack poi-accreditation-form" @submit=${add}>

                        <div class="form-grid">

                            <label>Accreditation body
                                <input type="text" name="accreditationBody" placeholder="DAkkS" maxlength="100" required autocomplete="off" />
                            </label>

                            <label>Number
                                <input type="text" name="number" placeholder="D-K-12345-01-00" maxlength="100" required autocomplete="off" />
                            </label>

                            <label>Valid from
                                <input type="date" name="validFrom" required />
                            </label>

                            <label>Valid until
                                <input type="date" name="validUntil" required />
                            </label>

                        </div>

                        <fieldset class="poi-accreditation-items">
                            <legend>For</legend>
                            ${itemTypes.map(type => html`
                                <label><input type="checkbox" name=${`itemType-${type}`} /> ${type === 'ChargingStation' ? 'Charging stations' : 'Energy meters'}</label>`)}
                        </fieldset>

                        <div class="form-grid">
                            <label>Scope
                                <input type="text" name="scope" placeholder="Electrical energy meters, AC and DC" maxlength="200" />
                            </label>
                            <label>Scope in the register
                                <input type="url" name="scopeURL" placeholder="https://www.dakks.de/..." maxlength="500" />
                            </label>
                        </div>

                        <div class="form-actions">
                            <button type="submit" class="btn primary">State the accreditation</button>
                            <span class="hint">After ISO/IEC 17025:2017; one of the same accreditation body and number is replaced.</span>
                        </div>

                    </form>`
                : nothing}

            <span class="form-error poi-accreditations-error" role="alert"></span>
            <p class="notice poi-accreditations-pending" role="status" hidden></p>

        </section>`;

}
