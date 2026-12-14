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

using Newtonsoft.Json.Linq;

using cloud.charging.open.protocols.WWCP.POI;

#endregion

namespace cloud.charging.open.RoamingHub
{

    /// <summary>
    /// What a hub goes on with by itself where several hold the keys of the operator of a roaming network
    /// (SHAREHOLDERS.md, phase 6): somebody decides once per change at each hub, and what follows from that is done
    /// by the hub, when it looks - whenever it is told that something waits or was done, after it connected to a hub
    /// it follows, and every <see cref="AttestationCheckEvery"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No decision, and so done by itself: the change set of a key statement all signed who must is made where the
    /// roaming network is made, by the hub that signed that key statement; a hub that signed a key statement signs
    /// the change set of it; the hub that asked to hold the keys signs the change set admitting it; and a hub signs
    /// the commit of a change set it signed, so that its head is attested by it from then on.
    /// </para>
    /// <para>
    /// A decision, and never done by itself: signing a key statement - admitting, dismissing, agreeing to another
    /// identity key, stating the keys anew - resigning, approving a change set of the operator, and signing a commit
    /// of a change set this hub did not sign - unless its configuration says that it signs all commits it took of
    /// a roaming network followed, "signCommits". What waits for somebody here is said in the log, once, and
    /// kept per roaming network as the last look found it, <see cref="WaitingHere"/>: the list of the roaming
    /// networks says it.
    /// </para>
    /// <para>
    /// The changes waiting where a roaming network is made are kept beside its store, in "shareholderChanges.json",
    /// and read at the start.
    /// </para>
    /// <para>
    /// Told is a notice, not the content: the hub where a roaming network is made pushes one to those following its
    /// history whenever a change of the holders waits anew, otherwise or no longer - the topic
    /// <see cref="ShareholderChangesTopic"/> - beside the change sets waiting, which the POI API pushes. A hub told
    /// reads what waits as it does when it looks by the timer, and verifies it the same: a notice forged or lost
    /// does no harm.
    /// </para>
    /// </remarks>
    public partial class RoamingHub
    {

        #region Data

        /// <summary>
        /// The changes of the holders of the keys of the operator waiting, beside the store of a roaming network made here.
        /// </summary>
        public const String  ShareholderChangesFileName   = "shareholderChanges.json";

        /// <summary>
        /// How many commits behind the head of a roaming network followed are looked at for a signature of this hub.
        /// </summary>
        public const Int32   MaxCommitsSignedByItself      = 8;

        private readonly Dictionary<RoamingNetwork_Id, String>  shareholderChangesKept   = [];

        private readonly SemaphoreSlim                          shareholdersAdvancing    = new (1, 1);

        private readonly HashSet<String>                        undecidedSaid            = [];

        /// <summary>
        /// What waits for somebody at this hub, per roaming network, as the last look at it found it: by the holder
        /// a change of the holders is about, or by the change set of the operator.
        /// </summary>
        private readonly Dictionary<RoamingNetwork_Id, Dictionary<String, String>>  waitingHere  = [];

        /// <summary>
        /// The topic of the WebSocket of a history made here: a notice of every change of the holders of the keys of
        /// its operator that waits anew, otherwise or no longer, { holder, kind, waits }.
        /// </summary>
        public const String  ShareholderChangesTopic      = "shareholderChanges";

        private readonly Dictionary<(RoamingNetwork_Id RoamingNetworkId, String Holder), (ShareholderChangeKind Kind, String Text)>  shareholderChangesTold  = [];

        private readonly System.Collections.Concurrent.ConcurrentDictionary<RoamingNetwork_Id, Boolean>  shareholdersAsked  = [];

        private Int32  shareholdersLookQueued;

        /// <summary>
        /// Whether this hub looks at what waits as soon as it is told, connected, or took a commit: yes. Otherwise
        /// only every <see cref="AttestationCheckEvery"/>, and when asked, <see cref="AdvanceShareholders"/>.
        /// </summary>
        public Boolean  LooksWhenTold    { get; set; } = true;

