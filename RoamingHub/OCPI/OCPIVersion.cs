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

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;

using cloud.charging.open.protocols.OCPI;
using cloud.charging.open.protocols.OCPI.Transport;
using cloud.charging.open.protocols.WWCP.NetworkingNode;

#endregion

namespace cloud.charging.open.RoamingHub.OCPI
{

    #region RemotePartySpec

    /// <summary>
    /// What it takes to add a roaming partner: who they are, the token they
    /// will use with this hub, and - when this hub is the one that starts
    /// the peering - the token and the versions URL they handed out.
    /// </summary>
    /// <remarks>
    /// Two ways to add one, and they are the two halves of the OCPI
    /// registration. With only <paramref name="OurToken"/> the partner is
    /// expected to come to this hub: they GET the versions with that token
    /// and POST their credentials, and the library fills in the rest. With
    /// <paramref name="TheirToken"/> and <paramref name="TheirVersionsURL"/>
    /// as well, this hub can go to them - see
    /// <see cref="OCPIVersion.Register"/>.
    /// </remarks>
    /// <param name="CountryCode">The partner's country code.</param>
    /// <param name="PartyId">The partner's party identification.</param>
    /// <param name="Role">What the partner is - a CPO, almost always.</param>
    /// <param name="Name">Its business name.</param>
    /// <param name="Website">Its website, or null.</param>
    /// <param name="OurToken">The token the partner presents to this hub.</param>
    /// <param name="TheirToken">The token this hub presents to the partner, or null while they have not handed one out.</param>
    /// <param name="TheirVersionsURL">Where the partner's versions endpoint is, or null.</param>
    /// <param name="Suspended">Whether the party is suspended on this hub - added on another version while it is: its token refused from the start.</param>
    public sealed record RemotePartySpec(CountryCode      CountryCode,
                                         Party_Id         PartyId,
                                         Role             Role,
                                         String           Name,
                                         URL?             Website,
                                         AccessToken      OurToken,
                                         AccessToken?     TheirToken,
                                         URL?             TheirVersionsURL,
                                         Boolean          Suspended   = false)
    {

        /// <summary>
        /// What the library is to say of the partner's token: refused where
        /// the party is suspended, allowed otherwise.
        /// </summary>
        public AccessStatus  OurTokenStatus
            => Suspended
                   ? AccessStatus.BLOCKED
                   : AccessStatus.ALLOWED;

        /// <summary>
        /// The identification the library files the partner under.
        /// </summary>
        public RemoteParty_Id  Id
            => RemoteParty_Id.From(CountryCode, PartyId, Role);

        /// <summary>
        /// Whether this hub has what it needs to start the peering itself.
        /// </summary>
        public Boolean  CanRegister
            => TheirToken.HasValue && TheirVersionsURL.HasValue;

    }

    #endregion

    #region RemotePartySummary

    /// <summary>
    /// A roaming partner as the web interface sees it: the same shape for
    /// every OCPI version, and never the whole of what the library keeps.
    /// </summary>
    public sealed record RemotePartySummary(String              Version,
                                            RemoteParty_Id      Id,
                                            CountryCode         CountryCode,
                                            Party_Id            PartyId,
                                            Role                Role,
                                            String              Name,
                                            URL?                Website,
                                            PartyStatus         Status,
                                            AccessToken?        OurToken,
                                            AccessStatus?       OurTokenStatus,
                                            AccessToken?        TheirToken,
                                            URL?                TheirVersionsURL,
                                            RemoteAccessStatus? RemoteStatus,
                                            Version_Id?         SelectedVersion,
                                            DateTimeOffset      Created,
                                            DateTimeOffset      LastUpdated)
    {

        /// <summary>
        /// Whether this hub holds what it needs to talk to the partner: a
        /// token of theirs and a place to send it.
        /// </summary>
        public Boolean  CanRegister
            => TheirToken.HasValue && TheirVersionsURL.HasValue;

        /// <summary>
        /// Whether the peering is complete in both directions.
        /// </summary>
        /// <remarks>
        /// A partner that only holds our token may still be on its way, and
        /// one whose token and versions URL were typed in by hand has not been
        /// spoken to yet. What the library writes down once the credentials
        /// have actually been exchanged - in either direction - is the version
        /// the two sides settled on, so that is what says "registered".
        /// </remarks>
        public Boolean  Registered
            => CanRegister && SelectedVersion.HasValue;

        /// <summary>
        /// The partner as the web interface reads it.
        /// </summary>
        /// <param name="IncludeSecrets">Whether the access tokens travel along. They are shown to whoever may manage partners, and to nobody else.</param>
        public JObject ToJSON(Boolean IncludeSecrets)

            => new (
                   new JProperty("version",            Version),
                   new JProperty("id",                 Id.ToString()),
                   new JProperty("countryCode",        CountryCode.ToString()),
                   new JProperty("partyId",            PartyId.ToString()),
                   new JProperty("role",               Role.ToString()),
                   new JProperty("name",               Name),
                   new JProperty("website",            Website?.ToString()),
                   new JProperty("status",             Status.ToString()),
                   new JProperty("ourToken",           IncludeSecrets ? OurToken?.ToString()   : null),
                   new JProperty("hasOurToken",        OurToken.HasValue),
                   new JProperty("ourTokenStatus",     OurTokenStatus?.ToString()),
                   new JProperty("theirToken",         IncludeSecrets ? TheirToken?.ToString() : null),
                   new JProperty("hasTheirToken",      TheirToken.HasValue),
                   new JProperty("theirVersionsURL",   TheirVersionsURL?.ToString()),
                   new JProperty("remoteStatus",       RemoteStatus?.ToString()),
                   new JProperty("selectedVersion",    SelectedVersion?.ToString()),
                   new JProperty("canRegister",        CanRegister),
                   new JProperty("registered",         Registered),
                   new JProperty("created",            Created.    ToString("o")),
                   new JProperty("lastUpdated",        LastUpdated.ToString("o"))
               );

    }

