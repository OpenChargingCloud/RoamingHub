/*
 * Copyright (c) 2014-2027 GraphDefined GmbH <achim.friedland@graphdefined.com>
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

using System.Diagnostics.CodeAnalysis;
using System.Net.Security;
using System.Runtime.CompilerServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;

using cloud.charging.open.protocols.WWCP.POI;
using cloud.charging.open.RoamingHub.Configuration;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.RoamingHub
{

    /// <summary>
    /// What became of a roaming network to be made.
    /// </summary>
    public enum RoamingNetworkCreationStatus
    {

        /// <summary>
        /// Made, stored and served.
        /// </summary>
        Created,

        /// <summary>
        /// Not made: what was asked for is no roaming network this hub makes.
        /// </summary>
        Invalid,

        /// <summary>
        /// Not made: there is one of that identification already, or a directory of its name.
        /// </summary>
        Exists,

        /// <summary>
        /// Not made: its store could not be written.
        /// </summary>
        NotSaved

    }

    /// <summary>
    /// What became of a roaming network to be made, why, and its history when it was made.
    /// </summary>
    /// <param name="Status">What became of it.</param>
    /// <param name="Message">What to tell whoever asked for it.</param>
    /// <param name="History">Its history, when it was made.</param>
    public sealed record RoamingNetworkCreation(RoamingNetworkCreationStatus  Status,
                                                String                        Message,
                                                RoamingNetworkHistory?        History   = null)
    {

        /// <summary>
        /// Whether it was made.
        /// </summary>
        public Boolean Success
            => Status == RoamingNetworkCreationStatus.Created;

    }


    /// <summary>
    /// The points of interest of this hub: the roaming networks it serves with POI 3, their charging station
    /// operators, charging pools and everything else they hold, to query and to synchronize.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Below "/poi", beside the web interface and the JSON API: the POI API is a public one, readable from every
    /// origin and without signing in, as the points of interest are what everybody is meant to find. A browser
    /// opening a list of it, e.g. /poi/RNs/{RN_Id}/CPs, gets the web interface, whose page asks the very same URL
    /// for the data.
    /// Every directory below "poi", beside the configuration file, is the store of the history of one roaming
    /// network, read at the start.
    /// </para>
    /// <para>
    /// This hub is a roaming network operator, see <see cref="HubRoamingNetworkOperator"/>: made at its first
    /// start with keys of its own, and serving no roaming network yet. A new roaming network is made here with
    /// nothing but a name and a description, and this hub as its operator; its commits are signed by the
    /// operator's signing key. This hub adds its parties - charging station operators and the others, with their
    /// public keys - with change sets it signs. Everything else comes as change sets, which this hub takes from
    /// everybody - over HTTP and over the WebSocket of the network's history - because what a change set may
    /// change is decided by the signatures of its owners, not by who sent it: the second commit of a roaming
    /// network is so its first charging station operator, and the third one that operator's charging pools.
    /// </para>
    /// <para>
    /// Who may make a roaming network and add its parties is the permission poi:edit, which only the
    /// administrators have out of the box: it signs with the keys of this hub.
    /// </para>
    /// <para>
    /// The runtime status - whether an EVSE is charging, its power, its price right now - is no change set and
    /// signed by nobody: it is set over the WebSocket of the history by a charging station operator among the peers,
    /// or by an account of a role the "poi" section binds to one, and only for what that operator owns - see
    /// RoamingHub.POIStatus.cs.
    /// </para>
    /// </remarks>
    public partial class RoamingHub
    {

        #region Data

        /// <summary>
        /// The directory the histories of the roaming networks are stored in, below the directory of the
        /// configuration file; one directory per roaming network.
        /// </summary>
        public const String  POIDirectoryName  = "poi";

        /// <summary>
        /// Where the POI API is, below the base path of this hub.
        /// </summary>
        public const String  POIPathSegment    = "poi";

        /// <summary>
        /// What the certificate of another hub is judged for, and remembered under, where this hub follows a roaming
        /// network or asks of its holders and of what waits there: a TLS root of the certificate store marked "poi"
        /// vouches for a hub the machine's roots do not - see <see cref="WhyPOIServerRefused"/>.
        /// </summary>
        public const String  POICertificateUsage  = "poi";

        /// <summary>
        /// What the identification of a roaming network made here looks like: letters, digits, '-' and '_', at most
        /// 64 of them, beginning with a letter or a digit - as it is the name of its directory below "poi" as well.
        /// </summary>
        public static readonly Regex  NewRoamingNetworkIdPattern  = new ("^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$", RegexOptions.CultureInvariant);

        /// <summary>
        /// What a roaming network to be made may say of itself; everything else is added by change sets.
        /// </summary>
        public static readonly IReadOnlyList<String>  NewRoamingNetworkProperties  = [ "@id", "@context", "name", "description" ];

        private readonly List<RoamingNetworkHistoryFileStore> poiStores = [];

        private readonly List<RoamingNetworkHistory> poiHistories = [];

        private readonly List<RoamingNetworkHistoryFileArchive> poiArchives = [];

        /// <summary>
        /// What the histories keep, and whether the commits they drop are archived: the "poi" section.
        /// </summary>
        private POIConfiguration poiConfiguration = new ();

        private readonly Lock poiLock = new ();

        /// <summary>
        /// How many trusted witness organizations signed the checkpoint a history would compact to, while it waits for them.
        /// </summary>
        private readonly ConditionalWeakTable<RoamingNetworkHistory, CompactionWitnessWait> waitingForWitnesses = new ();

        /// <summary>
        /// How many directories below "poi" could not be read at the start: the roaming networks in them may name
        /// keys of the roaming network operator this hub is, which are therefore not forgotten when it replaces them.
        /// </summary>
        private Int32 unreadPOIStores;

        #endregion

        #region Properties

        /// <summary>
        /// The POI API: the roaming networks this hub serves, to query and to synchronize.
        /// </summary>
        public POI_API  POI             { get; private set; } = default!;

        /// <summary>
        /// The directory the histories of the roaming networks are stored in.
        /// </summary>
        public String   POIDirectory    { get; private set; } = default!;

        #endregion


        #region (private) BuildPOI()

        /// <summary>
        /// The POI API below "/poi", with the roaming networks of every store below the POI directory, keeping what the
        /// given "poi" section says, and archiving the commits they drop beside their stores, in "archive/".
        /// A store that can not be read is said in the log and left alone, and the others are served.
        /// </summary>
        private void BuildPOI(POIConfiguration? Configuration)
        {

            poiConfiguration = Configuration ?? new ();

            // Who signs what this hub makes of them: see RoamingHub.RoamingNetworkOperator.cs.
            BuildNetworkOperator();

            POIDirectory  = Path.Combine(Path.GetDirectoryName(ConfigFile.Path) ?? ".", POIDirectoryName);

            // The witnesses of the lists of curators the "poi" section names, as accepted before, before any history is
            // loaded with them: see RoamingHub.POITrustLists.cs.
            BuildPOITrustLists();

            // The log files of its HTTP API where the node keeps those of its
            // own: not below the program, which under systemd is read-only.
            POI           = new POI_API(HTTPServer,
                                        TimeProvider:  TimeProvider,
                                        RootPath:      BasePath + POIPathSegment,
                                        HTMLView:      WebInterfacePage,
                                        LoggingPath:   AccountsPath) {

                                // Everybody may submit: what a change set changes is the business of
                                // the signatures of its owners, which every commit checks. But not for a
                                // roaming network followed at another server: it would be a commit of the
                                // copy here alone - see RoamingHub.Follow.cs - unless this hub is one of
                                // several making it, whose commits go to the others (SHAREHOLDERS.md, phase 7).
                                AuthorizeChangeSetSubmission  = (request, changeSet) => !IsFollowed(changeSet.RoamingNetworkId) || IsMadeBySeveral(changeSet.RoamingNetworkId),

                                // Everybody may send a signature of a commit in the role of the roaming network
                                // operator: it is one only by a signing key the version of the commit certifies,
                                // the one of another holder of the keys of its operator - see RoamingHub.Follow.cs.
                                // Not for a roaming network followed: its signatures go where it is followed,
                                // unless this hub is one of several making it, which are told each other's.
                                AuthorizeCommitSignature      = (request, commit, signature) => signature.Role == RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator &&
                                                                                                (!IsFollowed(commit.RoamingNetworkId) || IsMadeBySeveral(commit.RoamingNetworkId)),
                                VerifyCommitSignature         = VerifyOperatorCommitSignature,

                                // The commits of the other holders' hubs, where several make a roaming network and
                                // this hub is one of them (SHAREHOLDERS.md, phase 7.1): from the peers the "poi"
                                // section names for it, from everybody where it names none - each is checked as every
                                // commit, signed by the owners of what it changes, or the merge of its parents. Nowhere
                                // else: a roaming network this hub makes alone, or only follows, is changed by commits
                                // of nobody else. See RoamingHub.POIPushes.cs.
                                AuthorizeCommitPush           = AuthorizePushedCommits,

                                // And an attestation of a head, by the same keys: so that a head is attested by as
                                // many holders as its quorum requires.
                                VerifyAttestation             = VerifyOperatorAttestation,

                                // Everybody may open the WebSocket of a history and read, and a charging station
                                // operator among the peers, or an account bound to one, set the runtime status of
                                // what it owns: see RoamingHub.POIStatus.cs.
                                AuthenticateWebSocketClient   = AuthenticatePOIClient,
                                AuthorizeStatusUpdate         = AuthorizePOIStatusUpdate,

                                // A browser opens it from the hub's own pages - by the name a trusted proxy in front
                                // says, too - and from the pages of the sites the "poi" section names, and from no
                                // other site's: see POI_API.AllowedOrigins.
                                AllowedOrigins                = poiConfiguration.EffectiveAllowedOrigins,
                                HostAskedFor                  = ProxyHostOf,

                                // Where this hub is reached, as the "poi" section says: every trust anchor served
                                // here names it first - see RoamingHub.POIConfigured.cs.
                                PublicURL                     = poiConfiguration.URL,

                                // The heavy reads, snapshots and pages of commits among them, are counted per client:
                                // behind a trusted proxy the one it names, not the proxy (POI_API.MaxHeavyReadsPerMinute).
                                ClientAddressOf               = ClientAddressOf

                            };

            // A notice of what waits of the holders of the keys of an operator, for those following a history made here:
            // see RoamingHub.ShareholdersAdvance.cs.
            POI.AddHistoryTopic(new POIWebSocketTopic(ShareholderChangesTopic,
                                                      "shareholderChange",
                                                      "A notice of every change of the holders of the keys of the operator that waits anew, otherwise or no longer: { holder, kind, waits }."));

            if (!Directory.Exists(POIDirectory))
                return;

            foreach (var directory in Directory.GetDirectories(POIDirectory).Order(StringComparer.Ordinal))
            {

                // One of another server, followed: its copy, and the peer keeping it current - see RoamingHub.Follow.cs.
                if (TryFollowStored(directory))
                    continue;

                RoamingNetworkHistoryFileStore?    store    = null;
                RoamingNetworkHistoryFileArchive?  archive  = null;

                try
                {

                    store    = new RoamingNetworkHistoryFileStore(directory);
                    archive  = NewPOIArchive(directory);

                    if (!RoamingNetworkHistory.TryLoad(store, out var history, out var error, poiConfiguration.EffectiveRetention, Archive: archive))
                    {
                        Log.Error($"The roaming network stored in '{directory}' can not be read: {error}", "poi");
                        store.Dispose();
                        archive?.Dispose();
                        unreadPOIStores++;
                        continue;
                    }

                    if (!POI.AddRoamingNetworkHistory(history))
                    {
                        Log.Error($"The roaming network '{history.RoamingNetworkId}' stored in '{directory}' is served already.", "poi");
                        store.Dispose();
                        archive?.Dispose();
                        unreadPOIStores++;
                        continue;
                    }

                    // Loaded with the witnesses of the "poi" section alone, which drops no more than with those of the
                    // lists as well: these are the network's own.
                    history.Retention = RetentionOf(history.RoamingNetworkId);

                    lock (poiLock)
                    {
                        poiStores.Add(store);
                        poiHistories.Add(history);

                        if (archive is not null)
                            poiArchives.Add(archive);
                    }

                    WatchStore(history);

                    // The commits made here of a roaming network this hub operates are signed by its operator,
                    // with the signing key the network names.
                    if (NetworkOperator.CommitSigner(history.Head.RoamingNetwork) is RoamingNetworkCommitSigner signer)
                        history.Signers = [ signer ];

                    AsOneOfSeveral(history);

                    // Its heads attested by that key as well, the current one now: see RoamingHub.Attestations.cs.
                    Attest(history, TimeProvider.GetUtcNow());

                    Watch(history);

                    // What waited of the holders of the keys of its operator: see RoamingHub.ShareholdersAdvance.cs.
                    ReadShareholderChanges(history, directory);

                    // And the change sets somebody withdrew, to pass them on: see RoamingHub.Pending.cs.
                    ReadWithdrawals(history.RoamingNetworkId, directory);

                    Log.Info($"The roaming network '{history.RoamingNetworkId}' from '{directory}', at revision {history.Head.Commit.Revision}.", "poi");

                }
                catch (Exception e)
                {
                    store?.Dispose();
                    archive?.Dispose();
                    unreadPOIStores++;
                    Log.Exception(e, $"The roaming network stored in '{directory}' can not be read.", "poi");
                }

            }

        }

        #endregion

        #region (private) AsOneOfSeveral(History)

        /// <summary>
        /// Let the given history of a roaming network made here be one several hubs make (SHAREHOLDERS.md, phase 7.1),
        /// while several hold the keys of its operator: the commits of the other holders' hubs are taken here then.
        /// This hub vouches for what it signed only, so a merge is not signed by being made, and a head is attested
        /// only where its commit is signed here; both are signed when this hub looks - see SignCommitsByItself - which
        /// it does with every commit then. While this hub holds the keys alone, every commit and so every head is its
        /// own, signed and attested at once, as before.
        /// </summary>
        private void AsOneOfSeveral(RoamingNetworkHistory History)
        {

            var roamingNetworkId = History.RoamingNetworkId;

            Boolean Several()
            {

                var several = IsHeldBySeveral(History.Head.RoamingNetwork);

                History.SignMerges             = !several;
                History.AttestOnlySignedHeads  =  several;

                return several;

            }

            Several();

            // Called while the history is locked, which the same thread may enter again: the look is only queued.
            History.OnCommitAnnouncement += announcement => {
                if (Several())
                    AdvanceShareholdersSoon(roamingNetworkId);
            };

            // And a change set waiting anew, otherwise or no longer, as another holder's hub sent it (phase 7.2).
            History.OnPendingChangeSet += result => {
                if (History.AttestOnlySignedHeads)
                    AdvanceShareholdersSoon(roamingNetworkId);
            };

        }

        #endregion

        #region (private) Watch(History)

        /// <summary>
        /// Say every commit the given history takes in the log: change sets submitted, commits of other
        /// servers, and the merges of tips.
        /// </summary>
        private void Watch(RoamingNetworkHistory History)
        {

            var roamingNetworkId = History.RoamingNetworkId;

            // Called while the history is locked: the log only queues the entry.
            History.OnCommitAnnouncement += announcement => Log.Info(
                $"The roaming network '{roamingNetworkId}' is at revision {announcement.Revision}, commit {announcement.CommitId}" +
                (announcement.Description.FirstText() is { Length: > 0 } description ? $": {description}" : "."),
                "poi", "commit"
            );

        }

        #endregion


        #region (private) NewPOIArchive(Directory)

        /// <summary>
        /// The archive of the commits a history drops when compacting, in "archive/" beside its store in the given
        /// directory, unless the "poi" section says not to archive them.
        /// </summary>
        private RoamingNetworkHistoryFileArchive? NewPOIArchive(String Directory)

            => poiConfiguration.EffectiveArchive
                   ? new RoamingNetworkHistoryFileArchive(Path.Combine(Directory, POIConfiguration.ArchiveDirectoryName))
                   : null;

        #endregion

        #region WaitingForWitnesses / WaitingForWitnessesOf(RoamingNetworkId)

        /// <summary>
        /// The roaming networks, made here or followed, whose stores keep growing as their compaction waits for the witnesses
        /// the "poi" section names: commits are kept until a checkpoint carrying the quorum of the operator is signed by
        /// enough trusted witness organizations. As the last compaction found it; unknown after a start until one ran.
        /// </summary>
        public IReadOnlyDictionary<RoamingNetwork_Id, CompactionWitnessWait> WaitingForWitnesses
        {
            get
            {

                RoamingNetworkHistory[] histories;

                lock (poiLock)
                    histories = [ .. poiHistories ];

                var waiting = new Dictionary<RoamingNetwork_Id, CompactionWitnessWait>();

                foreach (var history in histories)
                    if (history.WaitsForCompactionWitnesses)
                        waiting[history.RoamingNetworkId] = waitingForWitnesses.TryGetValue(history, out var wait)
                                                                ? wait with { NoCheckpoint = history.Checkpoints.Count == 0 }
                                                                : new CompactionWitnessWait(0, history.Retention.Witnesses?.Required ?? 0, history.Checkpoints.Count == 0);

                return waiting;

            }
        }

        /// <summary>
        /// Whether the store of the given roaming network keeps growing as its compaction waits for witnesses: see
        /// <see cref="WaitingForWitnesses"/>.
        /// </summary>
        public CompactionWitnessWait? WaitingForWitnessesOf(RoamingNetwork_Id RoamingNetworkId)

            => WaitingForWitnesses.TryGetValue(RoamingNetworkId, out var wait)
                   ? wait
                   : null;

        #endregion

        #region (private) WatchStore(History)

        /// <summary>
        /// Say in the log what the store of the given history could not do, e.g. keep a status update or compact the
        /// log: the history goes on, in memory. Say as well when its compaction begins or ceases to wait for the witnesses
        /// of the "poi" section, once each time - found out at once, and not only by its first compaction.
        /// </summary>
        private void WatchStore(RoamingNetworkHistory History)
        {

            var roamingNetworkId = History.RoamingNetworkId;

            History.OnStoreError += (history, description, exception) => {

                if (exception is not null)
                    Log.Exception(exception, $"The store of the roaming network '{roamingNetworkId}': {description}", "poi", "store");

                else
                    Log.Error($"The store of the roaming network '{roamingNetworkId}': {description}", "poi", "store");

            };

            History.OnCompactionWitnesses += (history, waits, witnessed) => {

                var noCheckpoint = history.Checkpoints.Count == 0;

                if (waits)
                    waitingForWitnesses.AddOrUpdate(history, new CompactionWitnessWait(witnessed, history.Retention.Witnesses?.Required ?? 0, noCheckpoint));

                if (waits && noCheckpoint)
                    Log.Warning($"The store of the roaming network '{roamingNetworkId}' keeps growing: it has no checkpoint for the {history.Retention.Witnesses?.Required} " +
                                $"trusted witness organizations '{POIConfiguration.SectionName}.{POIConfiguration.CompactionName}' asks for to sign, " +
                                 "so its commits are kept until witnesses sign one.",
                                "poi", "store");

                else if (waits)
                    Log.Warning($"The store of the roaming network '{roamingNetworkId}' keeps growing: its latest checkpoint carrying the quorum of the operator is signed by " +
                                $"{witnessed} of the {history.Retention.Witnesses?.Required} trusted witness organizations '{POIConfiguration.SectionName}.{POIConfiguration.CompactionName}' asks for, " +
                                 "so its commits are kept until witnesses sign one.",
                                "poi", "store");

                else
                    Log.Info($"The store of the roaming network '{roamingNetworkId}' no longer waits for witnesses: it was compacted to a checkpoint they signed.", "poi", "store");

            };

            // Whether it waits already, rather than once it was compacted the first time: a store that keeps growing
            // is said to at the start (POI3-ISSUES.md W2).
            try
            {
                History.CheckCompactionWitnesses();
            }
            catch (Exception e)
            {
                Log.Exception(e, $"The store of the roaming network '{roamingNetworkId}': whether it waits for witnesses could not be found out", "poi", "store");
            }

        }

        #endregion


        #region CreateRoamingNetwork(Id, Name = null, Description = null)

        /// <summary>
        /// Make a new roaming network, store it below "poi" and serve it: its genesis commit, revision 0, with
        /// this hub as its roaming network operator, signed by it.
        /// </summary>
        /// <param name="Id">Its identification, which is the name of its directory as well: see <see cref="NewRoamingNetworkIdPattern"/>.</param>
        /// <param name="Name">Its name.</param>
        /// <param name="Description">What it is.</param>
        public RoamingNetworkCreation CreateRoamingNetwork(RoamingNetwork_Id  Id,
                                                           I18NString?        Name          = null,
                                                           I18NString?        Description   = null)
        {

            #region What it must be

            if (!NewRoamingNetworkIdPattern.IsMatch(Id.ToString()))
                return Invalid($"'{Id}' can not be the identification of a roaming network made here: it is the name of its directory as well, " +
                               "so it is letters, digits, '-' and '_', at most 64 of them, beginning with a letter or a digit.");

            RoamingNetwork network;

            try
            {
                network = new RoamingNetwork(Id,
                                             Name:         Name        is not null && !Name.       IsNullOrEmpty() ? new ImmutableI18NString(Name)        : null,
                                             Description:  Description is not null && !Description.IsNullOrEmpty() ? new ImmutableI18NString(Description) : null,
                                             // Stating its keys from the genesis on: see RoamingHub.Attestations.cs.
                                             Operator:     OperatorStatingItsKeys(Id, TimeProvider.GetUtcNow()),
                                             // Where this hub is reached, where the "poi" section says so, over https: see RoamingHub.POIConfigured.cs.
                                             URLs:         CopyURLOf(Id) is URL reachedAt ? [ reachedAt ] : null);
            }
            catch (Exception e)
            {
                return Invalid($"The roaming network '{Id}' can not be made: {e.Message}");
            }

            #endregion

            // Not while the keys of the operator are replaced: the network would name the one replaced.
            lock (networkOperatorLock)
            lock (poiLock)
            {

                #region Not there yet

                if (POI.TryGetRoamingNetworkHistory(Id, out _))
                    return new (RoamingNetworkCreationStatus.Exists, $"This hub serves a roaming network '{Id}' already.");

                var directory = Path.Combine(POIDirectory, Id.ToString());

                // Compared without case, as the identifications are: on a file system that tells them apart,
                // "QA" beside "qa" would be two directories of the same roaming network.
                if (Directory.Exists(POIDirectory) &&
                    Directory.GetDirectories(POIDirectory).Any(existing => String.Equals(Path.GetFileName(existing), Id.ToString(), StringComparison.OrdinalIgnoreCase)))
                {
                    return new (RoamingNetworkCreationStatus.Exists,
                                $"There is a directory '{Id}' below '{POIDirectory}' already, which this hub did not serve at its start: " +
                                 "the log of that start says why. It is left as it is.");
                }

                #endregion

                RoamingNetworkHistoryFileStore?    store    = null;
                RoamingNetworkHistoryFileArchive?  archive  = null;

                try
                {

                    store        = new RoamingNetworkHistoryFileStore(directory);
                    archive      = NewPOIArchive(directory);

                    var history  = RoamingNetworkHistory.Start(network,
                                                               Signers:    [ NetworkOperator.CommitSigner(network)! ],
                                                               Store:      store,
                                                               Retention:  RetentionOf(Id),
                                                               Archive:    archive);

                    AsOneOfSeveral(history);

                    Attest(history, TimeProvider.GetUtcNow());

                    if (!POI.AddRoamingNetworkHistory(history))
                        throw new InvalidOperationException($"The roaming network '{Id}' could not be served.");

                    poiStores.Add(store);
                    poiHistories.Add(history);

                    if (archive is not null)
                        poiArchives.Add(archive);

                    WatchStore(history);
                    Watch(history);

                    // Published as DATEX II, when the configuration names it.
                    PublishAsDatexII(history);

                    return new (RoamingNetworkCreationStatus.Created,
                                $"The roaming network '{Id}' was made, at revision 0, commit {history.Head.Commit.Id}, operated by this hub, '{NetworkOperator.Id}'. " +
                                $"Its parties are added now, with change sets this hub signs.",
                                history);

                }
                catch (Exception e)
                {

                    store?.Dispose();
                    archive?.Dispose();

                    try
                    {
                        if (Directory.Exists(directory))
                            Directory.Delete(directory, recursive: true);
                    }
                    catch (Exception cleanup)
                    {
                        Log.Exception(cleanup, $"What was begun of the roaming network '{Id}' in '{directory}' could not be taken away again.", "poi");
                    }

                    Log.Exception(e, $"The roaming network '{Id}' could not be stored in '{directory}'.", "poi");

                    return new (RoamingNetworkCreationStatus.NotSaved, $"The roaming network '{Id}' could not be stored: {e.Message}");

                }

            }

        }

        #endregion

        #region CreateRoamingNetwork(JSON)

        /// <summary>
        /// Make a new roaming network as the given JSON says: {"@id", "name"?, "description"?}, as POI 3 writes a
        /// roaming network, and nothing else: its operator is this hub, with the keys of this hub.
        /// </summary>
        /// <param name="JSON">The roaming network to be made.</param>
        public RoamingNetworkCreation CreateRoamingNetwork(JObject JSON)
        {

            if (JSON.Properties().FirstOrDefault(property => !NewRoamingNetworkProperties.Contains(property.Name)) is JProperty other)
                return Invalid(other.Name is "signingKeys" or "identityKeys" or RoamingNetwork.PropertyKeys.Operator
                                   ? $"A roaming network made here is operated by this hub, '{NetworkOperator.Id}', with its keys: '{other.Name}' is not given."
                                   : $"A roaming network is made with {String.Join(", ", NewRoamingNetworkProperties.Where(name => name != "@context"))} only, not with '{other.Name}': " +
                                      "everything else in it is added by change sets its owners sign.");

            if (JSON["@id"]?.Type != JTokenType.String || !RoamingNetwork_Id.TryParse(JSON["@id"]!.Value<String>()!, out var id))
                return Invalid("A roaming network needs an identification, '@id'.");

            // Its name and its description - and its context, where it says one - are read as a roaming
            // network reads them, which refuses them unless written as it writes them. When it is made is
            // when this hub makes it, also its last change; given here only as a roaming network is read
            // with them.
            var now    = Timestamp.Now.ToISO8601();
            var parsed = new JObject(
                             new JProperty("@id",         id.ToString()),
                             new JProperty("created",     now),
                             new JProperty("lastChange",  now)
                         );

            foreach (var name in new[] { "@context", "name", "description" })
                if (JSON[name] is JToken text && text.Type != JTokenType.Null)
                    parsed[name] = text;

            if (!RoamingNetwork.TryParse(parsed, out var network, out var error))
                return Invalid($"The roaming network '{id}' can not be made: {error}");

            return CreateRoamingNetwork(id,
                                        network.Name.       IsNullOrEmpty() ? null : network.Name.       ToMutable(),
                                        network.Description.IsNullOrEmpty() ? null : network.Description.ToMutable());

        }

        #endregion

        #region (static) TryParsePublicKey(JSON, out Key, out ErrorResponse)

        /// <summary>
        /// A public key of a party: as POI 3 writes it, {"@id"?, "key", "notBefore"?, "notAfter"?}, or the Base64
        /// of its COSE key alone. Its identification is calculated where it is not given; a private key is refused,
        /// as it is no longer private once it was sent here.
        /// </summary>
        /// <param name="JSON">The key.</param>
        /// <param name="Key">The public key.</param>
        /// <param name="ErrorResponse">Why it is none.</param>
        public static Boolean TryParsePublicKey(JToken?                                 JSON,
                                                [NotNullWhen(true)]  out POIPublicKey?  Key,
                                                [NotNullWhen(false)] out String?        ErrorResponse)
        {

            Key = null;

            var json = JSON?.Type == JTokenType.String
                           ? new JObject(new JProperty("key", JSON.Value<String>()))
                           : JSON as JObject;

            if (json is null || json["key"]?.Type != JTokenType.String)
            {
                ErrorResponse = "a key is the Base64 of its COSE key, or {\"key\": ...} as POI writes it";
                return false;
            }

            Byte[] bytes;

            try
            {
                bytes = Convert.FromBase64String(json["key"]!.Value<String>()!.Trim());
            }
            catch (FormatException)
            {
                ErrorResponse = "a key is the Base64 of its COSE key, and this is no Base64";
                return false;
            }

            if (!COSEKey.TryParse(bytes, out var coseKey, out var coseError))
            {
                ErrorResponse = $"this is no COSE key: {coseError}";
                return false;
            }

            if (coseKey.IsPrivate)
            {
                ErrorResponse = "this is a private key, and only its public half is given to anybody: " +
                                "it is no longer private now, so make a new one";
                return false;
            }

            json = (JObject) json.DeepClone();
            json["key"] = Convert.ToBase64String(bytes);

            if (json["@id"] is null)
                json["@id"] = new POIPublicKey(coseKey).Id;

            return POIPublicKey.TryParse(json, out Key, out ErrorResponse);

        }

        #endregion

        #region (private static) TryParsePublicKeys(JSON, Kind, out Keys, out ErrorResponse)

        private static Boolean TryParsePublicKeys(JToken?                                 JSON,
                                                  String                                  Kind,
                                                  out IReadOnlyList<POIPublicKey>         Keys,
                                                  [NotNullWhen(false)] out String?        ErrorResponse)
        {

            var keys  = new List<POIPublicKey>();
            Keys      = keys;

            if (JSON is not JArray array || array.Count == 0)
            {
                ErrorResponse = $"it needs at least one {Kind}, '{Kind.Replace(" key", "")}Keys': [...]";
                return false;
            }

            for (var index = 0; index < array.Count; index++)
            {

                if (!TryParsePublicKey(array[index], out var key, out var error))
                {
                    ErrorResponse = $"{Kind} {index + 1}: {error}";
                    return false;
                }

                keys.Add(key);

            }

            ErrorResponse = null;
            return true;

        }

        #endregion

        #region (private static) Invalid(Message)

        private static RoamingNetworkCreation Invalid(String Message)

            => new (RoamingNetworkCreationStatus.Invalid, Message);

        #endregion


        #region (private) WhyPOIServerRefused(Server, Certificate, Chain, PolicyErrors, Anchor = null)

        /// <summary>
        /// Why not to go ahead with a connection to another hub that showed this certificate, or null to go ahead: as
        /// the node judges a server - see <see cref="WWCPNode.JudgeServer"/> - for <see cref="POICertificateUsage"/>.
        /// </summary>
        /// <remarks>
        /// Issued for the hub's name, and its chain ending at a root this machine trusts or at a TLS root of the
        /// certificate store kept for "poi". Revocation is asked online for at most <see cref="WWCPNode.RevocationWait"/>:
        /// what is revoked is refused, what could not be asked in time is not held against it, so a CA whose OCSP
        /// responder or CRL is out of reach does not cut the hubs off. A refusal, and another certificate than the hub
        /// showed before, is written into the log.
        /// </remarks>
        /// <param name="Server">The name or address the hub was reached at.</param>
        /// <param name="Certificate">The certificate it showed.</param>
        /// <param name="Chain">The chain this machine built for it.</param>
        /// <param name="PolicyErrors">What the handshake found wrong with it.</param>
        /// <param name="Anchor">Where to keep the root of the certificate store the hub is believed through, for a connection that is let go of once that root no longer vouches for it; null for a connection nobody asks again.</param>
        private String? WhyPOIServerRefused(String            Server,
                                            X509Certificate?  Certificate,
                                            X509Chain?        Chain,
                                            SslPolicyErrors   PolicyErrors,
                                            PeerAnchor?       Anchor   = null)
        {

            var judgement = JudgeServer(POICertificateUsage,
                                        Server,
                                        Pins:          null,
                                        Certificate:   Certificate is null or X509Certificate2
                                                           ? Certificate as X509Certificate2
                                                           : X509CertificateLoader.LoadCertificate(Certificate.GetRawCertData()),
                                        Chain:         Chain,
                                        PolicyErrors:  PolicyErrors,
                                        Evidence:      false);

            if (Anchor is not null)
                Anchor.Root = judgement.Accepted && judgement.AnchoredBy is not null ? judgement.RootFingerprint : null;

            if (!judgement.Accepted)
                return $"The hub {Server}: {WhyRefused(judgement)}";

            // Kept first and asked then: where the root went during this handshake, whoever was told of that may have
            // looked before it was kept.
            return VouchesForPOI(Anchor?.Root)
                       ? null
                       : $"The hub {Server}: the root '{judgement.AnchoredBy}' it was believed through no longer vouches for it.";

        }

        #endregion

        #region (private) DisposePOI()

        /// <summary>
        /// Let go of the POI API and of the stores of its roaming networks.
        /// </summary>
        private async ValueTask DisposePOI()
        {

            // Before the roaming networks they publish.
            await DisposeDatexIIAsync();

            // Before the peers it would connect anew.
            await StopWatchingPOIRoots();

            // Before the stores of the copies are let go of.
            await StopFollowing();

            Interlocked.Exchange(ref shareholderHTTPClient, null)?.Dispose();

            await POI.DisposeAsync();

            lock (poiLock)
            {

                // Detached first: a compaction running in the background is waited for, and none starts into a store disposed.
                foreach (var history in poiHistories)
                    history.DetachStore();

                poiHistories.Clear();

                foreach (var store in poiStores)
                    store.Dispose();

                poiStores.Clear();

                foreach (var archive in poiArchives)
                    archive.Dispose();

                poiArchives.Clear();

            }

        }

        #endregion

    }


    /// <summary>
    /// The store of a roaming network keeps growing, as its compaction waits for the witnesses the "poi" section names.
    /// </summary>
    /// <param name="Witnessed">How many trusted witness organizations signed the checkpoint it would compact to.</param>
    /// <param name="Required">How many must have signed it.</param>
    /// <param name="NoCheckpoint">Whether the history has no checkpoint yet, which no witness can have signed.</param>
    public sealed record CompactionWitnessWait(Int32    Witnessed,
                                               Int32    Required,
                                               Boolean  NoCheckpoint   = false)
    {

        /// <summary>
        /// What it means, in one sentence.
        /// </summary>
        public String Text

            => NoCheckpoint
                   ? $"Its store keeps growing: commits are kept until a checkpoint carrying the quorum of the operator is signed by {Required} trusted witness organization{(Required == 1 ? "" : "s")}, and it has no checkpoint yet."
                   : $"Its store keeps growing: commits are kept until a checkpoint carrying the quorum of the operator is signed by {Required} trusted witness organization{(Required == 1 ? "" : "s")}, the latest one is signed by {Witnessed}.";

        /// <summary>
        /// What it is, as the API says it.
        /// </summary>
        public JObject ToJSON()

            => new (new JProperty("witnessed",          Witnessed),
                    new JProperty("requiredWitnesses",  Required),
                    new JProperty("text",               Text));

    }

}