        #endregion


        #region (private) KeepShareholderChanges(RoamingNetworkId)

        /// <summary>
        /// Write the changes of the holders waiting in the given roaming network made here beside its store, where
        /// they are not what was written last; none of them, no file. Locked by the caller.
        /// </summary>
        private void KeepShareholderChanges(RoamingNetwork_Id RoamingNetworkId)
        {

            var changes  = shareholderChanges.
                               Where  (change => change.Key.RoamingNetworkId == RoamingNetworkId).
                               OrderBy(change => change.Key.Holder, StringComparer.Ordinal).
                               Select (change => change.Value.ToJSON()).
                               ToArray();

            TellShareholderChanges(RoamingNetworkId);

            var text     = changes.Length > 0
                               ? new JArray(changes).ToString(Newtonsoft.Json.Formatting.Indented)
                               : "";

            if (shareholderChangesKept.TryGetValue(RoamingNetworkId, out var kept)
                    ? kept == text
                    : text.Length == 0)
            {
                return;
            }

            try
            {

                var file = Path.Combine(POIDirectory, RoamingNetworkId.ToString(), ShareholderChangesFileName);

                if (text.Length == 0)
                    File.Delete(file);

                else
                {
                    File.WriteAllText(file + ".new", text);
                    File.Move        (file + ".new", file, overwrite: true);
                }

                shareholderChangesKept[RoamingNetworkId] = text;

            }
            catch (Exception e)
            {
                Log.Exception(e, $"The changes of the holders of the keys of the operator waiting in the roaming network '{RoamingNetworkId}' could not be kept: they are forgotten at a restart.", "poi", "shareholders", "store");
            }

        }

        #endregion

        #region (private) TellShareholderChanges(RoamingNetworkId)

        /// <summary>
        /// Tell those following the history of the given roaming network made here which changes of the holders wait
        /// anew, otherwise than told last, or no longer: a notice each, queued. And this hub looks at it soon, as
        /// one told does: so it knows what of it waits for somebody here. Locked by the caller.
        /// </summary>
        private void TellShareholderChanges(RoamingNetwork_Id RoamingNetworkId)
        {

            var anything = false;

            void Tell(String Holder, ShareholderChangeKind Kind, Boolean Waits)
            {

                anything = true;

                try
                {
                    POI.PushToHistorySubscribers(RoamingNetworkId,
                                                 ShareholderChangesTopic,
                                                 new JObject(
                                                     new JProperty("holder",  Holder),
                                                     new JProperty("kind",    Kind.ToString().ToLowerInvariant()),
                                                     new JProperty("waits",   Waits)
                                                 ));
                }
                catch (Exception e)
                {
                    Log.Exception(e, $"The roaming network '{RoamingNetworkId}': those following it could not be told of a change of the holders of the keys of its operator.", "poi", "shareholders");
                }
            }

            foreach (var change in shareholderChanges.Where(change => change.Key.RoamingNetworkId == RoamingNetworkId).ToArray())
            {

                var text = change.Value.ToJSON().ToString(Newtonsoft.Json.Formatting.None);

                if (shareholderChangesTold.TryGetValue(change.Key, out var told) && told.Text == text)
                    continue;

                shareholderChangesTold[change.Key] = (change.Value.Kind, text);
                Tell(change.Key.Holder, change.Value.Kind, true);

            }

            foreach (var gone in shareholderChangesTold.Where(gone => gone.Key.RoamingNetworkId == RoamingNetworkId &&
                                                                      !shareholderChanges.ContainsKey(gone.Key)).ToArray())
            {
                shareholderChangesTold.Remove(gone.Key);
                Tell(gone.Key.Holder, gone.Value.Kind, false);
            }

            if (anything)
                AdvanceShareholdersSoon(RoamingNetworkId);

        }

