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

using System.Collections.Concurrent;
using System.Net.WebSockets;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Hermod.HTTP;

using cloud.charging.open.protocols.WWCP.POI;
using cloud.charging.open.RoamingHub.Configuration;

#endregion

namespace cloud.charging.open.RoamingHub
{

    /// <summary>
    /// Whose pushed commits a roaming network several make takes here, and the token this hub shows where it pushes its
    /// own (POI3-ISSUES.md, task "commit pushes between hubs", part 2, step 2).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Where several hold the keys of the operator of a roaming network, their hubs push the commits they make or take to
    /// each other (SHAREHOLDERS.md, phase 7.1). Each pushed commit is checked as every commit, signed by the owners of
    /// what it changes or the merge of its parents, so a stranger can push nothing false - but it can push a conflicting
    /// branch, which became the head by its revision before WWCP POI chose the head by its quorum. So the "poi" section
    /// names, per roaming network, the peers of this hub whose pushes it takes - "pushesFrom": { "QA": [
    /// "DE-HBB_OTHER" ] } - each the hub of another holder, showing the token of its peer here as "Authorization:
    /// Bearer ...", or as a peer shows it over OCPI. A peer suspended, or no longer allowed in, pushes nothing from then
    /// on: it is asked at every push.
    /// </para>
    /// <para>
    /// A roaming network the section names no peers for takes the commits pushed by anybody, as before: Achim's choice
    /// for the transition (2026-12-14), said once per roaming network in the log, and wherever the pushes are shown.
    /// </para>
    /// <para>
    /// The token this hub shows at another hub - the token of the peer the other hub made for this one - is set with
    /// roamingNetworks token &lt;url&gt; &lt;token&gt;, per server, ~/poi at the other hub, and kept beside the copies
    /// in "pushTokens.json", which only the account this hub runs under may read; the configuration file holds nothing
    /// secret. It is shown at every connection to a copy at that server, over TLS or to this machine only, and the
    /// connections there are opened anew when it changes. Nobody reads it back: what is shown is the server it is set
    /// for.
    /// </para>
    /// <para>
    /// A token the other hub refuses - one it does not know, or of a peer it suspended - would cost the connection there
    /// altogether, as the other hub refuses every credential it does not know rather than take it for nobody's. So this
    /// hub connects there without it then, following on as anybody may, and says so once in its log and wherever the
    /// tokens are shown: what it pushes is taken there only where that hub takes the commits of anybody. It shows the
    /// token again after <see cref="PushTokenRetryAfter"/>, when it looks, and at once when the token is set again.
    /// </para>
    /// </remarks>
    public partial class RoamingHub
    {

        #region Data

        /// <summary>
        /// The file beside the copies keeping the tokens this hub shows at other hubs.
        /// </summary>
        public const String PushTokensFileName = "pushTokens.json";

        /// <summary>
        /// The longest token kept.
        /// </summary>
        public const Int32  MaxPushTokenLength = 1024;

        /// <summary>
        /// How long a refusal of the pushes of one sender for one roaming network is not said again.
        /// </summary>
        private static readonly TimeSpan  PushRefusalQuiet  = TimeSpan.FromMinutes(10);

