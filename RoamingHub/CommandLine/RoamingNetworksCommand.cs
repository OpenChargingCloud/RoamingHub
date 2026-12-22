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

using System.Diagnostics.CodeAnalysis;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.CLI;
using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;

using cloud.charging.open.protocols.WWCP.POI;
using cloud.charging.open.protocols.WWCP.Node.Web;

#endregion

namespace cloud.charging.open.RoamingHub.CommandLine
{

    /// <summary>
    /// The roaming networks of the points of interest: listed, a new one made, one shown, and a party added to one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// roamingNetworks lists them, each with its revision, its operator and what it holds, and below it what waits
    /// there for somebody at this hub, as a holder of the keys of its operator; roamingNetworks add
    /// &lt;id&gt; [&lt;name&gt;] makes one, operated by this hub - see roamingNetworkOperator. roamingNetworks
    /// &lt;id&gt; shows one with its parties and their keys; roamingNetworks &lt;id&gt; add chargingStationOperator
    /// &lt;operatorId&gt; signingKey &lt;key&gt; identityKey &lt;key&gt; [signingKey &lt;key&gt; | identityKey
    /// &lt;key&gt; ...] [&lt;name&gt;] adds one of its parties - as well eMobilityProvider, gridOperator,
    /// parkingOperator, chargingStationManufacturer, energyMeterManufacturer, transparencySoftwareManufacturer,
    /// conformityAssessmentBody or calibrationLaboratory - with the public keys of that party: each the Base64 of its
    /// COSE key, as the "key" of a public key in POI 3 says it; a grid operator and a conformity assessment body not
    /// taking part come without. A charging station or energy meter manufacturer and a calibration laboratory take
    /// homepage &lt;url&gt; after its keys as well. The words after the identification, or after the keys, are the
    /// name, in English.
    /// </para>
    /// <para>
    /// The accreditations of a calibration laboratory are the roaming network operator's (SPECIFICATION.md of WWCP
    /// POI, 4.1): roamingNetworks &lt;id&gt; accreditations &lt;laboratoryId&gt; lists them; roamingNetworks
    /// &lt;id&gt; accredit &lt;laboratoryId&gt; &lt;accreditation body&gt; &lt;number&gt; &lt;item types&gt;
    /// &lt;valid from&gt; &lt;valid until&gt; [scopeURL &lt;url&gt;] [scope &lt;text&gt;] states one, after ISO/IEC
    /// 17025:2017, for ChargingStation, EnergyMeter or both, separated by a comma, from and until an ISO 8601 time, a
    /// date alone from its beginning or until its end in UTC; one of the same accreditation body and number is replaced.
    /// roamingNetworks &lt;id&gt; unaccredit &lt;laboratoryId&gt; &lt;accreditation body&gt; &lt;number&gt; [end]
    /// removes one, or ends it now, which keeps the certificates signed while it held valid.
    /// </para>
    /// <para>
    /// Making one, adding a party and stating accreditations sign with the keys of this hub, and are poi:edit, as on
    /// the web interface: the administrators, and the console, which may do everything. Everything else in a roaming
    /// network comes as change sets its owners sign, submitted to the POI API.
    /// </para>
    /// </remarks>
    /// <param name="CLI">The command line.</param>
    public class RoamingNetworksCommand(HubCLI CLI) : ACLICommand<HubCLI>(CLI),
                                                      ICLICommand
    {

        #region Data

        /// <summary>
        /// The name this is typed as.
        /// </summary>
        public const String CommandName = "roamingNetworks";

        #endregion

        #region Suggest(Arguments)

        public override IEnumerable<SuggestionResponse> Suggest(String[] Arguments)
        {

            if (Arguments.Length == 1)
                return CommandName.StartsWith(Arguments[0], StringComparison.OrdinalIgnoreCase)
                           ? [ SuggestionResponse.CommandCompleted(CommandName) ]
                           : [];

            return [];

        }

        #endregion

        #region Execute(Arguments, CancellationToken)

        public override Task<String[]> Execute(String[]           Arguments,
                                               CancellationToken  CancellationToken)
        {

            var rest = Arguments.Skip(1).ToArray();

            if (rest.Length == 0)
                return Task.FromResult(Listed());

            if (rest[0].Equals("add", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(Add(rest[1..]));

            if (rest[0].Equals("follow", StringComparison.OrdinalIgnoreCase) && rest.Length > 1)
                return Follow(rest[1..]);

            if (rest[0].Equals("unfollow", StringComparison.OrdinalIgnoreCase) && rest.Length == 2)
                return Unfollow(rest[1]);

            if (rest[0].Equals("pushes", StringComparison.OrdinalIgnoreCase) && rest.Length == 1)
                return Task.FromResult(Pushes());

            if (rest[0].Equals("token", StringComparison.OrdinalIgnoreCase) && rest.Length == 3)
                return SetToken(rest[1], rest[2]);

            if (rest[0].Equals("untoken", StringComparison.OrdinalIgnoreCase) && rest.Length == 2)
                return SetToken(rest[1], null);

            if (!RoamingNetwork_Id.TryParse(rest[0], out var roamingNetworkId))
                return Task.FromResult<String[]>([ $"Usage: {Help()}" ]);

            if (rest.Length == 1)
                return Task.FromResult(Shown(roamingNetworkId));

            if (rest[1].Equals("add", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(AddParty(roamingNetworkId, rest[2..]));

            if (rest[1].Equals("accreditations", StringComparison.OrdinalIgnoreCase) && rest.Length == 3)
                return Task.FromResult(Accreditations(roamingNetworkId, rest[2]));

            if (rest[1].Equals("accredit", StringComparison.OrdinalIgnoreCase) && rest.Length >= 8)
                return Task.FromResult(Accredit(roamingNetworkId, rest[2..]));

            if (rest[1].Equals("unaccredit", StringComparison.OrdinalIgnoreCase) && (rest.Length == 5 || (rest.Length == 6 && rest[5].Equals("end", StringComparison.OrdinalIgnoreCase))))
                return Task.FromResult(Unaccredit(roamingNetworkId, rest[2], rest[3], rest[4], rest.Length == 6));

            if (rest[1].Equals("sign", StringComparison.OrdinalIgnoreCase) && rest.Length <= 3)
                return Sign(roamingNetworkId, rest.Length == 3 ? rest[2] : null);

            if (rest[1].Equals("shareholders", StringComparison.OrdinalIgnoreCase) && rest.Length == 2)
                return Task.FromResult(Shareholders(roamingNetworkId));

            if (rest[1].Equals("join", StringComparison.OrdinalIgnoreCase) && (rest.Length == 2 || (rest.Length == 4 && rest[2].Equals("at", StringComparison.OrdinalIgnoreCase))))
                return Join(roamingNetworkId, rest.Length == 4 ? rest[3] : null);

            if (rest[1].Equals("admit", StringComparison.OrdinalIgnoreCase) && rest.Length > 2)
                return ChangeShareholders(roamingNetworkId, "admit", String.Join(" ", rest[2..]));

            if (rest[1].Equals("dismiss", StringComparison.OrdinalIgnoreCase) && rest.Length > 2)
                return ChangeShareholders(roamingNetworkId, "dismiss", String.Join(" ", rest[2..]));

            if (rest[1].Equals("resign", StringComparison.OrdinalIgnoreCase) && rest.Length == 2 && cli.Hub.NetworkOperator.Holder is String self)
                return ChangeShareholders(roamingNetworkId, "dismiss", self);

            if (rest[1].Equals("rekey", StringComparison.OrdinalIgnoreCase) && rest.Length > 2)
                return ChangeShareholders(roamingNetworkId, "rekey", String.Join(" ", rest[2..]));

            if (rest[1].Equals("restate", StringComparison.OrdinalIgnoreCase) && rest.Length == 2)
                return ChangeShareholders(roamingNetworkId, "restate", "");

            if (rest[1].Equals("pending", StringComparison.OrdinalIgnoreCase) && rest.Length == 2)
                return Pending(roamingNetworkId);

            if ((rest[1].Equals("approve", StringComparison.OrdinalIgnoreCase) || rest[1].Equals("refuse", StringComparison.OrdinalIgnoreCase)) && rest.Length == 3)
                return Decide(roamingNetworkId, rest[2], rest[1].Equals("approve", StringComparison.OrdinalIgnoreCase));

            return Task.FromResult<String[]>([ $"Usage: {Help()}" ]);

        }

        #endregion

        #region MayBeKept(Arguments)

        /// <summary>
        /// Not where the line sets a token: a history file is read by whoever reads the accounts' directory, and a token in
        /// it would be one more place it is kept in.
        /// </summary>
        public override Boolean MayBeKept(String[] Arguments)

            => !(Arguments.Length > 1 && Arguments[1].Equals("token", StringComparison.OrdinalIgnoreCase));

        #endregion

        #region Help()

        public override String Help()

            => $"{CommandName} [add <id> [<name>] | follow <trust anchor> [at <url>] | unfollow <id> | pushes | token <url> <token> | untoken <url> | <id> [sign [<commit>] | shareholders | join [at <url>] | admit <holder> | dismiss <holder> | resign | rekey <holder> | restate | pending | approve <change set> | refuse <change set> | add chargingStationOperator|eMobilityProvider|gridOperator|parkingOperator|" +
                "chargingStationManufacturer|energyMeterManufacturer|transparencySoftwareManufacturer|conformityAssessmentBody|calibrationLaboratory <id> " +
                "signingKey <key> identityKey <key> [signingKey <key> | identityKey <key> ...] [homepage <url>] [<name>] | accreditations <laboratory> | " +
                "accredit <laboratory> <accreditation body> <number> <item types> <valid from> <valid until> [scopeURL <url>] [scope <text>] | unaccredit <laboratory> <accreditation body> <number> [end]]] - the roaming networks of the points of interest, " +
                "a new one operated by this hub, one of another server followed by its trust anchor or followed no longer, whose pushed commits they take and " +
                "the servers this hub shows a token at, the token of its peer at another hub shown there from now on or no longer, one of them, a commit of one followed signed as a holder of the keys of its operator, who holds those keys, asking to hold them as well, admitting who asked, dismissing a holder or resigning, agreeing to a holder replacing its identity key, stating its keys anew together, the change sets waiting for signatures and one of them approved or refused, a new party of one, and the accreditations of a calibration laboratory of one, listed, one stated, removed or ended";

        #endregion


        #region (private) Listed()

        private String[] Listed()
        {

            var lines = new List<String>();

            foreach (var network in cli.Hub.POI.RoamingNetworks.OrderBy(network => network.Id.ToString(), StringComparer.OrdinalIgnoreCase))
            {

                var revision = cli.Hub.POI.TryGetRoamingNetworkHistory(network.Id, out var history)
                                   ? $"revision {history.Head.Commit.Revision}"
                                   : "no history";

                var operators = network.ChargingStationOperators.Count();
                var pools     = network.ChargingStationOperators.Sum(chargingStationOperator => chargingStationOperator.ChargingPools.Count());

                lines.Add($"{network.Id}  {revision}  {network.Name.FirstText()}".TrimEnd() +
                          $"  ({OperatedBy(network)}, {operators} charging station operator(s), {pools} charging pool(s))");

                // What waits there for somebody here, as the hub found it when it looked last.
                foreach (var waiting in cli.Hub.WaitingHereOf(network.Id))
                    lines.Add($"  waits for somebody here: {waiting}");

                // Whether its store keeps growing, as its compaction waits for witnesses; a copy of one followed as well.
                if (cli.Hub.WaitingForWitnessesOf(network.Id) is CompactionWitnessWait wait)
                    lines.Add($"  waits for witnesses: {wait.Text}");

                // Whose pushed commits it takes, where several make it; naming peers, for those who may read them.
                if (cli.Hub.CommitPushesOf(network.Id) is { } pushes && (pushes.Takes || pushes.From.Count > 0) && MayReadPeers())
                    lines.Add($"  pushed commits: it {pushes.Text}");

            }

            // The ones of other servers, with those that have no copy here yet.
            foreach (var followed in cli.Hub.FollowedRoamingNetworks)
                lines.Add($"{followed.Id}  followed at {followed.URL}, {(followed.IsConnected ? "connected" : "not connected")}" +
                          (followed.History is null     ? ", no copy here yet"  : "") +
                          (followed.Error is String why ? $": {why}"            : ""));

            return lines.Count > 0
                       ? [ .. lines ]
                       : [ $"This hub serves no roaming network yet: '{CommandName} add <id> [<name>]' makes one, operated by this hub, '{cli.Hub.NetworkOperator.Id}'." ];

        }

        #endregion

        #region (private) Shareholders(RoamingNetworkId) / Join(RoamingNetworkId, URL) / ChangeShareholders(RoamingNetworkId, What, Holder)

        private String[] Shareholders(RoamingNetwork_Id RoamingNetworkId)
        {

            if (!cli.Hub.POI.TryGetRoamingNetworkHistory(RoamingNetworkId, out var history) ||
                history.Head.RoamingNetwork.Operator is not RoamingNetworkOperator networkOperator)
            {
                return [ $"This hub serves no roaming network '{RoamingNetworkId}'." ];
            }

            var holders  = POIPartyKeys.Holders(networkOperator.IdentityKeys).Order(StringComparer.Ordinal).ToArray();
            var lines    = new List<String> {
                               $"The keys of the operator '{networkOperator.Id}' of the roaming network '{RoamingNetworkId}' are held by {holders.Length}, {networkOperator.MinConsensus} of them deciding:"
                           };

            foreach (var holder in holders)
                lines.Add($"  {(holder.Length > 0 ? holder : "(unnamed)")}{(holder == cli.Hub.NetworkOperator.Holder && cli.Hub.NetworkOperator.SigningKeyIdIn(history.Head.RoamingNetwork) is not null ? ", this hub" : "")}  " +
                          $"identity key(s) {String.Join(", ", networkOperator.IdentityKeys.Where(key => key.HolderOrUnnamed == holder).Select(key => key.Id[..16] + "…"))}, " +
                          $"signing key(s) {String.Join(", ", networkOperator.SigningKeys.Where(key => key.HolderOrUnnamed == holder).Select(key => key.Id[..16] + "…"))}");

            foreach (var change in cli.Hub.ShareholdersOf(RoamingNetworkId)?["changes"]?.OfType<JObject>() ?? [])
                lines.Add($"  waiting: {change["kind"]} '{change["holder"]}', its key statement signed by {change["keyStatement"]?["signatures"]?.Count() ?? 0}" +
                          (change["changeSet"] is JToken changeSet ? $", change set {changeSet}" : ", no change set yet"));

            if (cli.Hub.IsFollowed(RoamingNetworkId) && !cli.Hub.IsMadeBySeveral(RoamingNetworkId))
                lines.Add("  what waits is told where it is followed.");

            return [ .. lines ];

        }

        private async Task<String[]> Join(RoamingNetwork_Id  RoamingNetworkId,
                                          String?            URLText)
        {

            if (!cli.MayDo(Permission.Edit(HubAccess.POI), $"{CommandName} {RoamingNetworkId} join", out var refused))
                return [ refused ];

            URL? url = null;

            if (URLText is not null)
            {

                if (!URL.TryParse(URLText, out var parsed))
                    return [ $"'{URLText}' is no URL. Usage: {Help()}" ];

                url = parsed;

            }

            var result = await cli.Hub.JoinRoamingNetworkOperator(RoamingNetworkId, url);

            if (result.Success)
                cli.Hub.Log.Notice($"{cli.Caller.Asker} had this hub ask to hold, or sign for holding, the keys of the operator of the roaming network '{RoamingNetworkId}'.",
                                   cli.Caller.Tags("poi", "shareholders", "security"));

            return [ result.Message ];

        }

        private async Task<String[]> ChangeShareholders(RoamingNetwork_Id  RoamingNetworkId,
                                                        String             What,
                                                        String             Holder)
        {

            if (!cli.MayDo(Permission.Edit(HubAccess.POI), $"{CommandName} {RoamingNetworkId} {What}", out var refused))
                return [ refused ];

            var result = What switch {
                             "admit"    => await cli.Hub.AdmitShareholder   (RoamingNetworkId, Holder.Trim()),
                             "dismiss"  => await cli.Hub.DismissShareholder (RoamingNetworkId, Holder.Trim()),
                             "rekey"    => await cli.Hub.RekeyShareholder   (RoamingNetworkId, Holder.Trim()),
                             _          => await cli.Hub.RestateOperatorKeys(RoamingNetworkId)
                         };

            if (result.Success)
                cli.Hub.Log.Notice(What switch {
                                       "restate"  => $"{cli.Caller.Asker} had this hub sign for stating the keys of the operator of the roaming network '{RoamingNetworkId}' anew.",
                                       "rekey"    => $"{cli.Caller.Asker} had this hub sign for '{Holder.Trim()}' replacing its identity key as a holder of the keys of the operator of the roaming network '{RoamingNetworkId}'.",
                                       _          => $"{cli.Caller.Asker} had this hub sign for {(What == "admit" ? "admitting" : "dismissing")} '{Holder.Trim()}' as a holder of the keys of the operator of the roaming network '{RoamingNetworkId}'."
                                   },
                                   cli.Caller.Tags("poi", "shareholders", "security"));

            return [ result.Message ];

        }

        /// <summary>
        /// roamingNetworks &lt;id&gt; pending: the change sets waiting for signatures, each with what it changes and what it
        /// waits for, so that whoever approves one has seen it.
        /// </summary>
        private async Task<String[]> Pending(RoamingNetwork_Id RoamingNetworkId)
        {

            if (await cli.Hub.PendingChangeSetsOf(RoamingNetworkId) is not JArray pending)
                return [ $"This hub serves no roaming network '{RoamingNetworkId}', or where it is followed could not be asked." ];

            if (pending.Count == 0)
                return [ $"No change set of the roaming network '{RoamingNetworkId}' waits for signatures." ];

            var lines = new List<String>();

            foreach (var waiting in pending.OfType<JObject>())
            {

                var changeSet = waiting["changeSet"] as JObject;

                lines.Add($"{changeSet?["@id"]}  {(changeSet?["description"] as JObject)?.Properties().FirstOrDefault()?.Value}".TrimEnd() +
                          $"  signed by {changeSet?["signatures"]?.Count() ?? 0}");

                foreach (var change in changeSet?["changes"]?.OfType<JObject>() ?? [])
                    lines.Add($"  {change["kind"]} {change["entityType"]} '{change["entityId"]}'{(change["propertyName"] is JToken property ? $" ({property})" : "")}");

                foreach (var missing in waiting["missing"]?.Values<String>() ?? [])
                    lines.Add($"  waits: {missing}");

            }

            lines.Add($"'{CommandName} {RoamingNetworkId} approve <change set>' signs one as a holder of the keys of its operator, 'refuse <change set>' withdraws it.");

            return [ .. lines ];

        }

        private async Task<String[]> Decide(RoamingNetwork_Id  RoamingNetworkId,
                                            String             ChangeSetId,
                                            Boolean            Approve)
        {

            if (!cli.MayDo(Permission.Edit(HubAccess.POI), $"{CommandName} {RoamingNetworkId} {(Approve ? "approve" : "refuse")}", out var refused))
                return [ refused ];

            if (!ChangeSet_Id.TryParse(ChangeSetId, out var changeSetId))
                return [ $"'{ChangeSetId}' is no identification of a change set. Usage: {Help()}" ];

            var result = Approve
                             ? await cli.Hub.ApprovePendingChangeSet(RoamingNetworkId, changeSetId)
                             : await cli.Hub.RefusePendingChangeSet (RoamingNetworkId, changeSetId);

            if (result.Success)
                cli.Hub.Log.Notice($"{cli.Caller.Asker} had this hub {(Approve ? "sign" : "withdraw")} the change set '{changeSetId}' of the roaming network '{RoamingNetworkId}'.",
                                   cli.Caller.Tags("poi", "shareholders", "security"));

            return [ result.Message ];

        }

        #endregion

        #region (private) Sign(RoamingNetworkId, CommitId)

        private async Task<String[]> Sign(RoamingNetwork_Id  RoamingNetworkId,
                                          String?            CommitId)
        {

            if (!cli.MayDo(Permission.Edit(HubAccess.POI), $"{CommandName} {RoamingNetworkId} sign", out var refused))
                return [ refused ];

            RoamingNetworkCommit_Id? commitId = null;

            if (CommitId is not null)
            {

                if (!RoamingNetworkCommit_Id.TryParse(CommitId, out var parsed))
                    return [ $"'{CommitId}' is no identification of a commit. Usage: {Help()}" ];

                commitId = parsed;

            }

            var result = await cli.Hub.SignCommitAsHolder(RoamingNetworkId, commitId);

            if (result.Status == RoamingNetworkCommitSigningStatus.Signed)
                cli.Hub.Log.Notice($"{cli.Caller.Asker} had the commit '{result.Commit?.Id}' of the roaming network '{RoamingNetworkId}' signed.",
                                   cli.Caller.Tags("poi", "follow", "security"));

            return [ result.Message ];

        }

        #endregion

        #region (private) Follow(Arguments) / Unfollow(Id)

        /// <summary>
        /// roamingNetworks follow &lt;trust anchor&gt; [at &lt;url&gt;]: the trust anchor as its URL, or as the text of its QR
        /// code, which may have spaces in it.
        /// </summary>
        private async Task<String[]> Follow(String[] Arguments)
        {

            if (!cli.MayDo(Permission.Edit(HubAccess.POI), $"{CommandName} follow", out var refused))
                return [ refused ];

            URL? url = null;

            if (Arguments.Length > 2 && Arguments[^2].Equals("at", StringComparison.OrdinalIgnoreCase))
            {

                if (!URL.TryParse(Arguments[^1], out var parsed))
                    return [ $"'{Arguments[^1]}' is no URL. Usage: {Help()}" ];

                url        = parsed;
                Arguments  = Arguments[..^2];

            }

            var result = await cli.Hub.FollowRoamingNetwork(String.Join(" ", Arguments), url);

            if (result.Success)
                cli.Hub.Log.Notice($"{cli.Caller.Asker} had the roaming network '{result.RoamingNetworkId}' followed.",
                                   cli.Caller.Tags("poi", "follow", "security"));

            return [ result.Message ];

        }

        private async Task<String[]> Unfollow(String Id)
        {

            if (!cli.MayDo(Permission.Edit(HubAccess.POI), $"{CommandName} unfollow", out var refused))
                return [ refused ];

            if (!RoamingNetwork_Id.TryParse(Id, out var roamingNetworkId))
                return [ $"Usage: {Help()}" ];

            var result = await cli.Hub.UnfollowRoamingNetwork(roamingNetworkId);

            if (result.Success)
                cli.Hub.Log.Notice($"{cli.Caller.Asker} had the roaming network '{roamingNetworkId}' followed no longer.",
                                   cli.Caller.Tags("poi", "follow", "security"));

            return [ result.Message ];

        }

        #endregion

        #region (private) Pushes() / SetToken(URL, Token) / MayReadPeers()

        private String[] Pushes()
        {

            if (!cli.MayDo(Permission.Read(HubAccess.Peers), $"{CommandName} pushes", out var refused))
                return [ refused ];

            var lines = cli.Hub.CommitPushes.
                            OrderBy(network => network.Key.ToString(), StringComparer.OrdinalIgnoreCase).
                            Select (network => $"{network.Key}  {network.Value.Text}").
                            ToList();

            if (lines.Count == 0)
                lines.Add("No roaming network here takes pushed commits: none is made by several, this hub among them, and the configuration names no peers for one.");

            var servers = cli.Hub.PushTokenServers;
            var tokensRefused = cli.Hub.RefusedPushTokens;

            lines.Add(servers.Count > 0
                          ? $"This hub shows a token at {String.Join(", ", servers)}."
                          : $"This hub shows a token at no other hub: '{CommandName} token <url> <token>' sets the one of its peer there.");

            foreach (var (server, since) in tokensRefused.OrderBy(token => token.Key, StringComparer.OrdinalIgnoreCase))
                lines.Add($"  The token set for {server} is refused there since {since:u}: connected to without it, shown again after " +
                          $"{cli.Hub.PushTokenRetryAfter.TotalMinutes:0.#} minutes or when it is set again.");

            return [ .. lines ];

        }

        private async Task<String[]> SetToken(String   URL,
                                              String?  Token)
        {

            if (!cli.MayDo(Permission.Edit(HubAccess.POI), $"{CommandName} {(Token is null ? "untoken" : "token")}", out var refused))
                return [ refused ];

            var result = await cli.Hub.SetPushToken(URL, Token);

            if (result.Success)
                cli.Hub.Log.Notice($"{cli.Caller.Asker}: {result.Message}", cli.Caller.Tags("poi", "push", "security"));

            return [ result.Message ];

        }

        private Boolean MayReadPeers()

            => cli.Caller.Account is not { } account ||
               cli.Hub.IsAllowed(account, [ Permission.Read(HubAccess.Peers) ]);

        #endregion

        #region (private) Shown(RoamingNetworkId)

        private String[] Shown(RoamingNetwork_Id RoamingNetworkId)
        {

            if (!cli.Hub.POI.TryGetRoamingNetworkHistory(RoamingNetworkId, out var history))
                return [ $"This hub serves no roaming network '{RoamingNetworkId}'." ];

            var network  = history.Head.RoamingNetwork;
            var signedBy = RoamingHub.OperatorSignersOf(history.Head.Commit, network);
            var lines    = new List<String> {
                               $"{network.Id}  revision {history.Head.Commit.Revision}, commit {history.Head.Commit.Id}  {network.Name.FirstText()}".TrimEnd(),
                               $"  {OperatedBy(network)}",
                               $"  its head is signed by {(signedBy.Count > 0 ? String.Join(", ", signedBy) : "nobody")} as its operator; {network.Operator?.MinConsensus ?? 1} of " +
                               $"{(network.Operator is not null ? POIPartyKeys.Holders(network.Operator.IdentityKeys).Count : 0)} holder(s) of its keys decide"
                           };

            if (cli.Hub.FollowedRoamingNetworks.FirstOrDefault(followed => followed.Id == RoamingNetworkId) is FollowedRoamingNetwork followedAt)
                lines.Add($"  followed at {followedAt.URL}, {(followedAt.IsConnected ? "connected" : "not connected")}" +
                          (cli.Hub.NetworkOperator.SigningKeyIdIn(network) is not null
                               ? $"; this hub holds keys of its operator: '{CommandName} {network.Id} sign' signs its head"
                               : "; this hub holds no key of its operator"));

            foreach (var (partyId, party) in network.Parties)
                lines.Add($"  {partyId.EntityType} {partyId.EntityId}  " +
                          (party.SigningKeys.IsDefaultOrEmpty
                               ? "without keys: its roaming network operator signs for it"
                               : $"signing key(s) {String.Join(", ", party.SigningKeys.Select(key => key.Id[..16] + "…"))}, " +
                                 $"identity key(s) {String.Join(", ", party.IdentityKeys.Select(key => key.Id[..16] + "…"))}"));

            lines.Add($"{cli.Hub.WebInterfaceURL.ToString().TrimEnd('/')}/{RoamingHub.POIPathSegment}/RNs/{network.Id}");

            return [ .. lines ];

        }

        #endregion

        #region (private) Add(Words)

        private String[] Add(String[] Words)
        {

            if (!cli.MayDo(Permission.Edit(HubAccess.POI), $"{CommandName} add", out var refused))
                return [ refused ];

            if (Words.Length == 0)
                return [ $"Usage: {Help()}" ];

            var name = String.Join(" ", Words[1..]).Trim();
            var json = new JObject(new JProperty("@id", Words[0]));

            if (name.Length > 0)
                json["name"] = new JObject(new JProperty("en", name));

            var result = cli.Hub.CreateRoamingNetwork(json);

            if (!result.Success || result.History is null)
                return [ $"No roaming network was made: {result.Message}" ];

            var network = result.History.Head.RoamingNetwork;

            cli.Hub.Log.Notice(
                $"{cli.Caller.Asker} made the roaming network '{network.Id}', operated by this hub, '{cli.Hub.NetworkOperator.Id}'.",
                cli.Caller.Tags("poi", "security")
            );

            return [
                result.Message,
                $"Next: '{CommandName} {network.Id} add chargingStationOperator <id> signingKey <key> identityKey <key> [<name>]'.",
                $"{cli.Hub.WebInterfaceURL.ToString().TrimEnd('/')}/{RoamingHub.POIPathSegment}/RNs/{network.Id}"
            ];

        }

        #endregion

        #region (private) AddParty(RoamingNetworkId, Words)

        private String[] AddParty(RoamingNetwork_Id  RoamingNetworkId,
                                  String[]           Words)
        {

            if (!cli.MayDo(Permission.Edit(HubAccess.POI), $"{CommandName} {RoamingNetworkId} add", out var refused))
                return [ refused ];

            if (Words.Length < 2)
                return [ $"Usage: {Help()}" ];

            // Its entity type, in the spelling of a JSON property: chargingStationOperator, or chargingStationManufacturer.
            var entityType      = RoamingHub.PartyTypes.Values.FirstOrDefault(type => PartyWord(type).Equals(Words[0], StringComparison.OrdinalIgnoreCase));

            if (entityType is null)
                return [ $"A party is one of {String.Join(", ", RoamingHub.PartyTypes.Values.Select(PartyWord))}, not '{Words[0]}'." ];

            var withHomepage    = entityType is nameof(ChargingStationManufacturer) or nameof(EnergyMeterManufacturer) or nameof(CalibrationLaboratory);

            var signingKeys     = new JArray();
            var identityKeys    = new JArray();
            String? homepage    = null;
            var index           = 2;

            // The keys, each after the word that says which kind it is, and the homepage of a manufacturer or a laboratory;
            // the words after them are the name.
            while (index + 1 < Words.Length)
            {

                if      (Words[index].Equals("signingKey",  StringComparison.OrdinalIgnoreCase))
                    signingKeys. Add(Words[index + 1]);

                else if (Words[index].Equals("identityKey", StringComparison.OrdinalIgnoreCase))
                    identityKeys.Add(Words[index + 1]);

                else if (Words[index].Equals("homepage",    StringComparison.OrdinalIgnoreCase) && withHomepage)
                    homepage = Words[index + 1];

                else
                    break;

                index += 2;

            }

            var name = String.Join(" ", Words[index..]).Trim();
            var json = new JObject(new JProperty("@id", Words[1]));

            // A party comes with its keys; a grid operator or a conformity assessment body not taking part may come without.
            var keysOptional = entityType is nameof(GridOperator) or nameof(ConformityAssessmentBody);

            if (signingKeys. Count > 0 || !keysOptional)
                json[POIPartyKeys.SigningKeysProperty]   = signingKeys;

            if (identityKeys.Count > 0 || !keysOptional)
                json[POIPartyKeys.IdentityKeysProperty]  = identityKeys;

            if (name.Length > 0)
                json["name"] = new JObject(new JProperty("en", name));

            if (homepage is not null)
                json["homepage"] = homepage;

            var result = cli.Hub.AddParty(RoamingNetworkId, entityType, json);

            // Waiting for the signatures of its identity keys, as the proof that it holds them.
            if (result.Status == RoamingNetworkPartyStatus.Pending)
            {

                cli.Hub.Log.Notice(
                    $"{cli.Caller.Asker} asked to add the {entityType} '{Words[1]}' to the roaming network '{RoamingNetworkId}', signed by this hub, '{cli.Hub.NetworkOperator.Id}': " +
                    $"the change set '{result.ChangeSet?.Id}' waits for the signatures of its identity keys.",
                    cli.Caller.Tags("poi", "security")
                );

                return [ result.Message, .. result.Missing ?? [] ];

            }

            if (!result.Success)
                return [ $"Nothing was added: {result.Message}" ];

            cli.Hub.Log.Notice(
                $"{cli.Caller.Asker} added the {entityType} '{Words[1]}' to the roaming network '{RoamingNetworkId}', signed by this hub, '{cli.Hub.NetworkOperator.Id}'.",
                cli.Caller.Tags("poi", "security")
            );

            return [ result.Message ];

        }

        #endregion

        #region (private) Accreditations(RoamingNetworkId, LaboratoryId)

        private String[] Accreditations(RoamingNetwork_Id  RoamingNetworkId,
                                        String             LaboratoryId)
        {

            if (!TryGetLaboratory(RoamingNetworkId, LaboratoryId, out var laboratory, out var notFound))
                return [ notFound ];

            if (laboratory.Accreditations.IsDefaultOrEmpty)
                return [ $"The calibration laboratory '{laboratory.Id}' has no accreditations: '{CommandName} {RoamingNetworkId} accredit {laboratory.Id} <accreditation body> <number> <item types> <valid from> <valid until>' states one." ];

            var now = cli.Hub.TimeProvider.GetUtcNow();

            return [
                $"The calibration laboratory '{laboratory.Id}' is accredited:",
                .. laboratory.Accreditations.Select(accreditation =>
                       $"  {accreditation.AccreditationBody} {accreditation.Number}  {accreditation.Standard}  {String.Join(",", accreditation.ItemTypes)}  " +
                       $"{accreditation.ValidFrom.ToISO8601()} to {accreditation.ValidUntil.ToISO8601()}  " +
                       (now < accreditation.ValidFrom ? "not valid yet" : now > accreditation.ValidUntil ? "ended" : "valid") +
                       (accreditation.Scope is not null && accreditation.Scope.IsNotNullOrEmpty() ? $"  {accreditation.Scope.FirstText()}" : "") +
                       (accreditation.ScopeURL.HasValue ? $"  {accreditation.ScopeURL.Value}" : ""))
            ];

        }

        #endregion

        #region (private) Accredit(RoamingNetworkId, Words)

        /// <summary>
        /// Words: the laboratory, the accreditation body, the number, the item types, valid from, valid until, and
        /// optionally scopeURL &lt;url&gt; and scope &lt;text&gt;, the text the words after it.
        /// </summary>
        private String[] Accredit(RoamingNetwork_Id  RoamingNetworkId,
                                  String[]           Words)
        {

            if (!cli.MayDo(Permission.Edit(HubAccess.POI), $"{CommandName} {RoamingNetworkId} accredit", out var refused))
                return [ refused ];

            if (!TryGetLaboratory(RoamingNetworkId, Words[0], out var laboratory, out var notFound))
                return [ notFound ];

            if (!TryTime(Words[4], false, out var validFrom))
                return [ $"The accreditation can not be valid from '{Words[4]}': an ISO 8601 time, or a date, is." ];

            if (!TryTime(Words[5], true,  out var validUntil))
                return [ $"The accreditation can not be valid until '{Words[5]}': an ISO 8601 time, or a date, is." ];

            var json = new JObject(
                           new JProperty("accreditationBody",  Words[1]),
                           new JProperty("number",             Words[2]),
                           new JProperty("standard",           "ISO/IEC 17025:2017"),
                           // In their ordinal order, as an accreditation writes them.
                           new JProperty("itemTypes",          new JArray(Words[3].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().Order(StringComparer.Ordinal))),
                           new JProperty("validFrom",          validFrom. ToISO8601()),
                           new JProperty("validUntil",         validUntil.ToISO8601())
                       );

            for (var index = 6; index < Words.Length; index++)
            {

                if (Words[index].Equals("scopeURL", StringComparison.OrdinalIgnoreCase) && index + 1 < Words.Length)
                    json["scopeURL"] = Words[++index];

                else if (Words[index].Equals("scope", StringComparison.OrdinalIgnoreCase) && index + 1 < Words.Length)
                {
                    json["scope"] = new JObject(new JProperty("en", String.Join(" ", Words[(index + 1)..])));
                    break;
                }

                else
                    return [ $"Usage: {Help()}" ];

            }

            if (!Accreditation.TryParse(json, out var accreditation, out var parseError))
                return [ $"Nothing was changed: {parseError}" ];

            var replaced = laboratory.Accreditations.Any(held => held.SameAs(accreditation));

            return Changed(RoamingNetworkId,
                           laboratory,
                           [ .. laboratory.Accreditations.Where(held => !held.SameAs(accreditation)).Select(held => held.ToJSON()), accreditation.ToJSON() ],
                           $"{(replaced ? "replaced" : "stated")} the accreditation '{accreditation.Number}' of '{accreditation.AccreditationBody}'");

        }

        #endregion

        #region (private) Unaccredit(RoamingNetworkId, LaboratoryId, AccreditationBody, Number, End)

        private String[] Unaccredit(RoamingNetwork_Id  RoamingNetworkId,
                                    String             LaboratoryId,
                                    String             AccreditationBody,
                                    String             Number,
                                    Boolean            End)
        {

            if (!cli.MayDo(Permission.Edit(HubAccess.POI), $"{CommandName} {RoamingNetworkId} unaccredit", out var refused))
                return [ refused ];

            if (!TryGetLaboratory(RoamingNetworkId, LaboratoryId, out var laboratory, out var notFound))
                return [ notFound ];

            // Compared without case, as the roaming network compares them (SPECIFICATION.md of WWCP POI, 2 and 4.1).
            var held = laboratory.Accreditations.FirstOrDefault(accreditation => String.Equals(accreditation.AccreditationBody, AccreditationBody, StringComparison.OrdinalIgnoreCase) &&
                                                                                 String.Equals(accreditation.Number,            Number,            StringComparison.OrdinalIgnoreCase));

            if (held is null)
                return [ $"The calibration laboratory '{laboratory.Id}' has no accreditation '{Number}' of '{AccreditationBody}'." ];

            if (!End)
                return Changed(RoamingNetworkId,
                               laboratory,
                               [ .. laboratory.Accreditations.Where(accreditation => accreditation != held).Select(accreditation => accreditation.ToJSON()) ],
                               $"removed the accreditation '{held.Number}' of '{held.AccreditationBody}'");

            var now = cli.Hub.TimeProvider.GetUtcNow();

            if (held.ValidUntil <= now)
                return [ $"The accreditation '{held.Number}' of '{held.AccreditationBody}' ended at {held.ValidUntil.ToISO8601()} already." ];

            if (held.ValidFrom > now)
                return [ $"The accreditation '{held.Number}' of '{held.AccreditationBody}' is not valid yet, so it can not end now: " +
                         $"'{CommandName} {RoamingNetworkId} unaccredit {laboratory.Id} {held.AccreditationBody} {held.Number}' removes it." ];

            var ended = held.ToJSON();
            ended["validUntil"] = now.ToISO8601();

            return Changed(RoamingNetworkId,
                           laboratory,
                           [ .. laboratory.Accreditations.Select(accreditation => accreditation == held ? ended : accreditation.ToJSON()) ],
                           $"ended the accreditation '{held.Number}' of '{held.AccreditationBody}'");

        }

        #endregion

        #region (private) TryGetLaboratory(RoamingNetworkId, LaboratoryId, out Laboratory, out NotFound) / TryTime(Text, End, out Time) / Changed(...)

        private Boolean TryGetLaboratory(RoamingNetwork_Id                                RoamingNetworkId,
                                         String                                           LaboratoryId,
                                         [NotNullWhen(true)]  out CalibrationLaboratory?  Laboratory,
                                         [NotNullWhen(false)] out String?                 NotFound)
        {

            Laboratory = null;
            NotFound   = null;

            if (!cli.Hub.POI.TryGetRoamingNetworkHistory(RoamingNetworkId, out var history))
                NotFound = $"This hub serves no roaming network '{RoamingNetworkId}'.";

            else if (!CalibrationLaboratory_Id.TryParse(LaboratoryId, out var laboratoryId) ||
                     !history.Head.RoamingNetwork.TryGetCalibrationLaboratoryById(laboratoryId, out Laboratory))
                NotFound = $"The roaming network '{RoamingNetworkId}' has no calibration laboratory '{LaboratoryId}'.";

            return NotFound is null && Laboratory is not null;

        }

        /// <summary>
        /// An ISO 8601 time, or a date alone: from its beginning, or until its end, in UTC.
        /// </summary>
        private static Boolean TryTime(String              Text,
                                       Boolean             End,
                                       out DateTimeOffset  Time)
        {

            if (DateOnly.TryParseExact(Text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date))
            {
                Time = new DateTimeOffset(date.ToDateTime(End ? new TimeOnly(23, 59, 59, 999) : TimeOnly.MinValue), TimeSpan.Zero);
                return true;
            }

            return DateTimeOffset.TryParse(Text,
                                           System.Globalization.CultureInfo.InvariantCulture,
                                           System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                                           out Time) &&
                   Text.Contains('T');

        }

        /// <summary>
        /// The given accreditations of the given laboratory stated by this hub as the roaming network operator, and what
        /// became of them.
        /// </summary>
        private String[] Changed(RoamingNetwork_Id      RoamingNetworkId,
                                 CalibrationLaboratory  Laboratory,
                                 JObject[]              Accreditations,
                                 String                 What)
        {

            var result = cli.Hub.SetAccreditations(RoamingNetworkId, Laboratory.Id.ToString(), new JArray(Accreditations));

            // Waiting for the other holders of the keys of the roaming network operator.
            if (result.Status == RoamingNetworkPartyStatus.Pending)
            {

                cli.Hub.Log.Notice(
                    $"{cli.Caller.Asker} {What} of the calibration laboratory '{Laboratory.Id}' of the roaming network '{RoamingNetworkId}', signed by this hub, '{cli.Hub.NetworkOperator.Id}': " +
                    $"the change set '{result.ChangeSet?.Id}' waits for the other holders of the keys of the roaming network operator.",
                    cli.Caller.Tags("poi", "security")
                );

                return [ result.Message, .. result.Missing ?? [] ];

            }

            if (!result.Success)
                return [ $"Nothing was changed: {result.Message}" ];

            cli.Hub.Log.Notice(
                $"{cli.Caller.Asker} {What} of the calibration laboratory '{Laboratory.Id}' of the roaming network '{RoamingNetworkId}', signed by this hub, '{cli.Hub.NetworkOperator.Id}'.",
                cli.Caller.Tags("poi", "security")
            );

            return [ result.Message ];

        }

        #endregion

        #region (private static) PartyWord(EntityType)

        /// <summary>
        /// The word a party of the given entity type is added by: its type, spelled as a JSON property is.
        /// </summary>
        private static String PartyWord(String EntityType)

            => Char.ToLowerInvariant(EntityType[0]) + EntityType[1..];

        #endregion

        #region (private) OperatedBy(Network)

        private String OperatedBy(RoamingNetwork Network)

            => Network.Operator is null
                   ? "no roaming network operator"
                   : $"operated by '{Network.Operator.Id}'" + (cli.Hub.NetworkOperator.Operates(Network) ? ", this hub" : "");

        #endregion

    }

}