        #endregion

        #region (private) ReadShareholderChanges(History, Directory)

        /// <summary>
        /// Read the changes of the holders waiting in the given roaming network made here, as they were kept in its
        /// directory: those that still fit its head. Everything in them is signed, and verified again when it is used.
        /// </summary>
        private void ReadShareholderChanges(RoamingNetworkHistory  History,
                                            String                 Directory)
        {

            var file = Path.Combine(Directory, ShareholderChangesFileName);

            if (!File.Exists(file))
                return;

            try
            {

                var text  = File.ReadAllText(file);
                var read  = 0;

                lock (poiLock)
                {

                    foreach (var changeJSON in (POIJSON.Read(text) as JArray)?.OfType<JObject>() ?? [])
                    {

                        if (!ShareholderChange.TryParse(changeJSON, History.RoamingNetworkId, out var change, out var error))
                        {
                            Log.Error($"A change of the holders of the keys of the operator of the roaming network '{History.RoamingNetworkId}' in '{file}' can not be read: {error}", "poi", "shareholders");
                            continue;
                        }

                        if (ChangeError(change, History.Head.RoamingNetwork) is String changeError)
                        {
                            Log.Notice($"A change of the holders of the keys of the operator of the roaming network '{History.RoamingNetworkId}' waits no longer: {changeError}", "poi", "shareholders");
                            continue;
                        }

                        shareholderChanges[(History.RoamingNetworkId, change.Holder)] = change;
                        read++;

                    }

                    shareholderChangesKept[History.RoamingNetworkId] = text;

                    ForgetWhatIsDone(History);

                }

                if (read > 0)
                    Log.Info($"{read} change(s) of the holders of the keys of the operator of the roaming network '{History.RoamingNetworkId}' wait still.", "poi", "shareholders");

            }
            catch (Exception e)
            {
                Log.Exception(e, $"The changes of the holders of the keys of the operator waiting in '{file}' can not be read.", "poi", "shareholders", "store");
            }

        }

        #endregion


        #region (private) AdvanceShareholdersSoon(RoamingNetworkId)

        /// <summary>
        /// Look at the given roaming network soon, without waiting for it: this hub was told that something of it
        /// waits or was done, connected to where it is followed, or took a commit of it. Whatever is asked for while
        /// a look is at it is looked at by one more, after it.
        /// </summary>
        private void AdvanceShareholdersSoon(RoamingNetwork_Id RoamingNetworkId)
        {

            if (!LooksWhenTold)
                return;

            shareholdersAsked[RoamingNetworkId] = true;

            if (Interlocked.Exchange(ref shareholdersLookQueued, 1) == 1)
                return;

            _ = Task.Run(async () => {

                var locked = false;

                try
                {

                    await shareholdersAdvancing.WaitAsync();
                    locked = true;

                    // From here on, whatever is asked for queues the next look.
                    Interlocked.Exchange(ref shareholdersLookQueued, 0);

                    var asked = shareholdersAsked.Keys.ToArray();

                    foreach (var id in asked)
                        shareholdersAsked.TryRemove(id, out _);

                    await LookAtShareholders(asked);

                }
                catch (ObjectDisposedException)
                {
                    // The hub was stopped.
                }
                catch (Exception e)
                {
                    Log.Exception(e, "The changes of the holders of the keys of an operator could not be gone on with.", "poi", "shareholders");
                }
                finally
                {
                    if (locked)
                        shareholdersAdvancing.Release();
                }

            });

        }

        #endregion

        #region WaitingHere / WaitingHereOf(RoamingNetworkId)