    #endregion

    #region OCPIOperationResult

    /// <summary>
    /// How something that was asked of a roaming partner, or of the store
    /// behind them, went.
    /// </summary>
    /// <param name="Success">Whether it worked.</param>
    /// <param name="Message">What happened, in a sentence the web interface can show.</param>
    /// <param name="Data">Whatever the operation has to hand back, or null.</param>
    /// <param name="NotSaved">True where nothing was wrong with what was asked, and the file it is kept in could not be written: nothing changed - but for a registration the partner accepted, which is in effect and written down later, see <see cref="OCPIVersion.UnsavedRemoteParties"/>.</param>
    public sealed record OCPIOperationResult(Boolean   Success,
                                             String    Message,
                                             JObject?  Data       = null,
                                             Boolean   NotSaved   = false)
    {

        public static OCPIOperationResult Ok    (String Message, JObject? Data = null)
            => new (true,  Message, Data);

        public static OCPIOperationResult Failed(String Message, Boolean NotSaved = false)
            => new (false, Message, NotSaved: NotSaved);

    }

    #endregion


    /// <summary>
    /// One OCPI version this hub speaks: the library's Common API for that
    /// version, behind one shape the rest of this hub can talk to without
    /// knowing which version it is holding.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The library keeps a Common API per OCPI version, and each of those has
    /// its own peers - the data structures differ between the versions, so
    /// they cannot share one. Whoever is reading, on the other hand, wants
    /// one list of peers. This is where the two meet: every version answers
    /// the same questions, and the hub puts the answers side by side.
    /// </para>
    /// <para>
    /// Peers, and who else is on the hub. A hub in OCPI also forwards what
    /// one peer sends to another; that is not here yet, and there is nothing
    /// for it in the shape below. Who else is on the hub is the hub's to
    /// decide and a version's only to hand on - see
    /// <see cref="PublishClientInfo"/> and <see cref="PushClientInfo"/>,
    /// which only a version whose library has the hubclientinfo module fills
    /// in.
    /// </para>
    /// <para>
    /// There is no 2.1.1 binding and cannot be: the hub role arrived with
    /// OCPI 2.2 and the library has no hub side for the version before it.
    /// </para>
    /// </remarks>
    public abstract class OCPIVersion
    {

        #region Properties

        /// <summary>
        /// The hub this version belongs to.
        /// </summary>
        public RoamingHub         RoamingHub      { get; }

        /// <summary>
        /// The version identification, e.g. "2.2.1".
        /// </summary>
        public abstract Version_Id  Id  { get; }

        /// <summary>
        /// The version as the web interface writes it: "2.2.1".
        /// </summary>
        public String      Label
            => Id.ToString();

        #endregion

        #region Constructor(s)

        protected OCPIVersion(RoamingHub RoamingHub)
        {
            this.RoamingHub = RoamingHub;
        }

        #endregion


        #region Roaming partners

        /// <summary>
        /// Every roaming partner this version knows.
        /// </summary>
        public abstract IEnumerable<RemotePartySummary>  RemoteParties { get; }

