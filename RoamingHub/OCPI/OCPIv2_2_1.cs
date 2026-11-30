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

using org.GraphDefined.Vanaheimr.Illias;

using cloud.charging.open.protocols.OCPI;
using cloud.charging.open.protocols.OCPI.Transport;
using cloud.charging.open.protocols.WWCP.NetworkingNode;

using V = cloud.charging.open.protocols.OCPIv2_2_1;

#endregion

namespace cloud.charging.open.RoamingHub.OCPI
{

    /// <summary>
    /// OCPI 2.2.1, as this hub speaks it.
    /// </summary>
    /// <remarks>
    /// The version the hub role arrived in, and the one both ends of a
    /// peering have been run against. A party is named by a country code and
    /// a party identification together, several of them can sit behind one
    /// endpoint, and the access tokens travel base64 encoded.
    /// </remarks>
    public sealed class OCPIv2_2_1 : OCPIVersion
    {

        #region Data

        private readonly V.CommonAPI  commonAPI;

        #endregion

        #region Properties

        public override Version_Id  Id
            => V.Version.Id;

        /// <summary>
        /// The library's Common API for this version.
        /// </summary>
        public V.CommonAPI    CommonAPI
            => commonAPI;

        #endregion

        #region Constructor(s)

        public OCPIv2_2_1(RoamingHub            RoamingHub,
                          CommonHTTPAPI  BaseAPI,
                          String         Directory)

            : base(RoamingHub)

        {

            commonAPI = new V.CommonAPI(

                            OurPartyData:              [
                                                           new V.PartyData(
                                                               RoamingHub.PartyId,
                                                               Role.HUB,
                                                               RoamingHub.BusinessDetails,
                                                               RoamingHub.OCPI.AllowDowngrades
                                                           )
                                                       ],
                            DefaultPartyId:            RoamingHub.PartyId,

                            BaseAPI:                   BaseAPI,

                            // Only in the URLs it advertises, never in the paths
                            // it serves: see RoamingHub.OCPI.cs for why.
                            AdditionalURLPathPrefix:   RoamingHub.ExtAPI.RootPath,

                            HTTPServerName:            $"OpenChargingCloud RoamingHub v{RoamingHub.Version}",
                            HTTPServiceName:           $"OpenChargingCloud RoamingHub v{RoamingHub.Version}",

                            LoggingPath:               Directory,
                            DisableLogging:            true

                        );

            // The library's HUB_HTTPAPI is deliberately not built here.
            //
            // Nothing it serves is wired up yet - this hub does the peering
            // and no forwarding - so it would add endpoints that answer
            // nothing. And building it is announcing it: it tells the Common
            // API where the hub modules are, and the version details then
            // offer every peer locations, tariffs, sessions, cdrs, tokens and
            // commands this hub does not carry.
            //
            // The peering needs none of it: the versions, the version details
            // and the credentials are all on the Common API above, and the
            // client that walks to a peer is built from the peer itself - see
            // Register below.

            WireEvents();

        }

        #endregion

        #region (private) WireEvents()

        /// <summary>
        /// The credentials handshake of this version, into the event log.
        /// </summary>
        /// <remarks>
        /// The traffic log gets the call itself, from the HTTP server, which
        /// is what somebody asking "did that peer ever reach us" needs. This
        /// is the sentence a person reads beside it.
        /// </remarks>
        private void WireEvents()
        {

            commonAPI.OnPostCredentialsHTTPResponse   += new V.OCPIResponseLogHandler((timestamp, api, request, response, cancellationToken) => {
                LogHandshake("registered with", request, response);
                return Task.CompletedTask;
            });

            commonAPI.OnPutCredentialsHTTPResponse    += new V.OCPIResponseLogHandler((timestamp, api, request, response, cancellationToken) => {
                LogHandshake("renewed its registration with", request, response);
                return Task.CompletedTask;
            });

            commonAPI.OnDeleteCredentialsHTTPResponse += new V.OCPIResponseLogHandler((timestamp, api, request, response, cancellationToken) => {
                LogHandshake("unregistered from", request, response);
                return Task.CompletedTask;
            });


            // A line the file of the peers refused: the change is taken back -
            // or, a registration a peer accepted, kept and written down later.
            // The file, why and the command; not the line, which holds tokens.
            commonAPI.OnRemotePartyNotSaved += (timestamp, command, fileName, exception) => {
                RoamingHub.Log.Exception(exception, $"OCPI {Label}: '{fileName}' could not be written ({command})", "ocpi", "files");
                return Task.CompletedTask;
            };


            void LogHandshake(String What, V.OCPIRequest Request, V.OCPIResponse Response)
            {

                var who     = Request.RemoteParty?.Id.ToString() ?? $"somebody at {RoamingHub.ClientOf(Request.HTTPRequest)}";
                var worked  = Response.StatusCode == StatusCode.Success;

                if (RoamingHub.OCPI.Logging?.Requests != false || !worked)
                    RoamingHub.Log.Log(
                        worked ? protocols.WWCP.Node.Logging.LogLevel.Notice : protocols.WWCP.Node.Logging.LogLevel.Warning,
                        worked
                            ? $"The peer {who} {What} this hub (OCPI {Label})."
                            : $"The peer {who} tried to {What.Split(' ')[0]} this hub and was answered {Response.StatusCode}: {MaskTokens(Response.StatusMessage)} (OCPI {Label}).",
                        "ocpi", "credentials", "peer"
                    );

            }

        }