        /// <summary>
        /// What waits for somebody at this hub, per roaming network it makes or follows: a key statement to sign -
        /// admitting, dismissing, agreeing to another identity key, stating the keys anew - resigning where the
        /// others dismiss it, and a change set of the operator to approve or refuse. As the last look found it; what
        /// somebody decided here since is in it no longer.
        /// </summary>
        public IReadOnlyDictionary<RoamingNetwork_Id, IReadOnlyList<String>> WaitingHere
        {
            get
            {
                lock (waitingHere)
                    return waitingHere.Where       (network => network.Value.Count > 0).
                                       ToDictionary(network => network.Key,
                                                    network => (IReadOnlyList<String>) [ .. network.Value.Values ]);
            }
        }

        /// <summary>
        /// What waits for somebody at this hub in the given roaming network: see <see cref="WaitingHere"/>.
        /// </summary>
        public IReadOnlyList<String> WaitingHereOf(RoamingNetwork_Id RoamingNetworkId)
        {
            lock (waitingHere)
                return waitingHere.TryGetValue(RoamingNetworkId, out var waiting)
                           ? [ .. waiting.Values ]
                           : [];
        }

        /// <summary>
        /// Somebody decided here: what waited of the given holder, or change set, waits for somebody here no longer.
        /// </summary>
        private void DecidedHere(RoamingNetwork_Id  RoamingNetworkId,
                                 String             Of)
        {
            lock (waitingHere)
            {
                if (waitingHere.TryGetValue(RoamingNetworkId, out var waiting) && waiting.Remove(Of) && waiting.Count == 0)
                    waitingHere.Remove(RoamingNetworkId);
            }
        }

        /// <summary>
        /// What a look at the given roaming network found waiting for somebody here, in the place of what was before.
        /// </summary>
        private void KeepWaitingHere(RoamingNetwork_Id           RoamingNetworkId,
                                     Dictionary<String, String>  Found)
        {

            // Said of one roaming network: without naming it once more.
            var prefix = $"The roaming network '{RoamingNetworkId}': ";

            lock (waitingHere)
            {

                if (Found.Count == 0)
                    waitingHere.Remove(RoamingNetworkId);

                else
                    waitingHere[RoamingNetworkId] = Found.ToDictionary(found => found.Key,
                                                                       found => found.Value.StartsWith(prefix, StringComparison.Ordinal) && found.Value.Length > prefix.Length
                                                                                    ? Char.ToUpperInvariant(found.Value[prefix.Length]) + found.Value[(prefix.Length + 1)..]
                                                                                    : found.Value);

            }

        }

        #endregion

        #region (private) ChangeSetsWaitingHere(RoamingNetworkId, Head, OfChanges)

        /// <summary>
        /// The change sets of the given roaming network that wait for a signature of its operator and are not signed
        /// by this hub, one of the holders of its keys: approved or refused by somebody here. Not those of a change
        /// of the holders, which follow from its key statement. Null where a server followed could not be asked.
        /// </summary>
        private async Task<IReadOnlyList<(String ChangeSetId, ShareholderChangeResult Result)>?> ChangeSetsWaitingHere(RoamingNetwork_Id       RoamingNetworkId,
                                                                                                                         RoamingNetwork          Head,
                                                                                                                         IReadOnlySet<String>    OfChanges)
        {

            if (Head.Operator is not RoamingNetworkOperator networkOperator ||
                NetworkOperator.SigningKeyIdIn(Head) is not String signingKeyId)
            {
                return [];
            }

            if (await PendingChangeSetsOf(RoamingNetworkId) is not JArray pending)
                return null;

            var found       = new List<(String, ShareholderChangeResult)>();
            var operatorId  = networkOperator.Id.ToString();
            var command     = $"{CommandLine.RoamingNetworksCommand.CommandName} {RoamingNetworkId}";

            foreach (var waiting in pending.OfType<JObject>())
            {

                if (waiting["status"]?.Value<String>() != "pending"            ||
                    waiting["changeSet"] is not JObject changeSet              ||
                    changeSet["@id"]?.Value<String>() is not String changeSetId ||
                    OfChanges.Contains(changeSetId))
                {
                    continue;
                }

                if (changeSet["signatures"]?.OfType<JObject>().Any(signature => signature["keyId"]?.Value<String>() == signingKeyId) == true)
                    continue;

                // What it waits for is said by change: of its operator, or of somebody else.
                if (waiting["missing"]?.Values<String>().Any(missing => missing?.Contains(operatorId, StringComparison.Ordinal) == true) != true)
                    continue;

                found.Add((changeSetId,
                           new (ShareholderChangeStatus.Undecided,
                                $"The roaming network '{RoamingNetworkId}': the change set '{changeSetId}' of its operator waits for somebody at this hub, " +
                                $"'{command} approve {changeSetId}' or '{command} refuse {changeSetId}'; '{command} pending' shows it.")));

            }

            return found;

        }