        /// <summary>
        /// One roaming partner, or null.
        /// </summary>
        public RemotePartySummary? GetRemoteParty(RemoteParty_Id Id)
            => RemoteParties.FirstOrDefault(party => party.Id == Id);

        /// <summary>
        /// Add a roaming partner. Answers whether it was added, and what went
        /// wrong where it was not - with NotSaved where it was only the file of
        /// the partners that refused.
        /// </summary>
        public abstract Task<OCPIOperationResult>  AddRemoteParty(RemotePartySpec Spec);

        /// <summary>
        /// Forget a roaming partner: its tokens stop working the moment this
        /// returns having removed it. Answers what went wrong where it was not
        /// - with NotSaved where it was only the file of the partners that
        /// refused, and the partner is still there.
        /// </summary>
        public abstract Task<OCPIOperationResult>  RemoveRemoteParty(RemoteParty_Id Id);

        /// <summary>
        /// Start the peering with a partner that handed out its token and its
        /// versions URL: fetch their versions, and POST this hub's
        /// credentials to them. Answers NotSaved where the file of the
        /// partners refused - before anything was sent, and nothing changed;
        /// or after they accepted, and what they answered is kept, see
        /// UnsavedRemoteParties.
        /// </summary>
        public abstract Task<OCPIOperationResult>  Register(RemoteParty_Id Id);

        /// <summary>
        /// Let a roaming partner in again, or keep it out: every token of this
        /// hub it holds ALLOWED or BLOCKED, which the library asks of every
        /// request it makes - its versions, its credentials, a renewal, the
        /// hub modules - and which is written to the file of the partners, so
        /// that it holds after a restart. Answers NotSaved where that file
        /// refused, and nothing changed.
        /// </summary>
        /// <param name="Id">The partner.</param>
        /// <param name="Status">ALLOWED or BLOCKED.</param>
        public abstract Task<OCPIOperationResult>  SetLocalAccess(RemoteParty_Id Id, AccessStatus Status);

        /// <summary>
        /// The partners whose last change the file of the partners refused
        /// and that were kept all the same - a registration they accepted: in
        /// effect, and written down with the next change the file takes, or
        /// when this hub stops.
        /// </summary>
        public abstract IEnumerable<RemoteParty_Id>  UnsavedRemoteParties { get; }

        #endregion


        #region EndpointsJSON()

        /// <summary>
        /// Where this version is: its version details, its credentials
        /// endpoint and its hub modules, as absolute URLs a peer would be
        /// told.
        /// </summary>
        /// <remarks>
        /// Computed here rather than read back from the library, because the
        /// library builds them per request from the Host header, and a page
        /// has no request to hand it. The shape is the library's: the version
        /// details at "versions/2.3.0", and what they name directly below the
        /// version - the credentials at "v2.3.0/credentials", a module at
        /// "v2.3.0/{module}". Not below "v2.3.0/hub/": that is where the
        /// library's hub API would put what a hub forwards, and it is not
        /// built here - see the constructors of the versions. The one module a
        /// hub has of its own is on the Common API, beside the credentials.
        /// </remarks>
        public JObject EndpointsJSON()
        {

            var baseURL  = RoamingHub.OCPIBaseURL.ToString().TrimEnd('/');
            var prefix   = $"{baseURL}/v{Label}";

            return new JObject(
                       new JProperty("version",       Label),
                       new JProperty("details",       $"{baseURL}/versions/{Label}"),
                       new JProperty("credentials",   $"{prefix}/credentials"),
                       new JProperty("modules",       new JObject(
                           Modules.Select(module => new JProperty(module, $"{prefix}/{module}"))
                       ))
                   );

        }

        /// <summary>
        /// The hub modules this version offers, by the name OCPI gives them.
        /// </summary>
        /// <remarks>
        /// Kept by hand, and it has to agree with the library: only what the
        /// version details of this version name, because the page lists every
        /// one of them as an endpoint a peer can call. A module the library
        /// does not serve for the version is a row that answers 404.
        /// </remarks>
        protected abstract IEnumerable<String>  Modules { get; }

        #endregion

        #region PublishClientInfo(PartyId, Role, Status, LastUpdated)

        /// <summary>
        /// Hand this version's Common API what the hub decided about a peer,
        /// so that a peer asking over OCPI is told the same thing.
        /// </summary>
        /// <remarks>
        /// Does nothing by default, and that is not an oversight: the
        /// HubClientInfo module arrived in the OCPI library for 2.3.0 first,
        /// and a version whose Common API has no store for it has nowhere to
        /// put this. The hub's own answer - its page, its stream - is
        /// unaffected either way; what a version without this loses is only
        /// the OCPI endpoint.
        /// </remarks>
        public virtual void PublishClientInfo(Party_Idv3      PartyId,
                                              Role            Role,
                                              PeerStatus      Status,
                                              DateTimeOffset  LastUpdated)
        { }