        #endregion


        #region Roaming partners

        public override IEnumerable<RemotePartySummary> RemoteParties

            => commonAPI.RemoteParties.Select(party => {

                   var roles = party.Roles.ToArray();
                   var role  = roles.Length > 0 ? roles[0] : (CredentialsRole?) null;

                   return Summarize(
                              party,
                              role?.PartyId.CountryCode ?? party.Id.CountryCode,
                              role?.PartyId.PartyId     ?? party.Id.PartyId,
                              role?.Role                ?? party.Id.Role,
                              role?.BusinessDetails     ?? new BusinessDetails(party.Id.ToString())
                          );

               });


        public override IEnumerable<RemoteParty_Id> UnsavedRemoteParties
            => commonAPI.UnsavedRemoteParties;


        public override async Task<OCPIOperationResult> AddRemoteParty(RemotePartySpec Spec)
        {

            var roles = new[] {
                            new CredentialsRole(
                                Spec.CountryCode,
                                Spec.PartyId,
                                Spec.Role,
                                new BusinessDetails(Spec.Name, Spec.Website),
                                AllowDowngrades: false
                            )
                        };

            var result = Spec.CanRegister

                             ? await commonAPI.AddRemoteParty(
                                         Id:                                Spec.Id,
                                         CredentialsRoles:                  roles,
                                         LocalAccessToken:                  Spec.OurToken,
                                         RemoteVersionsURL:                 Spec.TheirVersionsURL!.Value,
                                         RemoteAccessToken:                 Spec.TheirToken!.Value,
                                         RemoteAccessTokenBase64Encoding:   true,
                                         LocalAccessStatus:                 Spec.OurTokenStatus,
                                         RemoteStatus:                      RemoteAccessStatus.ONLINE,
                                         Status:                            PartyStatus.ENABLED
                                     )

                             : await commonAPI.AddRemoteParty(
                                         Id:                                Spec.Id,
                                         CredentialsRoles:                  roles,
                                         LocalAccessToken:                  Spec.OurToken,
                                         LocalAccessStatus:                 Spec.OurTokenStatus,
                                         Status:                            PartyStatus.ENABLED
                                     );

            if (!result.IsSuccess)
                return OCPIOperationResult.Failed(
                           result.ErrorResponse ?? "The library declined to add the peer and did not say why.",
                           result.NotSaved
                       );

            // Nothing else to register the peer with: this hub builds no
            // hub API - see the constructor - so there is no second registry
            // to keep in step. The day one of the forwarding modules is
            // wired up, a peer that pushes will need to be in it as well.
            return OCPIOperationResult.Ok($"The peer '{Spec.Id}' was added on OCPI {Label}.");

        }


        public override async Task<OCPIOperationResult> RemoveRemoteParty(RemoteParty_Id Id)
        {

            var result = await commonAPI.TryRemoveRemoteParty(Id);

            return result.IsSuccess
                       ? OCPIOperationResult.Ok($"The peer '{Id}' was removed from OCPI {Label}.")
                       : OCPIOperationResult.Failed(
                             result.ErrorResponse ?? "The library declined to remove the peer and did not say why.",
                             result.NotSaved
                         );

        }


        public override async Task<OCPIOperationResult> SetLocalAccess(RemoteParty_Id  Id,
                                                                       AccessStatus    Status)
        {

            if (!commonAPI.TryGetRemoteParty(Id, out var party))
                return OCPIOperationResult.Failed($"There is no peer '{Id}' on OCPI {Label}.");

            if (party.LocalAccessInfos.All(localAccessInfo => localAccessInfo.Status == Status))
                return OCPIOperationResult.Ok($"The tokens of '{Id}' on OCPI {Label} were {Status} already.");

            // Every token of ours it holds, pending ones as well: a renewal
            // left open is a token it could come back with.
            var stored = await commonAPI.AddOrUpdateRemoteParty(
                                   party.Id,
                                   party.Roles,
                                   [
                                       .. party.LocalAccessInfos.Select(localAccessInfo => new LocalAccessInfo(
                                                                                               localAccessInfo.AccessToken,
                                                                                               Status,
                                                                                               localAccessInfo.TOTPConfig,
                                                                                               localAccessInfo.IN,
                                                                                               localAccessInfo.NotBefore,
                                                                                               localAccessInfo.NotAfter,
                                                                                               localAccessInfo.AccessTokenIsBase64Encoded,
                                                                                               localAccessInfo.AllowDowngrades,
                                                                                               localAccessInfo.Pending
                                                                                           ))
                                   ],
                                   party.RemoteAccessInfos,
                                   party.Status,
                                   party.VisibleVersionIds,
                                   party.Created
                               );

            return stored.IsSuccess
                       ? OCPIOperationResult.Ok($"The tokens of '{Id}' on OCPI {Label} are {Status}.")
                       : OCPIOperationResult.Failed(
                             stored.ErrorResponse ?? "The library declined to change the peer and did not say why.",
                             stored.NotSaved
                         );

        }