        #endregion

        #region AdvanceShareholders()

        /// <summary>
        /// Go on with what follows from what was decided at this hub, in every roaming network it makes and in every
        /// one it follows: see the remarks of this class. What the timer does every
        /// <see cref="AttestationCheckEvery"/>; nothing while it is at it already.
        /// </summary>
        /// <returns>What was done, said.</returns>
        public async Task<IReadOnlyList<String>> AdvanceShareholders()
        {

            if (!await shareholdersAdvancing.WaitAsync(0))
                return [];

            try
            {
                return await LookAtShareholders(null);
            }
            finally
            {
                shareholdersAdvancing.Release();
            }

        }

        #endregion

        #region (private) LookAtShareholders(Only)

        /// <summary>
        /// What <see cref="AdvanceShareholders"/> does, in the given roaming networks only, or in all of them. One at
        /// a time: its callers hold <see cref="shareholdersAdvancing"/>.
        /// </summary>
        private async Task<IReadOnlyList<String>> LookAtShareholders(IReadOnlyCollection<RoamingNetwork_Id>? Only)
        {

            var done = new List<String>();

            {

                // What waits for somebody here in the roaming network looked at, by what it is of.
                var here = new Dictionary<String, String>();

                void Take(ShareholderChangeResult Result, String Of)
                {

                    if (Result.Status is ShareholderChangeStatus.Waiting or ShareholderChangeStatus.Committed)
                    {
                        done.Add(Result.Message);
                        Log.Notice("By itself: " + Result.Message, "poi", "shareholders", "security");
                    }

                    else if (Result.Status == ShareholderChangeStatus.Undecided)
                    {

                        Boolean said;

                        lock (undecidedSaid)
                        {

                            if (undecidedSaid.Count > 1000)
                                undecidedSaid.Clear();

                            said = !undecidedSaid.Add(Result.Message);

                        }

                        if (!said)
                            Log.Notice(Result.Message, "poi", "shareholders", "security");

                        here[Of] = Result.Message;

                    }

                }

                #region Where the roaming network is made

                foreach (var history in HistoriesOfTheNetworkOperator().ToArray())
                {

                    if (Only?.Contains(history.RoamingNetworkId) == false)
                        continue;

                    (ShareholderChangeKind Kind, String Holder)[] waiting;

                    lock (poiLock)
                        waiting = [ .. shareholderChanges.Where (change => change.Key.RoamingNetworkId == history.RoamingNetworkId).
                                                          Select(change => (change.Value.Kind, change.Value.Holder)) ];

                    here = [];

                    foreach (var (kind, holder) in waiting)
                    {
                        try
                        {
                            Take(await ChangeShareholders(kind, history.RoamingNetworkId, holder, ByItself: true), holder);
                        }
                        catch (Exception e)
                        {
                            Log.Exception(e, $"The roaming network '{history.RoamingNetworkId}': a change of the holders of the keys of its operator could not be gone on with.", "poi", "shareholders");
                        }
                    }

                    // The change sets of the operator somebody else made: approved or refused by somebody here.
                    HashSet<String> ofChanges;

                    lock (poiLock)
                        ofChanges = [ .. shareholderChanges.Where (change => change.Key.RoamingNetworkId == history.RoamingNetworkId && change.Value.ChangeSetId.HasValue).
                                                            Select(change => change.Value.ChangeSetId!.Value.ToString()) ];

                    foreach (var (changeSetId, result) in await ChangeSetsWaitingHere(history.RoamingNetworkId, history.Head.RoamingNetwork, ofChanges) ?? [])
                        Take(result, changeSetId);

                    KeepWaitingHere(history.RoamingNetworkId, here);

                    // The commits of the other holders' hubs, and the merges with them (phase 7.1).
                    try
                    {
                        done.AddRange(await SignCommitsByItself(history.RoamingNetworkId, history));
                    }
                    catch (Exception e)
                    {
                        Log.Exception(e, $"The roaming network '{history.RoamingNetworkId}': its commits could not be signed.", "poi", "shareholders");
                    }

                }

                #endregion

                // A token refused at another hub, shown there again once a while has passed (RoamingHub.POIPushes.cs).
                if (Only is null)
                {
                    try
                    {
                        await RetryRefusedPushTokens();
                    }
                    catch (Exception e)
                    {
                        Log.Exception(e, "The tokens refused at other hubs could not be shown again.", "poi", "push");
                    }
                }

                #region Where it is followed

                if (NetworkOperator.Holder is String self)
                {
                    foreach (var network in FollowedRoamingNetworks)
                    {

                        if (network.History is not RoamingNetworkHistory copy || Only?.Contains(network.Id) == false)
                            continue;

                        // What this hub is there, as its head says, and whom it is connected with (phase 7.1).
                        try
                        {
                            await KeepPeersOf(network);
                        }
                        catch (Exception e)
                        {
                            Log.Exception(e, $"The roaming network '{network.Id}': its peers could not be kept.", "poi", "follow");
                        }

                        var holds = NetworkOperator.SigningKeyIdIn(copy.Head.RoamingNetwork) is not null;

                        // The change sets waiting, exchanged with the other holders' hubs (phase 7.2).
                        if (holds)
                        {
                            try
                            {
                                done.AddRange(await ExchangePending(network));
                            }
                            catch (Exception e)
                            {
                                Log.Exception(e, $"The roaming network '{network.Id}': the change sets waiting could not be exchanged.", "poi", "shareholders");
                            }
                        }

                        IReadOnlyList<ShareholderChange> changes;

                        var reached = true;

                        here = [];

                        // A holder's hub: what waits here, after it asked the others what waits there (phase 7.2).
                        if (holds)
                        {

                            try
                            {
                                await ExchangeShareholderChanges(network);
                            }
                            catch (Exception e)
                            {
                                Log.Exception(e, $"The roaming network '{network.Id}': the changes of the holders waiting could not be exchanged.", "poi", "shareholders");
                            }

                            lock (poiLock)
                            {
                                ForgetWhatIsDone(copy);
                                changes = [ .. shareholderChanges.Where(change => change.Key.RoamingNetworkId == network.Id).Select(change => change.Value) ];
                            }

                        }

                        // A hub that only follows: what waits where it follows.
                        else
                        {
                            try
                            {
                                changes = await GetChanges(network);
                            }
                            catch
                            {
                                // No hub, or not reached right now: asked again next time.
                                changes  = [];
                                reached  = false;
                            }
                        }

                        // Asking to hold its keys, where the configuration says so: once.
                        if (!holds)
                        {
                            try
                            {
                                if (await HoldAsConfigured(network, changes) is String asked)
                                    done.Add(asked);
                            }
                            catch (Exception e)
                            {
                                Log.Exception(e, $"The roaming network '{network.Id}': this hub could not ask to hold the keys of its operator as the configuration says.", "poi", "shareholders", "config");
                            }
                        }

                        foreach (var change in changes)
                        {
                            try
                            {

                                if (holds)
                                    Take(await ChangeShareholders(change.Kind, network.Id, change.Holder, ByItself: true), change.Holder);

                                else if (change.Kind == ShareholderChangeKind.Admit && change.Holder == self)
                                    Take(await Join(network.Id, null, ByItself: true), change.Holder);

                            }
                            catch (Exception e)
                            {
                                Log.Exception(e, $"The roaming network '{network.Id}': a change of the holders of the keys of its operator could not be gone on with.", "poi", "shareholders");
                            }
                        }

                        // The change sets of the operator: approved or refused by somebody here.
                        if (holds && reached)
                        {
                            try
                            {

                                if (await ChangeSetsWaitingHere(network.Id,
                                                                copy.Head.RoamingNetwork,
                                                                changes.Where (change => change.ChangeSetId.HasValue).
                                                                        Select(change => change.ChangeSetId!.Value.ToString()).
                                                                        ToHashSet()) is { } waitingHere)
                                {
                                    foreach (var (changeSetId, result) in waitingHere)
                                        Take(result, changeSetId);
                                }

                                else
                                    reached = false;

                            }
                            catch
                            {
                                reached = false;
                            }
                        }

                        // Where it could not be asked, what waited before is not forgotten.
                        if (reached)
                            KeepWaitingHere(network.Id, here);

                        try
                        {
                            done.AddRange(await SignCommitsByItself(network.Id, copy));
                        }
                        catch (Exception e)
                        {
                            Log.Exception(e, $"The roaming network '{network.Id}': its commits could not be signed.", "poi", "shareholders");
                        }

                    }
                }

                #endregion

            }

            return done;

        }