        #endregion

        #region PushClientInfo   (Target, Subject, CancellationToken)

        /// <summary>
        /// Tell one peer what became of another: PUT the subject to the
        /// target's HubClientInfo receiver endpoint.
        /// </summary>
        /// <remarks>
        /// Answers with null where the peer was told, and with a sentence
        /// where it was not. Not with an exception: one peer that cannot be
        /// reached is the normal state of affairs on a hub, and it must not
        /// stop the other peers from being told.
        ///
        /// Whom to tell is not decided here. The hub owns that, because it is
        /// the hub that knows which peers are themselves reachable, and the
        /// specification asks that nothing be queued for one that is not.
        /// </remarks>
        /// <param name="Target">The peer to tell.</param>
        /// <param name="Subject">The peer it is being told about.</param>
        /// <param name="CancellationToken">A cancellation token to cancel the operation.</param>
        public virtual Task<String?> PushClientInfo(RemoteParty_Id     Target,
                                                    PeerPresence       Subject,
                                                    CancellationToken  CancellationToken   = default)

            => Task.FromResult<String?>($"OCPI {Label} has no HubClientInfo push.");

        #endregion

        #region ServeOverTheLine          (Messaging, Peers)

        /// <summary>
        /// Answer over a WebSocket or over SSH what this version of OCPI has as
        /// messages: the HubClientInfo module, whom this hub knows - nothing,
        /// where the version has no messages.
        /// </summary>
        /// <param name="Messaging">OCPI as messages over the lines of this hub.</param>
        /// <param name="Peers">Whom this hub knows, and whether they can be reached.</param>
        public virtual void ServeOverTheLine(OCPIMessaging                      Messaging,
                                             Func<IEnumerable<PeerPresence>>    Peers)
        { }

        #endregion

        #region PushClientInfoOverTheLine (Messaging, Destination, Subject, CancellationToken)

        /// <summary>
        /// Tell one roaming partner over its WebSocket or SSH what became of
        /// another: a PutClientInfo. Answers as <see cref="PushClientInfo"/>
        /// does: null where it was told, a sentence where not.
        /// </summary>
        /// <param name="Messaging">OCPI as messages over the lines of this hub.</param>
        /// <param name="Destination">The partner, by the name its line has at this hub.</param>
        /// <param name="Subject">The peer it is being told about.</param>
        /// <param name="CancellationToken">A cancellation token to cancel the operation.</param>
        public virtual Task<String?> PushClientInfoOverTheLine(OCPIMessaging      Messaging,
                                                               NetworkingNode_Id  Destination,
                                                               PeerPresence       Subject,
                                                               CancellationToken  CancellationToken   = default)

            => Task.FromResult<String?>($"OCPI {Label} has no HubClientInfo over a WebSocket or SSH.");

        #endregion

        #region (protected) Summarize(...)

        /// <summary>
        /// The parts of a remote party that every version keeps in the same
        /// place, plus the four that each version keeps somewhere else.
        /// </summary>
        protected RemotePartySummary Summarize(RemoteParty      Party,
                                               CountryCode      CountryCode,
                                               Party_Id         PartyId,
                                               Role             Role,
                                               BusinessDetails  BusinessDetails)
        {

            var local   = Party.LocalAccessInfos. FirstOrDefault();
            var remote  = Party.RemoteAccessInfos.FirstOrDefault();

            return new RemotePartySummary(
                       Label,
                       Party.Id,
                       CountryCode,
                       PartyId,
                       Role,
                       BusinessDetails.Name,
                       BusinessDetails.Website,
                       Party.Status,
                       local?. AccessToken,
                       local?. Status,
                       remote?.AccessToken,
                       remote?.VersionsURL,
                       remote?.Status,
                       remote?.SelectedVersionId,
                       Party.Created,
                       Party.LastUpdated
                   );

        }

        #endregion

        #region (protected) WithVersion(JSON, Extra...)

        /// <summary>
        /// An object as the library wrote it, with the version - and whatever
        /// else - put in front.
        /// </summary>
        protected JObject WithVersion(JObject JSON, params JProperty[] Extra)
        {

            var json = new JObject(new JProperty("version", Label));

            foreach (var property in Extra)
                json.Add(property);

            foreach (var property in JSON.Properties())
                json[property.Name] = property.Value;

            return json;

        }