        public override async Task<OCPIOperationResult> Register(RemoteParty_Id Id)
        {

            if (!commonAPI.TryGetRemoteParty(Id, out var party))
                return OCPIOperationResult.Failed($"There is no peer '{Id}' on OCPI {Label}.");

            if (!party.RemoteAccessInfos.Any())
                return OCPIOperationResult.Failed($"'{Id}' has not handed out a token and a versions URL, so there is nowhere to send this hub's credentials.");

            // Built from the peer rather than asked of a role-shaped client
            // factory. A hub talks to a CPO where an EMSP would and to an
            // EMSP where a CPO would, and the credentials handshake - the
            // only thing asked of a client here - is the same either way and
            // lives on the client both of those are.
            using var client = new V.CommonHTTPClient(
                                   CommonAPI:    commonAPI,
                                   RemoteParty:  party,
                                   DNSClient:    RoamingHub.DNSClient
                               );

            var result = await client.TryRegister();

            return DescribeRegistration(
                       Id,
                       result.Response.StatusCode,
                       result.Response.StatusMessage,
                       result.Response.Data is not null,
                       result.NotSaved,
                       result.Reason
                   );

        }

        #endregion

        #region (override) ServeOverTheLine          (Messaging, Peers)

        /// <summary>
        /// Whom this hub knows, to a roaming partner that asks over its
        /// WebSocket or SSH: a GetClientInfos.
        /// </summary>
        public override void ServeOverTheLine(OCPIMessaging                    Messaging,
                                              Func<IEnumerable<PeerPresence>>  Peers)

            => V.HubClientInfoMessages.OnGetClientInfos(
                   Messaging,
                   (request, cancellationToken) => Task.FromResult(Peers().Select(LineClientInfoOf))
               );

        #endregion

        #region (override) PushClientInfoOverTheLine (Messaging, Destination, Subject, CancellationToken)

        /// <summary>
        /// A PutClientInfo of the subject to one roaming partner over its
        /// WebSocket or SSH.
        /// </summary>
        public override async Task<String?> PushClientInfoOverTheLine(OCPIMessaging      Messaging,
                                                                      NetworkingNode_Id  Destination,
                                                                      PeerPresence       Subject,
                                                                      CancellationToken  CancellationToken   = default)
        {

            var result = await V.HubClientInfoMessages.SendPutClientInfo(
                                   Messaging,
                                   Destination,
                                   LineClientInfoOf(Subject),
                                   CancellationToken: CancellationToken
                               );

            return result.IsAnswer
                       ? null
                       : result.ToString();

        }

        #endregion

        #region (private static) LineClientInfoOf(Peer)

        /// <summary>
        /// One peer of this hub, as OCPI 2.2.1 writes it - the four statuses
        /// mapped rather than cast, as over HTTP.
        /// </summary>
        private static V.ClientInfo LineClientInfoOf(PeerPresence Peer)

            => new (
                   Peer.PartyId.CountryCode,
                   Peer.PartyId.PartyId,
                   Peer.Role,
                   Peer.Status switch {
                       PeerStatus.CONNECTED  => V.ConnectionStatus.CONNECTED,
                       PeerStatus.OFFLINE    => V.ConnectionStatus.OFFLINE,
                       PeerStatus.PLANNED    => V.ConnectionStatus.PLANNED,
                       PeerStatus.SUSPENDED  => V.ConnectionStatus.SUSPENDED,
                       _                     => V.ConnectionStatus.OFFLINE
                   },
                   Peer.LastUpdated
               );

        #endregion

        #region Modules

        /// <summary>
        /// What a peer is told this hub serves.
        /// </summary>
        /// <remarks>
        /// Nothing beyond the credentials. The one module a hub has of its
        /// own, hubclientinfo, arrived in the OCPI library for 2.3.0: its 2.2.1
        /// Common API neither serves it nor names it in the version details,
        /// so a row for it on the page would answer 404. A peer on 2.2.1 is on
        /// the hub all the same - the peers on 2.3.0 are told about it - it
        /// only cannot ask who else is over HTTP; a roaming partner of 2.2.1
        /// on a WebSocket or SSH can, see ServeOverTheLine. The modules a hub
        /// would forward between its peers are not wired up on any version.
        /// </remarks>
        protected override IEnumerable<String> Modules
            => [];

        #endregion

    }

}
