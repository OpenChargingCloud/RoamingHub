/*
 * Copyright (c) 2014-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of RoamingHub <https://github.com/OpenChargingCloud/RoamingHub>
 *
 * Licensed under the Affero GPL license, Version 3.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.gnu.org/licenses/agpl.html
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

#region Usings

using System.Collections.Immutable;
using System.Text;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using cloud.charging.open.protocols.WWCP.POI;
using cloud.charging.open.RoamingHub.Configuration;

#endregion

namespace cloud.charging.open.RoamingHub
{

    /// <summary>
    /// The compaction witnesses of the trust and witness discovery lists of curators the "poi" section names
    /// (SPECIFICATION.md of WWCP POI, section 13.4; POI3-ISSUES.md W1).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The list of each curator is fetched from the URLs of its anchor, at the start and every <see cref="TrustListRefresh"/>,
    /// and accepted only when it verifies against the anchor pinned in the "poi" section and after the list accepted
    /// before: one sequence further, naming its digest, signed no earlier. An older list, a forked one, or one skipping a
    /// sequence is refused, and the one accepted before is kept. The last list accepted is kept beside the configuration
    /// file, "poiTrustLists.json", with the organization each of its witnesses was last counted of.
    /// </para>
    /// <para>
    /// A witness of a list counts only where it is approved in the "poi" section by its identification, for the roaming
    /// networks the list names it for, with its checkpoint keys, for signatures made between its "notBefore" and
    /// "notAfter" - beside the witnesses the "poi" section names itself, whose organizations count once with theirs. A
    /// witness whose organization is not the one it was last counted of, or one with a key of another organization,
    /// counts only once it is named in "allowWarnings". Where a list is no longer valid, its witnesses count for nothing
    /// until a valid one is accepted. Whatever is in doubt, a history waits for witnesses rather than dropping commits.
    /// </para>
    /// </remarks>
    public partial class RoamingHub
    {

        #region Data

        /// <summary>
        /// The name of the file beside the configuration file the lists accepted last are kept in.
        /// </summary>
        public const String  POITrustListsFileName  = "poiTrustLists.json";

        /// <summary>
        /// How often the lists are fetched anew, by default.
        /// </summary>
        public static readonly TimeSpan  DefaultTrustListRefresh  = TimeSpan.FromHours(1);

        /// <summary>
        /// How often it is looked whether a list or a witness ceased to be valid, or the lists are to be fetched anew.
        /// </summary>
        public static readonly TimeSpan  TrustListCheckEvery      = TimeSpan.FromMinutes(1);

        private static readonly HttpClient  trustListHTTPClient = new () { Timeout = TimeSpan.FromSeconds(30) };

        private readonly Lock                                      trustListLock  = new ();
        private readonly Dictionary<String, CompactionTrustList>  trustLists     = new (StringComparer.Ordinal);

        private ImmutableArray<TrustListWitnessEntry>  countedTrustListWitnesses  = [];
        private String                                 poiTrustListsFile          = POITrustListsFileName;
        private ITimer?                                trustListTimer;
        private DateTimeOffset?                        lastTrustListRefresh;
        private readonly SemaphoreSlim                 refreshingTrustLists       = new (1, 1);

        #endregion

        #region Properties

        /// <summary>
        /// How the text of a list is fetched from one of the URLs of its curator: over HTTPS, by default.
        /// </summary>
        public Func<String, CancellationToken, Task<String>>  FetchTrustList    { get; set; } = FetchTrustListOverHTTPS;

        /// <summary>
        /// How often the lists are fetched anew: every hour, by default.
        /// </summary>
        public TimeSpan                                       TrustListRefresh  { get; set; } = DefaultTrustListRefresh;

        /// <summary>
        /// The lists of the curators the "poi" section names, as they stand: the list accepted last, what became of the
        /// last fetch, and whether each witness approved of it counts.
        /// </summary>
        public IReadOnlyList<CompactionTrustListStatus> CompactionTrustLists
        {
            get
            {
                lock (trustListLock)
                    return [ .. trustLists.Values.Select(trustList => trustList.Status()) ];
            }
        }

        #endregion


        #region (private) BuildPOITrustLists()

        /// <summary>
        /// The lists of the curators the "poi" section names, as accepted before, and the witnesses of them that count: before
        /// any history is loaded, so that each is loaded with them.
        /// </summary>
        private void BuildPOITrustLists()
        {

            poiTrustListsFile = Path.Combine(Path.GetDirectoryName(ConfigFile.Path) ?? ".", POITrustListsFileName);

            lock (trustListLock)
            {

                trustLists.Clear();

                foreach (var configured in poiConfiguration.Compaction?.EffectiveTrustLists ?? [])
                    trustLists[configured.Curator.IssuerId] = new CompactionTrustList(configured);

            }

            if (trustLists.Count == 0)
                return;

            ReadTrustLists();

            ApplyTrustListWitnesses();

        }

        #endregion

        #region (private) StartRefreshingTrustLists() / StopRefreshingTrustLists()

        /// <summary>
        /// Fetch the lists now, and anew every <see cref="TrustListRefresh"/>; look every minute whether a list or a witness
        /// ceased to be valid.
        /// </summary>
        private void StartRefreshingTrustLists()
        {

            if (trustLists.Count == 0)
                return;

            trustListTimer?.Dispose();

            trustListTimer = TimeProvider.CreateTimer(_ => KeepTrustListsCurrent(),
                                                      null,
                                                      TimeSpan.Zero,
                                                      TrustListCheckEvery);

        }

        private void StopRefreshingTrustLists()
        {
            trustListTimer?.Dispose();
            trustListTimer = null;
        }

        private void KeepTrustListsCurrent()
        {

            try
            {

                var now = TimeProvider.GetUtcNow();

                if (lastTrustListRefresh is null || now - lastTrustListRefresh.Value >= TrustListRefresh)
                    _ = RefreshTrustLists().ContinueWith(
                            refreshing => Log.Exception(refreshing.Exception!.GetBaseException(), "The trust lists of the compaction witnesses could not be fetched.", "poi", "trustLists"),
                            TaskContinuationOptions.OnlyOnFaulted
                        );

                else
                    ApplyTrustListWitnesses(now);

            }
            catch (Exception e)
            {
                Log.Exception(e, "The witnesses of the trust lists could not be brought up to date.", "poi", "trustLists");
            }

        }

        #endregion

        #region RefreshTrustLists(CancellationToken = default)

        /// <summary>
        /// Fetch the list of each curator the "poi" section names from the URLs of its anchor, the first that answers with
        /// a list it can read, accept it where it verifies after the one accepted before, and have the histories wait for
        /// the witnesses that count then.
        /// </summary>
        /// <param name="CancellationToken">A token to cancel the fetching.</param>
        public async Task RefreshTrustLists(CancellationToken CancellationToken = default)
        {

            // One after the other: a list accepted twice at once would be refused the second time.
            await refreshingTrustLists.WaitAsync(CancellationToken).ConfigureAwait(false);

            try
            {

                lastTrustListRefresh = TimeProvider.GetUtcNow();

                CompactionTrustList[] curators;

                lock (trustListLock)
                    curators = [ .. trustLists.Values ];

                var accepted = false;

                foreach (var curator in curators)
                {

                    TrustList? fetched  = null;
                    String?    from     = null;
                    String?    error    = null;

                    foreach (var url in curator.Configured.Curator.URLs)
                    {

                        try
                        {

                            var text = await FetchTrustList(url, CancellationToken).ConfigureAwait(false);

                            if (!TrustList.TryParse(text, out var list, out var parseError))
                            {
                                error = $"What '{url}' answered is no trust list: {parseError}";
                                continue;
                            }

                            fetched  = list;
                            from     = url;
                            error    = null;
                            break;

                        }
                        catch (Exception e) when (!CancellationToken.IsCancellationRequested)
                        {
                            error = $"The list could not be fetched from '{url}': {e.Message}";
                        }

                    }

                    var now = TimeProvider.GetUtcNow();

                    lock (trustListLock)
                    {

                        curator.Fetched = now;

                        if (fetched is null)
                        {
                            Refused(curator, error ?? "Its anchor names no URL.");
                            continue;
                        }

                        curator.FetchedFrom = from;

                        if (curator.Accepted is not null && fetched.Digest == curator.Accepted.Digest)
                        {
                            Refused(curator, null);
                            continue;
                        }

                        if (!fetched.TryVerify(curator.Configured.Curator, out _, out var verifyError, now, curator.Accepted?.ChainState))
                        {
                            Refused(curator, $"The list at sequence {fetched.Sequence} from '{from}' was refused: {verifyError}" +
                                             (curator.Accepted is not null
                                                  ? $" The one at sequence {curator.Accepted.Sequence} accepted before is kept; to take another nonetheless, remove the entry of '{curator.Configured.Curator.IssuerId}' from '{POITrustListsFileName}'."
                                                  : ""));
                            continue;
                        }

                        curator.Accepted = fetched;
                        Refused(curator, null);
                        accepted = true;

                        Log.Info($"The trust list of '{curator.Configured.Curator.IssuerId}' at sequence {fetched.Sequence}, signed at {fetched.SignedAt:O}, valid until {fetched.ValidUntil:O}, " +
                                 $"was accepted from '{from}'.",
                                 "poi", "trustLists");

                    }

                }

                if (accepted)
                    WriteTrustLists();

                ApplyTrustListWitnesses();

            }
            finally
            {
                refreshingTrustLists.Release();
            }

        }

        /// <summary>
        /// Keep why the last fetch of the list of the given curator came to nothing, or that it did not, and say it in the
        /// log once each time it changes.
        /// </summary>
        private void Refused(CompactionTrustList Curator, String? Error)
        {

            if (Error == Curator.Error)
                return;

            Curator.Error = Error;

            if (Error is not null)
                Log.Warning($"The trust list of '{Curator.Configured.Curator.IssuerId}': {Error}", "poi", "trustLists");

        }

        #endregion

        #region ApplyTrustListWitnesses(Now = null)

        /// <summary>
        /// Find which witnesses approved of the lists accepted count now, and have each history wait for them besides those
        /// the "poi" section names: where the witnesses of a history change, it is checked at once whether it waits.
        /// </summary>
        /// <param name="Now">The time it is; the time of the hub by default.</param>
        public void ApplyTrustListWitnesses(DateTimeOffset? Now = null)
        {

            var compaction = poiConfiguration.Compaction;

            if (compaction is null || trustLists.Count == 0)
                return;

            var now                  = Now ?? TimeProvider.GetUtcNow();
            var organizationsChanged = false;

            lock (trustListLock)
            {

                var configured = compaction.Witnesses.Select(witness => new LocalWitnessTrustState(witness.Witness, witness.Organization, [ witness.Key.Id ])).
                                                      ToArray();

                var counted    = new List<TrustListWitnessEntry>();

                foreach (var curator in trustLists.Values)
                {

                    var approved = curator.Configured.ApprovedWitnesses;

                    if (curator.Accepted is null)
                    {
                        curator.Witnesses(approved.Select(id => new CompactionTrustListWitness(id, null, CompactionTrustListWitness.NoList, [])), Log);
                        continue;
                    }

                    if (!curator.Accepted.TryVerify(curator.Configured.Curator, out var verified, out var notValid, now))
                    {
                        curator.NotValid = notValid;
                        curator.Witnesses(approved.Select(id => new CompactionTrustListWitness(id, null, CompactionTrustListWitness.ListNotValid, [])), Log);
                        continue;
                    }

                    curator.NotValid = null;

                    // What the witnesses of the list are compared with: those the "poi" section names, those of the
                    // other lists, and the organizations they were counted of before (SPECIFICATION.md 13.4, review).
                    var others  = trustLists.Values.Where (other => other != curator && other.Accepted is not null).
                                                    SelectMany(other => other.Accepted!.Witnesses.Where(entry => other.Configured.ApprovedWitnesses.Contains(entry.Id, StringComparer.Ordinal))).
                                                    Select(entry => new LocalWitnessTrustState(entry.Id, entry.Organization, entry.AllKeyIds));

                    var before  = curator.Organizations.Select(organization => new LocalWitnessTrustState(organization.Key, organization.Value, []));

                    var review  = TrustListReview.Create(verified, null, [ .. configured, .. others, .. before ]);

                    var witnesses = new List<CompactionTrustListWitness>();

                    foreach (var id in approved)
                    {

                        var item = review.Witnesses.FirstOrDefault(witness => witness.WitnessId == id);

                        if (item is null)
                            witnesses.Add(new CompactionTrustListWitness(id, null, CompactionTrustListWitness.NotInTheList, []));

                        else if (item.DiffStatus == "organization-conflict-warning" &&
                                 !curator.Configured.AllowWarnings.Contains(id, StringComparer.Ordinal))
                        {
                            witnesses.Add(new CompactionTrustListWitness(id, item.Organization, CompactionTrustListWitness.Warning, item.Networks));
                        }

                        else if (item.Entry.CheckpointKeys.IsDefaultOrEmpty)
                            witnesses.Add(new CompactionTrustListWitness(id, item.Organization, CompactionTrustListWitness.NoCheckpointKeys, item.Networks));

                        else
                        {

                            witnesses.Add(new CompactionTrustListWitness(id, item.Organization, CompactionTrustListWitness.Counts, item.Networks));
                            counted.Add(item.Entry);

                            if (!curator.Organizations.TryGetValue(id, out var organization) || organization != item.Organization)
                            {
                                curator.Organizations[id] = item.Organization;
                                organizationsChanged      = true;
                            }

                        }

                    }

                    curator.Witnesses(witnesses, Log);

                }

                countedTrustListWitnesses = [ .. counted ];

            }

            if (organizationsChanged)
                WriteTrustLists();

            RoamingNetworkHistory[] histories;

            lock (poiLock)
                histories = [ .. poiHistories ];

            foreach (var history in histories)
            {

                var witnesses = CompactionWitnessesOf(history.RoamingNetworkId);

                if (WitnessesKey(history.Retention.Witnesses) == WitnessesKey(witnesses))
                    continue;

                history.Retention = history.Retention with { Witnesses = witnesses };

                try
                {
                    history.CheckCompactionWitnesses();
                }
                catch (Exception e)
                {
                    Log.Exception(e, $"The store of the roaming network '{history.RoamingNetworkId}': whether it waits for witnesses could not be found out", "poi", "store");
                }

            }

        }

        #endregion

        #region (private) RetentionOf(RoamingNetworkId) / CompactionWitnessesOf(RoamingNetworkId)

        /// <summary>
        /// What the history of the given roaming network keeps, as the "poi" section says, and the witnesses it waits for:
        /// those the section names, and those of the lists of curators that count for it.
        /// </summary>
        private RoamingNetworkHistoryRetention RetentionOf(RoamingNetwork_Id RoamingNetworkId)

            => poiConfiguration.EffectiveRetention with { Witnesses = CompactionWitnessesOf(RoamingNetworkId) };

        /// <summary>
        /// The witnesses the history of the given roaming network waits for: those the "poi" section names, and the
        /// witnesses of the lists of curators that count, where their lists name them for it - each key valid between the
        /// "notBefore" and the "notAfter" of its witness.
        /// </summary>
        private CompactionWitnesses? CompactionWitnessesOf(RoamingNetwork_Id RoamingNetworkId)
        {

            var compaction = poiConfiguration.Compaction;

            if (compaction is null)
                return null;

            var configured = compaction.ToCompactionWitnesses();

            if (compaction.EffectiveTrustLists.Count == 0)
                return configured;

            var witnesses      = configured.Witnesses.ToList();
            var organizations  = new Dictionary<String, String>(configured.Organizations ?? new Dictionary<String, String>(), StringComparer.Ordinal);
            var networkId      = RoamingNetworkId.ToString();

            foreach (var entry in countedTrustListWitnesses.Where(entry => entry.Networks.Contains(networkId, StringComparer.OrdinalIgnoreCase)))
            {

                foreach (var key in entry.CheckpointKeys)
                    if (!witnesses.Any(witness => witness.Witness == entry.Id && witness.Key.Id == key.Id))
                        witnesses.Add(new TrustedWitness(entry.Id, Within(key, entry.NotBefore, entry.NotAfter)));

                organizations.TryAdd(entry.Id, entry.Organization);

            }

            return new CompactionWitnesses(configured.Required, witnesses, organizations);

        }

        /// <summary>
        /// The given key, valid only between the given times as well.
        /// </summary>
        private static POIPublicKey Within(POIPublicKey Key, DateTimeOffset NotBefore, DateTimeOffset NotAfter)
        {

            var notBefore  = Key.NotBefore.HasValue && Key.NotBefore.Value > NotBefore ? Key.NotBefore.Value : NotBefore;
            var notAfter   = Key.NotAfter. HasValue && Key.NotAfter. Value < NotAfter  ? Key.NotAfter. Value : NotAfter;

            // A key never valid then: valid at no instant the signature of a witness could name.
            if (notBefore > notAfter)
                notAfter = notBefore = DateTimeOffset.MinValue;

            return new POIPublicKey(Key.Key, notBefore, notAfter, Key.Holder, Key.Usages);

        }

        /// <summary>
        /// What tells the witnesses of a history apart: who, under which key, valid when, of which organization.
        /// </summary>
        private static String WitnessesKey(CompactionWitnesses? Witnesses)

            => Witnesses is null
                   ? ""
                   : $"{Witnesses.Required}|" +
                     String.Join(";", Witnesses.Witnesses.Select(witness => $"{witness.Witness}/{witness.Key.Id}/{witness.Key.NotBefore:O}/{witness.Key.NotAfter:O}/" +
                                                                           (Witnesses.Organizations is not null && Witnesses.Organizations.TryGetValue(witness.Witness, out var organization) ? organization : "")).
                                                         Order(StringComparer.Ordinal));

        #endregion

        #region (private) ReadTrustLists() / WriteTrustLists()

        /// <summary>
        /// The lists accepted last, from "poiTrustLists.json": the next one is verified after them. One that can not be
        /// read is said in the log and left out, and the next list of its curator is taken as its first.
        /// </summary>
        private void ReadTrustLists()
        {

            if (!File.Exists(poiTrustListsFile))
                return;

            JObject json;

            try
            {
                // Its texts as they are written: a time of a list read as a date would no longer be the one signed.
                using var reader = new JsonTextReader(new StringReader(File.ReadAllText(poiTrustListsFile, Encoding.UTF8))) {
                                       DateParseHandling   = DateParseHandling.None,
                                       FloatParseHandling  = FloatParseHandling.Decimal
                                   };

                json = JObject.Load(reader);
            }
            catch (Exception e)
            {
                Log.Error($"'{poiTrustListsFile}' can not be read: {e.Message}. The trust lists of the compaction witnesses are fetched as if none had been accepted before.", "poi", "trustLists");
                return;
            }

            lock (trustListLock)
            {
                foreach (var curator in trustLists.Values)
                {

                    var issuerId = curator.Configured.Curator.IssuerId;

                    if (json[issuerId] is not JObject entry)
                        continue;

                    // Read as a list fetched is read: from its text.
                    TrustList? list   = null;
                    String?    error  = entry["list"] is JObject listJSON
                                            ? TrustList.TryParse(listJSON.ToString(Formatting.None), out list, out var parseError)
                                                  ? list.Issuer.Id == issuerId ? null : $"it is one of '{list.Issuer.Id}'"
                                                  : parseError
                                            : "it is no JSON object";

                    if (list is null || error is not null)
                    {
                        Log.Error($"The trust list of '{issuerId}' kept in '{poiTrustListsFile}' can not be read: {error}. The next one fetched is taken as its first.", "poi", "trustLists");
                        continue;
                    }

                    curator.Accepted = list;

                    if (entry["organizations"] is JObject organizations)
                        foreach (var organization in organizations.Properties().Where(property => property.Value.Type == JTokenType.String))
                            curator.Organizations[organization.Name] = organization.Value.Value<String>()!;

                }
            }

        }

        /// <summary>
        /// Keep the lists accepted last, and the organizations their witnesses were counted of, in "poiTrustLists.json":
        /// written beside it first, then moved over it.
        /// </summary>
        private void WriteTrustLists()
        {

            try
            {

                JObject json;

                lock (trustListLock)
                    json = new JObject(trustLists.Values.Where (curator => curator.Accepted is not null).
                                                         Select(curator => new JProperty(curator.Configured.Curator.IssuerId,
                                                                                         new JObject(new JProperty("list",          curator.Accepted!.JSON.DeepClone()),
                                                                                                     new JProperty("organizations", new JObject(curator.Organizations.OrderBy(organization => organization.Key, StringComparer.Ordinal).
                                                                                                                                                                       Select (organization => new JProperty(organization.Key, organization.Value))))))));

                var written = poiTrustListsFile + ".new";

                File.WriteAllText(written, json.ToString(), new UTF8Encoding(false));
                File.Move(written, poiTrustListsFile, overwrite: true);

            }
            catch (Exception e)
            {
                Log.Exception(e, $"The trust lists accepted could not be kept in '{poiTrustListsFile}': after a restart, the next ones fetched are taken as their first.", "poi", "trustLists");
            }

        }

        #endregion

        #region (private static) FetchTrustListOverHTTPS(URL, CancellationToken)

        /// <summary>
        /// The text at the given URL, at most as long as a trust list may be.
        /// </summary>
        private static async Task<String> FetchTrustListOverHTTPS(String URL, CancellationToken CancellationToken)
        {

            using var request   = new HttpRequestMessage(HttpMethod.Get, URL);
            request.Headers.Accept.ParseAdd("application/json");

            using var response  = await trustListHTTPClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, CancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"it answered {(Int32) response.StatusCode} {response.ReasonPhrase}");

            if (response.Content.Headers.ContentLength > TrustList.MaxSize)
                throw new InvalidOperationException($"its answer is longer than the {TrustList.MaxSize} bytes a trust list may be");

            await using var stream = await response.Content.ReadAsStreamAsync(CancellationToken).ConfigureAwait(false);

            var buffer  = new MemoryStream();
            var chunk   = new Byte[81920];
            Int32 read;

            while ((read = await stream.ReadAsync(chunk, CancellationToken).ConfigureAwait(false)) > 0)
            {

                buffer.Write(chunk, 0, read);

                if (buffer.Length > TrustList.MaxSize)
                    throw new InvalidOperationException($"its answer is longer than the {TrustList.MaxSize} bytes a trust list may be");

            }

            return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (Int32) buffer.Length);

        }

        #endregion


        #region (private sealed class) CompactionTrustList

        /// <summary>
        /// The list of a curator the "poi" section names, as it stands.
        /// </summary>
        private sealed class CompactionTrustList(POICompactionTrustList Configured)
        {

            private IReadOnlyList<CompactionTrustListWitness> witnesses = [];

            public POICompactionTrustList        Configured     { get; } = Configured;
            public TrustList?                    Accepted       { get; set; }
            public Dictionary<String, String>    Organizations  { get; } = new (StringComparer.Ordinal);
            public DateTimeOffset?               Fetched        { get; set; }
            public String?                       FetchedFrom    { get; set; }
            public String?                       Error          { get; set; }
            public String?                       NotValid       { get; set; }

            /// <summary>
            /// Whether each witness approved of the list counts now, said in the log where that changed.
            /// </summary>
            public void Witnesses(IEnumerable<CompactionTrustListWitness> Witnesses, cloud.charging.open.protocols.WWCP.Node.Logging.EventLog Log)
            {

                var now = Witnesses.ToArray();

                foreach (var witness in now)
                {

                    if (witnesses.FirstOrDefault(before => before.Id == witness.Id) is CompactionTrustListWitness before &&
                        before.Status == witness.Status &&
                        before.Organization == witness.Organization)
                    {
                        continue;
                    }

                    if (witness.Status == CompactionTrustListWitness.Counts)
                        Log.Info   ($"The witness '{witness.Id}' of the trust list of '{Configured.Curator.IssuerId}': {witness.Text}", "poi", "trustLists");
                    else
                        Log.Warning($"The witness '{witness.Id}' of the trust list of '{Configured.Curator.IssuerId}': {witness.Text}", "poi", "trustLists");

                }

                witnesses = now;

            }

            public CompactionTrustListStatus Status()

                => new (Configured.Curator.IssuerId,
                        Accepted?.Sequence,
                        Accepted?.SignedAt,
                        Accepted?.ValidUntil,
                        Accepted?.Digest,
                        Fetched,
                        FetchedFrom,
                        Error,
                        NotValid,
                        witnesses);

        }

        #endregion

    }


    /// <summary>
    /// The list of a curator the "poi" section takes compaction witnesses from, as it stands.
    /// </summary>
    /// <param name="IssuerId">The curator.</param>
    /// <param name="Sequence">The sequence of the list accepted last, if any.</param>
    /// <param name="SignedAt">When it was signed.</param>
    /// <param name="ValidUntil">Until when it is valid.</param>
    /// <param name="Digest">Its digest, which the next one names.</param>
    /// <param name="Fetched">When it was last fetched, or tried to be.</param>
    /// <param name="FetchedFrom">Where it was last fetched from.</param>
    /// <param name="Error">Why the last fetch came to nothing, if it did.</param>
    /// <param name="NotValid">Why the list accepted last counts for nothing now, if it does not.</param>
    /// <param name="Witnesses">Whether each witness approved of it counts.</param>
    public sealed record CompactionTrustListStatus(String                                     IssuerId,
                                                   UInt64?                                    Sequence,
                                                   DateTimeOffset?                            SignedAt,
                                                   DateTimeOffset?                            ValidUntil,
                                                   String?                                    Digest,
                                                   DateTimeOffset?                            Fetched,
                                                   String?                                    FetchedFrom,
                                                   String?                                    Error,
                                                   String?                                    NotValid,
                                                   IReadOnlyList<CompactionTrustListWitness>  Witnesses)
    {

        /// <summary>
        /// What it is, as the API says it.
        /// </summary>
        public JObject ToJSON()
        {

            var json = new JObject(new JProperty("issuerId", IssuerId));

            if (Sequence.HasValue)    json.Add("sequence",    Sequence.Value);
            if (SignedAt.HasValue)    json.Add("signedAt",    SignedAt.Value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ"));
            if (ValidUntil.HasValue)  json.Add("validUntil",  ValidUntil.Value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ"));
            if (Digest is not null)   json.Add("digest",      Digest);
            if (Fetched.HasValue)     json.Add("fetched",     Fetched.Value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ"));
            if (FetchedFrom is not null) json.Add("fetchedFrom", FetchedFrom);
            if (Error is not null)    json.Add("error",       Error);
            if (NotValid is not null) json.Add("notValid",    NotValid);

            json.Add("witnesses", new JArray(Witnesses.Select(witness => witness.ToJSON())));

            return json;

        }

    }


    /// <summary>
    /// A witness approved of the list of a curator, and whether it counts.
    /// </summary>
    /// <param name="Id">The witness, as the list and its signatures name it.</param>
    /// <param name="Organization">Its organization, as the list says it.</param>
    /// <param name="Status">Whether it counts, and why not: one of the constants of this record.</param>
    /// <param name="Networks">The roaming networks the list names it for.</param>
    public sealed record CompactionTrustListWitness(String                 Id,
                                                    String?                Organization,
                                                    String                 Status,
                                                    IReadOnlyList<String>  Networks)
    {

        /// <summary>It counts.</summary>
        public const String Counts            = "counts";

        /// <summary>No list of its curator was accepted yet.</summary>
        public const String NoList            = "noList";

        /// <summary>The list accepted last is not valid now.</summary>
        public const String ListNotValid      = "listNotValid";

        /// <summary>The list accepted last does not name it.</summary>
        public const String NotInTheList      = "notInTheList";

        /// <summary>Its organization is not the one it was counted of, or a key of it is one of another organization.</summary>
        public const String Warning           = "warning";

        /// <summary>The list names no checkpoint key of it, only keys for price publications.</summary>
        public const String NoCheckpointKeys  = "noCheckpointKeys";

        /// <summary>
        /// What it means, in one sentence.
        /// </summary>
        public String Text

            => Status switch {
                   Counts            => $"It counts{(Organization is not null ? $", of the organization '{Organization}'" : "")}, for {(Networks.Count == 0 ? "no roaming network" : String.Join(", ", Networks.Select(network => $"'{network}'")))}.",
                   NoList            => "It counts for nothing: no list of its curator was accepted yet.",
                   ListNotValid      => "It counts for nothing: the list of its curator accepted last is not valid now.",
                   NotInTheList      => "It counts for nothing: the list of its curator accepted last does not name it.",
                   Warning           => $"It counts for nothing until it is named in 'allowWarnings': its organization '{Organization}' is not the one it was counted of before, or a key of it is one of another organization.",
                   NoCheckpointKeys  => "It counts for nothing: the list names no checkpoint key of it.",
                   _                 => Status
               };

        /// <summary>
        /// What it is, as the API says it.
        /// </summary>
        public JObject ToJSON()
        {

            var json = new JObject(new JProperty("id", Id));

            if (Organization is not null)
                json.Add("organization", Organization);

            json.Add("status",   Status);
            json.Add("networks", new JArray(Networks));
            json.Add("text",     Text);

            return json;

        }

    }

}