        #endregion

        #region (protected) Describe(...)

        /// <summary>
        /// A registration outcome in one sentence.
        /// </summary>
        /// <param name="Id">The partner.</param>
        /// <param name="StatusCode">The OCPI status code of their answer, or of why nothing was sent.</param>
        /// <param name="StatusMessage">Its status message.</param>
        /// <param name="GotCredentials">Whether they answered with their credentials.</param>
        /// <param name="NotSaved">Whether the file of the partners refused what the registration changed.</param>
        /// <param name="Reason">Why it refused.</param>
        protected static OCPIOperationResult DescribeRegistration(RemoteParty_Id  Id,
                                                                  StatusCode?     StatusCode,
                                                                  String?         StatusMessage,
                                                                  Boolean         GotCredentials,
                                                                  Boolean         NotSaved   = false,
                                                                  String?         Reason     = null)
        {

            // Where they accepted, what they answered is kept, because they use
            // the new tokens already; where nothing was sent, nothing changed.
            if (NotSaved)
                return OCPIOperationResult.Failed(
                           GotCredentials
                               ? $"'{Id}' accepted this hub's credentials, and they are in effect, but could not be stored - {Reason?.TrimEnd('.') ?? "the file of the partners refused them"}. " +
                                  "Repair the file before this hub stops: they are written down with the next change the file takes, and when this hub stops at the latest."
                               : $"Nothing was sent to '{Id}', and nothing has changed: the token they would call back with could not be stored - {Reason?.TrimEnd('.') ?? "the file of the partners refused it"}.",
                           NotSaved: true
                       );

            if (GotCredentials && StatusCode == protocols.OCPI.StatusCode.Success)
                return OCPIOperationResult.Ok($"Registered with '{Id}': they accepted this hub's credentials and handed out theirs.");

            return OCPIOperationResult.Failed(
                       $"The registration with '{Id}' did not go through" +
                       (StatusCode.HasValue ? $" ({StatusCode}" + (StatusMessage.IsNotNullOrEmpty() ? $": {MaskTokens(StatusMessage)}" : "") + ")" : "") +
                       ". Check their versions URL and the token they handed out; every step is in the log."
                   );

        }

        #endregion

        #region (static) MaskTokens(Text) / MaskTokenFields(Body)

        /// <summary>
        /// Redact OCPI access tokens quoted in an OCPI status message before it is logged or kept: the OCPI library
        /// echoes the caller's still-valid token back in the message of a credentials handshake, e.g. "The given access
        /// token 'TOKEN' is already registered!", and the log and the traffic are read by accounts that may not see it.
        /// A quoted run long enough to be a token keeps only its last four characters, so a line still tells one from
        /// another without handing over the token itself.
        /// </summary>
        public static String? MaskTokens(String? Text)

            => Text is null || Text.Length == 0
                   ? Text
                   : System.Text.RegularExpressions.Regex.Replace(
                         Text,
                         "'([^']{8,})'",
                         match => $"'…{match.Groups[1].Value[^4..]}'",
                         System.Text.RegularExpressions.RegexOptions.None,
                         TimeSpan.FromSeconds(1)
                     );

        /// <summary>
        /// Redact the <c>token</c> of an OCPI body before it is kept beside a traffic line: a credentials body carries
        /// the token the peer will be called with (the request) or the token this hub handed out (the response). Any
        /// other body has no such field and is returned unchanged. A body that is not JSON is left as it is.
        /// </summary>
        public static String? MaskTokenFields(String? Body)
        {

            if (Body is null || Body.Length == 0 || Body.TrimStart().FirstOrDefault() is not ('{' or '['))
                return Body;

            try
            {

                if (JToken.Parse(Body) is not JContainer json)
                    return Body;

                var changed  = false;

                foreach (var property in json.DescendantsAndSelf().OfType<JProperty>().ToArray())
                    if (String.Equals(property.Name, "token", StringComparison.OrdinalIgnoreCase) &&
                        property.Value.Type == JTokenType.String &&
                        property.Value.Value<String>() is { Length: > 0 } value)
                    {
                        property.Value  = value.Length > 4 ? $"…{value[^4..]}" : "…";
                        changed         = true;
                    }

                return changed ? json.ToString(Newtonsoft.Json.Formatting.None) : Body;

            }
            catch
            {
                // A body that will not parse is kept as it is: it carries no token field this hub could name.
                return Body;
            }

        }

        #endregion

    }

}