        private readonly Lock                                           pushTokensLock        = new ();
        private          Dictionary<String, String>?                    pushTokens;
        private readonly ConcurrentDictionary<RoamingNetwork_Id, Byte>  anonymousPushesSaid   = new ();
        private readonly ConcurrentDictionary<String, DateTimeOffset>   pushRefusalsSaid      = new ();
        private readonly ConcurrentDictionary<String, Byte>             plainTokenRefusalSaid = new (StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<String, DateTimeOffset>   pushTokensRefused     = new (StringComparer.OrdinalIgnoreCase);

        #endregion

        #region Properties

        /// <summary>
        /// How long a token refused at another hub is left out there before it is shown again: ten minutes by default.
        /// </summary>
        public TimeSpan PushTokenRetryAfter { get; set; } = TimeSpan.FromMinutes(10);

        /// <summary>
        /// The servers whose hub refused the token set for them, with since when: connected to without it until it is
        /// shown again.
        /// </summary>
        public IReadOnlyDictionary<String, DateTimeOffset> RefusedPushTokens
            => new Dictionary<String, DateTimeOffset>(pushTokensRefused, StringComparer.OrdinalIgnoreCase);

        #endregion


        #region AuthorizePushedCommits(Request, Commits)

        /// <summary>
        /// Whether the sender of the given request may push the given commits: where several make their roaming network,
        /// this hub among them (SHAREHOLDERS.md, phase 7.1), and the sender is a peer the "poi" section names for it - or
        /// anybody, where it names none.
        /// </summary>
        private Boolean AuthorizePushedCommits(HTTPRequest                          Request,
                                               IReadOnlyList<RoamingNetworkCommit>  Commits)
        {

            if (Commits.Count == 0 ||
                Commits.Any(commit => commit.RoamingNetworkId != Commits[0].RoamingNetworkId) ||
                !IsMadeBySeveral(Commits[0].RoamingNetworkId))
            {
                return false;
            }

            var roamingNetworkId  = Commits[0].RoamingNetworkId;
            var named             = poiConfiguration.PushesFromOf(roamingNetworkId);
            var identified        = TryIdentifyPOIClient(Request, out var client, out var refusal);
            var who               = identified && client is not null
                                        ? client.Name
                                        : $"somebody at {ClientOf(Request)}";

            if (named.Count == 0)
            {

                if (anonymousPushesSaid.TryAdd(roamingNetworkId, 0))
                    Log.Warning($"The roaming network '{roamingNetworkId}' takes the commits {who} pushed, as it takes those of anybody: " +
                                $"'{POIConfiguration.SectionName}.{POIConfiguration.PushesFromName}' names no peers for it. Name there the peers " +
                                $"of the hubs of the other holders of the keys of its operator, so that nobody else may push to it. " +
                                $"Said once until this hub starts again.",
                                "poi", "push", "security");

                return true;

            }

            String? why = !identified
                              ? refusal
                              : client is null
                                    ? "it showed no token"
                                    : client.PeerId is not String peerId
                                          ? "it is no peer of this hub"
                                          : !named.Contains(peerId, StringComparer.Ordinal)
                                                ? $"the peer '{peerId}' is none of those named"
                                                : null;

            if (why is null)
                return true;

            var now = TimeProvider.GetUtcNow();
            var key = $"{roamingNetworkId}|{who}";

            if (!pushRefusalsSaid.TryGetValue(key, out var said) || now - said >= PushRefusalQuiet)
            {
                pushRefusalsSaid[key] = now;
                Log.Warning($"{who} was refused to push {Commits.Count} commit(s) to the roaming network '{roamingNetworkId}': {why}. " +
                            $"Its commits are taken from {String.Join(", ", named)} only, as '{POIConfiguration.SectionName}.{POIConfiguration.PushesFromName}' says.",
                            "poi", "push", "security");
            }

            return false;

        }

        #endregion

        #region CommitPushes / CommitPushesOf(RoamingNetworkId)

        /// <summary>
        /// Whose pushed commits the roaming networks here take: every one several make, this hub among them, and every one
        /// the "poi" section names peers for.
        /// </summary>
        public IReadOnlyDictionary<RoamingNetwork_Id, POICommitPushes> CommitPushes
        {
            get
            {

                var ids = new HashSet<RoamingNetwork_Id>(poiConfiguration.EffectivePushesFrom.Keys);

                foreach (var network in POI.RoamingNetworks)
                    if (IsMadeBySeveral(network.Id))
                        ids.Add(network.Id);

                var pushes = new Dictionary<RoamingNetwork_Id, POICommitPushes>();

                foreach (var id in ids)
                    pushes[id] = CommitPushesOf(id);

                return pushes;

            }
        }

        /// <summary>
        /// Whose pushed commits the given roaming network takes.
        /// </summary>
        public POICommitPushes CommitPushesOf(RoamingNetwork_Id RoamingNetworkId)
        {

            var named = poiConfiguration.PushesFromOf(RoamingNetworkId);

            return new POICommitPushes(RoamingNetworkId,
                                       IsMadeBySeveral(RoamingNetworkId),
                                       named,
                                       [ .. named.Where(peer => FindPeer(peer) is null) ]);

        }

        #endregion


        #region PushTokenServers / SetPushToken(URL, Token)

        /// <summary>
        /// The servers this hub shows a token at, ~/poi at the other hubs; never the tokens.
        /// </summary>
        public IReadOnlyList<String> PushTokenServers
        {
            get
            {
                lock (pushTokensLock)
                    return [ .. PushTokens().Keys.Order(StringComparer.OrdinalIgnoreCase) ];
            }
        }

        /// <summary>
        /// Show the given token at the given server from now on - its POI API, ~/poi, or a roaming network there,
        /// ~/poi/RNs/{RN_Id} - or none, where it is null; and open the connections there anew.
        /// </summary>
        public async Task<(Boolean Success, String Message)> SetPushToken(String   URL,
                                                                          String?  Token)
        {

            // Not said back: a token pasted into the wrong field would be said with it.
            if (!TryServerOf(URL, out var server))
                return (false, "That is no URL of the POI API of another hub over http or https, e.g. \"https://hub-a.example/poi\", " +
                               "nor of a roaming network there, \"https://hub-a.example/poi/RNs/QA\".");

            if (Token is not null)
            {

                Token = Token.Trim();

                if (Token.Length == 0 || Token.Length > MaxPushTokenLength || Token.Any(c => c < 0x21 || c > 0x7E))
                    return (false, $"A token is up to {MaxPushTokenLength} printable characters without spaces, as the other hub made it for this one.");

            }

            lock (pushTokensLock)
            {

                var tokens  = PushTokens();
                var known   = tokens.TryGetValue(server, out var old);

                if (Token is null && !known)
                    return (true, $"This hub shows no token at '{server}'.");

                // The same again: shown at once, where it was refused there.
                if (Token is not null && known && old == Token && !pushTokensRefused.ContainsKey(server))
                    return (true, $"This hub shows that token at '{server}' already.");

                if (Token is null)
                    tokens.Remove(server);
                else
                    tokens[server] = Token;

                if (Token != old)
                    SavePushTokens(tokens);

            }

            pushTokensRefused.TryRemove(server, out _);

            await RenewPeersAt(server);

            var message = Token is null
                              ? $"This hub shows no token at '{server}' any more; its connections there were opened anew."
                              : $"This hub shows the token set at '{server}' from now on; its connections there were opened anew.";

            Log.Notice(message, "poi", "push", "security");

            return (true, message);

        }

        #endregion

        #region (private) PushTokenFor(At, WebSocketURL)

        /// <summary>
        /// The token this hub shows at the copy at the given URL, ~/RNs/{RN_Id}, connected to over the given WebSocket, with
        /// the server it is set for: none where none is set for its server, none while the hub there refuses it, and none
        /// over a connection without TLS to another machine, where everybody on the way would read it.
        /// </summary>
        private (String Server, String Token)? PushTokenFor(String  At,
                                                            Uri     WebSocketURL)
        {

            String? token  = null;
            String? server = null;

            lock (pushTokensLock)
                foreach (var (known, knownToken) in PushTokens())
                    if (At.TrimEnd('/').StartsWith(known + "/RNs/", StringComparison.OrdinalIgnoreCase))
                    {
                        server = known;
                        token  = knownToken;
                    }

            if (token is null || server is null || pushTokensRefused.ContainsKey(server))
                return null;

            if (WebSocketURL.Scheme != "wss" && !WebSocketURL.IsLoopback)
            {

                if (plainTokenRefusalSaid.TryAdd(At, 0))
                    Log.Warning($"The token set for '{At}' is not shown there: the connection is without TLS, and everybody on the way would read it. " +
                                $"Connect over https.", "poi", "push", "security");

                return null;

            }

            return (server, token);

        }

        #endregion

        #region (private) PushTokenRefused(Server, RoamingNetworkId, At, Exception) / RetryRefusedPushTokens()

        /// <summary>
        /// Whether the given failure of a connection is the hub there refusing the credentials shown: its upgrade request
        /// answered 401.
        /// </summary>
        private static Boolean RefusesCredentials(Exception? Exception)
        {

            for (var exception = Exception; exception is not null; exception = exception.InnerException)
                if (exception is WebSocketException webSocketException && webSocketException.Message.Contains("'401'", StringComparison.Ordinal))
                    return true;

            return false;

        }

        /// <summary>
        /// The hub at the given server refused the token set for it, connecting to the given copy there: connected to without
        /// it from now on, until it is shown again.
        /// </summary>
        private void PushTokenRefused(String             Server,
                                      RoamingNetwork_Id  RoamingNetworkId,
                                      String             At)
        {

            if (pushTokensRefused.TryAdd(Server, TimeProvider.GetUtcNow()))
                Log.Warning($"The token set for '{Server}' is refused there: the hub there knows it as the token of none of its peers allowed in. " +
                            $"The roaming network '{RoamingNetworkId}' is followed at '{At}' without it from now on, and what this hub pushes there is " +
                            $"taken only where that hub takes the commits of anybody. It is shown there again in {PushTokenRetryAfter.TotalMinutes:0.#} minutes, " +
                            $"or at once when it is set again: '{CommandLine.RoamingNetworksCommand.CommandName} token <url> <token>'.",
                            "poi", "push", "security");

        }

        /// <summary>
        /// Show the tokens refused long enough ago again: called when this hub looks.
        /// </summary>
        private async Task RetryRefusedPushTokens()
        {

            var now = TimeProvider.GetUtcNow();

            foreach (var (server, since) in pushTokensRefused.ToArray())
                if (now - since >= PushTokenRetryAfter && pushTokensRefused.TryRemove(server, out _))
                {

                    Log.Info($"The token set for '{server}', refused there since {since:u}, is shown there again.", "poi", "push");

                    try
                    {
                        await RenewPeersAt(server);
                    }
                    catch (Exception e)
                    {
                        Log.Exception(e, $"The connections to '{server}' could not be opened anew.", "poi", "push");
                    }

                }

        }

        #endregion

        #region (private) RenewPeersAt(Server) / RenewPeers(Which)

        /// <summary>
        /// Open the connections to the copies at the given server anew, so that they show the token set for it now.
        /// </summary>
        private Task RenewPeersAt(String Server)

            => RenewPeers((at, _) => at.TrimEnd('/').StartsWith(Server + "/RNs/", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Open the given connections to the copies at other servers anew.
        /// </summary>
        /// <param name="Which">Which of them, by where they lead, ~/RNs/{RN_Id}, and their peer.</param>
        private async Task RenewPeers(Func<String, RoamingNetworkPeer, Boolean> Which)
        {

            foreach (var network in FollowedRoamingNetworks)
            {

                var                  gone     = new List<RoamingNetworkPeer>();
                RoamingNetworkPeer?  started  = null;

                await network.KeepingPeers.WaitAsync();

                try
                {

                    if (network.Peer is RoamingNetworkPeer primary &&
                        Which(network.URL.ToString(), primary)     &&
                        TryGetHistoryWebSocketURL(network.URL, out var primaryURL))
                    {
                        started       = NewPeer(network, primaryURL, network.Copy ?? primary.History, network.Pushes, network.URL.ToString());
                        network.Peer  = started;
                        gone.Add(primary);
                    }

                    lock (network.Others)
                        foreach (var (text, peer) in network.Others.ToArray())
                            if (Which(text, peer))
                            {
                                network.Others.Remove(text);
                                gone.Add(peer);
                            }

                }
                finally
                {
                    network.KeepingPeers.Release();
                }

                foreach (var peer in gone)
                {
                    try
                    {
                        await peer.DisposeAsync();
                    }
                    catch (Exception e)
                    {
                        Log.Exception(e, $"A peer of the roaming network '{network.Id}' could not be stopped.", "poi", "follow");
                    }
                }

                if (started is not null)
                    StartSoon(started);

                // The copies of the other holders at that server, connected with again.
                if (gone.Count > 0)
                    await KeepPeersOf(network);

            }

        }

        #endregion

        #region (private) PushTokens() / SavePushTokens(Tokens) / (static) TryServerOf(URL, out Server)

        /// <summary>
        /// The tokens kept, read once; call with pushTokensLock held.
        /// </summary>
        private Dictionary<String, String> PushTokens()
        {

            if (pushTokens is not null)
                return pushTokens;

            pushTokens = new Dictionary<String, String>(StringComparer.OrdinalIgnoreCase);

            var file = Path.Combine(POIDirectory, PushTokensFileName);

            if (!File.Exists(file))
                return pushTokens;

            try
            {

                foreach (var entry in (JObject.Parse(File.ReadAllText(file))["tokens"] as JArray ?? []).OfType<JObject>())
                    if (entry.Value<String>("server") is String server && TryServerOf(server, out var normalized) &&
                        entry.Value<String>("token")  is String token  && token.Length > 0)
                    {
                        pushTokens[normalized] = token;
                    }

            }
            catch (Exception e)
            {
                Log.Error($"'{file}' could not be read, so this hub shows no token at other hubs until it is set again: {e.Message}", "poi", "push", "security");
            }

            return pushTokens;

        }

        /// <summary>
        /// Write the given tokens beside the copies, for nobody but the account this hub runs under; call with pushTokensLock held.
        /// </summary>
        private void SavePushTokens(Dictionary<String, String> Tokens)
        {

            Directory.CreateDirectory(POIDirectory);

            var file       = Path.Combine(POIDirectory, PushTokensFileName);
            var temporary  = file + ".tmp";

            File.WriteAllText(temporary, String.Empty);
            protocols.WWCP.Node.OwnerOnly.File(temporary, problem => Log.Warning(problem, "poi", "push", "security"));

            File.WriteAllText(temporary,
                              new JObject(new JProperty("tokens", new JArray(Tokens.OrderBy(token => token.Key, StringComparer.OrdinalIgnoreCase).
                                                                                    Select (token => new JObject(new JProperty("server", token.Key),
                                                                                                                 new JProperty("token",  token.Value))))))
                                  .ToString());

            File.Move(temporary, file, overwrite: true);

        }

        /// <summary>
        /// The POI API of the server of the given URL, ~/poi, without a trailing slash: the URL itself, or the part before
        /// "/RNs/" of a roaming network there.
        /// </summary>
        private static Boolean TryServerOf(String      URL,
                                           out String  Server)
        {

            Server = "";

            var text = URL.Trim().TrimEnd('/');

            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("http" or "https")               ||
                uri.Host.Length     == 0                            ||
                uri.UserInfo.Length > 0                             ||
                uri.Query.Length    > 0                             ||
                uri.Fragment.Length > 0)
            {
                return false;
            }

            var index = text.IndexOf("/RNs/", StringComparison.Ordinal);

            Server = index > 0 ? text[..index] : text;
            return true;

        }

        #endregion

    }


    /// <summary>
    /// Whose pushed commits a roaming network takes.
    /// </summary>
    /// <param name="RoamingNetworkId">The roaming network.</param>
    /// <param name="Takes">Whether it takes pushed commits at all: where several make it, this hub among them.</param>
    /// <param name="From">The peers whose pushed commits it takes, as the "poi" section names them; anybody's where it names none.</param>
    /// <param name="Unknown">Those of them this hub has no peer of.</param>
    public sealed record POICommitPushes(RoamingNetwork_Id      RoamingNetworkId,
                                         Boolean                Takes,
                                         IReadOnlyList<String>  From,
                                         IReadOnlyList<String>  Unknown)
    {

        /// <summary>
        /// Whether it takes the commits pushed by anybody.
        /// </summary>
        public Boolean FromAnybody
            => Takes && From.Count == 0;

        /// <summary>
        /// What it takes, in one sentence.
        /// </summary>
        public String Text

            => (Takes
                    ? From.Count == 0
                          ? $"takes the commits pushed by anybody: '{POIConfiguration.SectionName}.{POIConfiguration.PushesFromName}' names no peers for it"
                          : $"takes pushed commits from {String.Join(", ", From)} only"
                    : From.Count == 0
                          ? "takes no pushed commits, as nobody else makes it with this hub"
                          : $"takes no pushed commits, as nobody else makes it with this hub; once they do, from {String.Join(", ", From)} only") +
               (Unknown.Count > 0
                    ? $"; this hub has no peer {String.Join(", ", Unknown)}"
                    : "");

        /// <summary>
        /// As the JSON API shows it: {"takes", "from"?, "anybody", "unknown"?, "text"}.
        /// </summary>
        public JObject ToJSON()
        {

            var json = new JObject(new JProperty("takes", Takes));

            if (From.Count > 0)
                json.Add("from", new JArray(From));

            json.Add("anybody", FromAnybody);

            if (Unknown.Count > 0)
                json.Add("unknown", new JArray(Unknown));

            json.Add("text", Text);

            return json;

        }

    }

}