        #endregion

        #region (private) SignCommitsByItself(RoamingNetworkId, History)

        /// <summary>
        /// Sign commits of the given roaming network as one of the holders of the keys of its operator: the head and
        /// up to <see cref="MaxCommitsSignedByItself"/> commits behind it, both parents of a merge, as far as they lack
        /// its signature. Which, the configuration says ("signCommits" beside its trust anchor, SHAREHOLDERS.md,
        /// phase 6.4): those whose change set this hub signed, as it approved what they change, unless it says
        /// otherwise; none; or all of them back to the last one this hub signed or approved, as it verified each to
        /// take it. A merge says nothing its two commits do not, so it is signed where both of them are signed here
        /// (phase 7.1), the older ones first. What is not signed here is signed when somebody says so. All of them only
        /// while the head leads by the quorum of the operator, not by its revision alone: a conflicting branch pushed
        /// by another server that leads by its revision alone would be backed by the signatures of the holders and lead
        /// for good (POI3-ISSUES.md, task "commit pushes between hubs"); while another tip equals the head in its
        /// quorum rank, this hub signs what it approved, and the rest when somebody says so.
        /// </summary>
        /// <param name="RoamingNetworkId">A roaming network this hub makes or follows.</param>
        /// <param name="History">Its history here.</param>
        private async Task<IReadOnlyList<String>> SignCommitsByItself(RoamingNetwork_Id      RoamingNetworkId,
                                                                      RoamingNetworkHistory  History)
        {

            var signed = new List<String>();
            var which  = poiConfiguration.SignCommitsOf(RoamingNetworkId);

            if (which == Configuration.POISignCommits.None)
                return signed;

            var head = History.Head;

            if (NetworkOperator.CommitSignerIn(head.RoamingNetwork) is not RoamingNetworkCommitSigner signer)
                return signed;

            var signsAll = which == Configuration.POISignCommits.All && LeadsByQuorum(History);

            var mine = new HashSet<String>(StringComparer.Ordinal) {
                           NetworkOperator.IdentityKey.Id,
                           NetworkOperator.SigningKey. Id
                       };

            foreach (var keyId in new[] {
                                      NetworkOperator.NextIdentityKey?.Id,
                                      NetworkOperator.IdentityKeyIdIn(head.RoamingNetwork),
                                      NetworkOperator.SigningKeyIdIn (head.RoamingNetwork)
                                  })
            {
                if (keyId is not null)
                    mine.Add(keyId);
            }

            Boolean IsSigned(RoamingNetworkCommit Commit)
                => Commit.Signatures.Any(signature => signature.KeyId == signer.KeyId && signature.Role == signer.Role);

            Boolean IsApproved(RoamingNetworkCommit Commit)
                => !Commit.IsMerge && Commit.ChangeSet?.Signatures.Any(signature => mine.Contains(signature.KeyId)) == true;

            #region The commits lacking its signature, from the head backwards

            var lacking  = new List<RoamingNetworkCommit>();
            var seen     = new HashSet<RoamingNetworkCommit_Id> { head.Commit.Id };
            var next     = new Queue<RoamingNetworkCommit>();

            next.Enqueue(head.Commit);

            while (next.Count > 0 && lacking.Count <= MaxCommitsSignedByItself)
            {

                var commit = next.Dequeue();

                // Signed from here on backwards.
                if (IsSigned(commit))
                    continue;

                lacking.Add(commit);

                // All of them: back to the last one this hub approved, not what was before it held a key.
                if (which == Configuration.POISignCommits.All && IsApproved(commit))
                    continue;

                if (!commit.ParentIds.IsDefaultOrEmpty)
                    foreach (var parentId in commit.ParentIds)
                        if (seen.Add(parentId) && History.TryGetCommit(parentId, out var parent))
                            next.Enqueue(parent);

            }

            #endregion

            var heldBack = 0;

            // The older ones first: a merge is signed once both its commits are.
            foreach (var lacked in lacking.OrderBy(commit => commit.Revision))
            {

                if (!History.TryGetCommit(lacked.Id, out var commit) || IsSigned(commit))
                    continue;

                var approved = commit.IsMerge
                                   ? !commit.ParentIds.IsDefaultOrEmpty &&
                                      commit.ParentIds.All(parentId => History.TryGetCommit(parentId, out var parent) && IsSigned(parent))
                                   : IsApproved(commit);

                if (!approved && !signsAll)
                {

                    if (which == Configuration.POISignCommits.All && heldBack++ == 0)
                        Log.Notice($"The commit '{commit.Id}' of the roaming network '{RoamingNetworkId}' and those after it are not signed by this hub by itself, " +
                                   $"although the configuration says \"all\": another tip equals the head '{head.Commit.Id}' in its quorum rank, " +
                                   "so that it leads by its revision alone. Sign it when you know it is the one.",
                                   "poi", "follow", "security", "config");

                    continue;

                }

                var signing = await SignCommitAsHolder(RoamingNetworkId, commit.Id);

                if (signing.Status == RoamingNetworkCommitSigningStatus.Signed)
                {

                    signed.Add(approved
                                   ? signing.Message
                                   : "As the configuration says: " + signing.Message);

                    if (!approved)
                        Log.Notice(signed[^1], "poi", "follow", "security", "config");

                }

            }

            return signed;

        }

        #endregion


        #region (private) LeadsByQuorum(History)

        /// <summary>
        /// Whether the head of the given history leads by the quorum of the operator of its roaming network: it is the only
        /// tip, or its quorum-anchored revision is higher than the one of every other tip (SPECIFICATION.md of WWCP POI,
        /// section 5.3). Where another tip equals it, its revision alone made it the head.
        /// </summary>
        private Boolean LeadsByQuorum(RoamingNetworkHistory History)
        {

            var tips = History.Tips;

            if (tips.Count <= 1)
                return true;

            var now       = TimeProvider.GetUtcNow();
            var headId    = History.Head.Commit.Id;
            var headRank  = History.QuorumAnchoredRevision(headId, now) ?? -1L;

            return tips.Where(tip => tip.Commit.Id != headId).
                        All  (tip => (History.QuorumAnchoredRevision(tip.Commit.Id, now) ?? -1L) < headRank);

        }

        #endregion

    }

}
