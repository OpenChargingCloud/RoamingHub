/**
 * Whether the store of a roaming network keeps growing, as its compaction waits for the witnesses the configuration of
 * this hub names: commits are dropped only before a checkpoint carrying the quorum of the operator and the signatures of
 * enough trusted witness organizations, and until one is there they are kept. As the last compaction found it, asked of
 * the hub, /api/v1/poi/compaction; a roaming network that waits for none shows no card.
 */

import { api, type CompactionWait } from '../api/client';
import { html, type TemplateResult } from '@node/view';


/** Whether the store of the given roaming network keeps growing for want of witnesses; null where not, or not told. */
export async function loadCompaction(RoamingNetworkId: string): Promise<CompactionWait | null> {

    try
    {
        return (await api.poi.compaction())[RoamingNetworkId] ?? null;
    }
    catch
    {
        return null;
    }

}


/**
 * The card saying that the store of a roaming network keeps growing, and how many witness organizations signed.
 *
 * @param Wait  What its compaction waits for.
 */
export function compactionCard(Wait: CompactionWait): TemplateResult {

    return html`
        <section class="card poi-compaction">
            <h2><i class="fa-solid fa-box-archive"></i> Compaction waits for witnesses</h2>
            <div class="notice warn">${Wait.text}</div>
            <div class="kv-list">
                <div class="kv"><span class="k">Witness organizations required</span><span class="poi-value poi-number">${Wait.requiredWitnesses}</span></div>
                <div class="kv"><span class="k">Signed the latest checkpoint</span><span class="poi-value poi-number">${Wait.witnessed}</span></div>
            </div>
        </section>`;

}
