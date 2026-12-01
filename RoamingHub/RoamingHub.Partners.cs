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
using org.GraphDefined.Vanaheimr.Hermod;

using cloud.charging.open.protocols.OCPI;
using cloud.charging.open.protocols.WWCP.NetworkingNode;
using cloud.charging.open.protocols.WWCP.Node.Logins;
using cloud.charging.open.protocols.WWCP.Node.Serving;
using cloud.charging.open.protocols.WWCP.Node.Connections;
using cloud.charging.open.protocols.WWCP.Node.Configuration;
using cloud.charging.open.protocols.OCPI.Transport;
using cloud.charging.open.RoamingHub.OCPI;

using ConnectionType = cloud.charging.open.protocols.WWCP.Node.Connections.ConnectionType;

#endregion

namespace cloud.charging.open.RoamingHub
{

    /// <summary>
    /// The roaming partners that connect to this hub to speak OCPI over a
    /// WebSocket or over SSH, rather than over HTTP - CPOs and EMSPs alike -,
    /// and the partners this hub connects to the same ways.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The node's message server of OCPI (<see cref="MessageServer"/>): a
    /// WebSocket server of a port of its own - 2357, beside the web interface
    /// at 2356 -, one per version of OCPI this hub speaks, and the SSH
    /// subsystem "ocpi@open.charging.cloud" of the node's SSH server. Switched
    /// off unless the "webSocketServer" section of the file says otherwise.
    /// </para>
    /// <para>
    /// <b>A partner is written down twice</b>, as everybody who connects to a
    /// node is: as a connection of the type "CPO" or "EMSP", of the version of
    /// OCPI it speaks - which lets it in, or which this hub makes -, and as a
    /// login, which says what it signs in with. Both at the resource
    /// <see cref="HubAccess.Partners"/>, on the pages every node with a
    /// WebSocket server has.
    /// </para>
    /// <para>
    /// For now the line is held, and nothing goes over it: what OCPI says over
    /// it is what comes next, as at an EMSP and a CSMS.
    /// </para>
    /// </remarks>
    public partial class RoamingHub
    {

        #region Data

        /// <summary>
        /// The listener of the node's certificate store the WebSocket port of
        /// OCPI is: what it presents is a TLS server identity told "ocpi".
        /// </summary>
        public const String WebSocketListener = "ocpi";

        /// <summary>
        /// What a login of the WebSocket server of OCPI is.
        /// </summary>
        public const String PartnerNoun = "roaming partner";

        /// <summary>
        /// The TCP port a partner connects to, unless the file says another.
        /// </summary>
        /// <remarks>
        /// Beside the web interface of this hub (2356) and not on it - and
        /// beyond the ports the other OpenChargingCloud boxes use: a CSMS 2351
        /// and 2352, a gateway 2353 and 2354, an EMSP 2355 and 2359, a grid
        /// operator 2358, a PKI 2360, which are tried out on the same bench.
        /// </remarks>
        public static readonly IPPort  DefaultWebSocketPort  = IPPort.Parse(2357);

        /// <summary>
        /// What the checks at the door of the WebSocket port of OCPI say.
        /// </summary>
        public static readonly WebSocketSignInWords PartnerWords = new () {
                                                                       Port         = "the WebSocket port of OCPI",
                                                                       Who          = "A roaming partner",
                                                                       PinnedLogin  = "the roaming partner",
                                                                       Realm        = "OCPI",
                                                                       Tags         = [ "ocpi", "partner" ],
                                                                       InboundTags  = [ "ocpi", "partner" ]
                                                                   };

        /// <summary>
        /// The rights profiles of a partner this hub brings, beside "full": the
        /// node's from its first start, to change or to remove.
        /// </summary>
        public static readonly IReadOnlyList<RightsProfile> PartnerPresets = [

            new ("readOnly",
                 "Read only",
                 ConnectionUse.OCPI,
                 [ "*:read" ],
                 [ "*" ],
                 I18NString.Create("A partner that may read what the hub knows - who is on it -, and change nothing; it is told everything."))

        ];

        private OCPINetworkingNode? ocpiNetworkingNode;

        #endregion

        #region Properties

        /// <summary>
        /// The networking node OCPI goes over where it goes over a WebSocket or
        /// over SSH.
        /// </summary>
        public OCPINetworkingNode  OCPINetworkingNode
            => ocpiNetworkingNode ?? throw new InvalidOperationException("The networking node of OCPI of this hub is not built yet.");

        /// <summary>
        /// The WebSocket server of OCPI the roaming partners connect to, and the
        /// SSH subsystem beside it.
        /// </summary>
        public MessageServer       OCPIServer    { get; private set; } = default!;

        #endregion


        #region (private) BuildPartners(Configuration)

        /// <summary>
        /// The connections of this hub - partners that connect, and partners it
        /// connects to, over OCPI only -, its networking node of OCPI, and the
        /// WebSocket server of OCPI; nothing listens yet - the node starts it.
        /// </summary>
        /// <param name="Configuration">The "webSocketServer" section of the file, if there is one.</param>
        private void BuildPartners(MessageServerConfiguration? Configuration)
        {

            #region The connections: CPOs and EMSPs, over OCPI only

            // The command line of the node asks for the same right as the routes.
            ConnectionsResource = HubAccess.Partners;

            // A connection this hub makes names the partner it leads to - its
            // OCPI party, "DE-GEF" -, as one that comes in is named by the name
            // the partner comes under: that is who speaks OCPI over the line,
            // see PartyOf.
            UseConnections(new ConnectionRules {
                               Types                  = [ ConnectionType.CPO, ConnectionType.EMSP ],
                               OCPP1_6                = false,
                               NamesTheNodeItLeadsTo  = true
                           },
                           $"hub@{Environment.MachineName}",
                           "ocpi");

            #endregion

            #region The networking node of OCPI

            ocpiNetworkingNode = new OCPINetworkingNode(
                                     NetworkingNode_Id.Parse($"{PartyId.CountryCode}-{PartyId.PartyId}"),
                                     I18NString.Create($"The networking node of OCPI of the roaming hub {PartyIdText}"),
                                     DNSClient,
                                     TimeProvider
                                 );

            #endregion

            #region OCPI over the line: who a partner is, and what this hub answers

            // Not a token, as over HTTP: the login of the connection says who
            // a partner is, see PartnerOf.
            ocpiNetworkingNode.Messaging.PartyOf     = PartnerOf;

            // What a partner may ask, and is told, is what the rights profiles
            // of its login and of its group say - "full" where they say nothing.
            ocpiNetworkingNode.Messaging.RequestGate = (line, action, payload) => WhyMayNotHandle(line.Connection, ConnectionUse.OCPI, action, payload, MessageDirection.In);
            ocpiNetworkingNode.Messaging.SendGate    = (line, action, payload) => WhyMayNotHandle(line.Connection, ConnectionUse.OCPI, action, payload, MessageDirection.Out);

            ocpiNetworkingNode.Messaging.OnProblem  += (line, problem) =>
                Log.Debug($"OCPI over the line, {line}: {problem}", "ocpi", "partner");

            foreach (var version in OCPIVersions)
                version.ServeOverTheLine(ocpiNetworkingNode.Messaging, () => Peers);

            #endregion

            #region The WebSocket server of OCPI, one per version this hub speaks

            OCPIServer = AddMessageServer(
                             new MessageServerProtocol(
                                 Name:                   "OCPI",
                                 Use:                    ConnectionUse.OCPI,
                                 Versions:               [.. OCPIVersions.Select (version => version.Label).
                                                                          Where  (OCPIWireNames.Versions.Contains)],
                                 SubprotocolsOf:         OCPIWireNames.SubprotocolsOf,
                                 Offer:                  connection => OCPIWireNames.Offer(connection.OCPIVersion ?? "", connection.Encoding),
                                 SshSubsystem:           OCPIWireNames.SshSubsystem,
                                 NetworkingNode:         () => OCPINetworkingNode,
                                 AttachWebSocketServer:  (version, settings) => OCPINetworkingNode.AttachWebSocketServer(
                                                                                    HTTPServiceName:             settings.HTTPServiceName,
                                                                                    IPAddress:                   settings.Address,
                                                                                    TCPPort:                     settings.TCPPort,
                                                                                    Description:                 settings.Description,
                                                                                    // The door decides: a partner with a
                                                                                    // certificate has no password to send.
                                                                                    RequireAuthentication:       false,
                                                                                    SecWebSocketProtocols:       settings.SecWebSocketProtocols,
                                                                                    ClientCertificateValidator:  settings.ClientCertificateValidator,
                                                                                    ClientCertificateRequired:   settings.ClientCertificateRequired,
                                                                                    CheckCertificateRevocation:  settings.CheckCertificateRevocation
                                                                                ),
                                 AttachSshServer:        version => OCPINetworkingNode.AttachSshServer(version),
                                 Actions:                OCPIActionPermissions.All,
                                 Presets:                PartnerPresets
                             ),
                             new MessageServerSetup(
                                 Configuration:   Configuration,
                                 DefaultTCPPort:  DefaultWebSocketPort,
                                 Listener:        WebSocketListener,
                                 LoginNoun:       PartnerNoun,
                                 Words:           PartnerWords,
                                 LogTags:         [ "ocpi", "partner" ]
                             )
                         );

            #endregion

        }

        #endregion


        #region PartyOf(Connection)

        /// <summary>
        /// The OCPI party a connection of a roaming partner is of: the name the
        /// partner comes under - of one that comes in -, or the node it leads
        /// to - of one this hub makes -, read as the party: "DE-GEF", "DE*GEF"
        /// or "DEGEF", of the role its type says, CPO or EMSP. Null, where that
        /// name is no party.
        /// </summary>
        /// <param name="Connection">A connection of a roaming partner.</param>
        public static OCPIParty? PartyOf(ConnectionEntry Connection)
        {

            var role = Connection.ConnectionType == ConnectionType.CPO   ? Role.CPO
                     : Connection.ConnectionType == ConnectionType.EMSP  ? Role.EMSP
                     : (Role?) null;

            var said = Connection.Inbound
                           ? Connection.InboundName
                           : Connection.RemoteNodeId;

            var name = new String([.. (said ?? "").Where(character => character is not ('-' or '*' or '_' or ' '))]).ToUpperInvariant();

            return role.HasValue && Party_Idv3.TryParse(name, out var partyId)
                       ? new OCPIParty(partyId, role.Value)
                       : null;

        }

        #endregion

        #region PartnerConnectionOf(Line)

        /// <summary>
        /// The connection of a roaming partner a line of OCPI is: an inbound
        /// one by the name the partner came under, one this hub makes by the
        /// name it gave the far end - of the version the line speaks.
        /// </summary>
        /// <param name="Line">A line of OCPI.</param>
        public ConnectionEntry? PartnerConnectionOf(OCPIMessageLine Line)

            => Connections?.Connections.FirstOrDefault(connection => connection.OCPIVersion is not null &&
                                                                     connection.OCPIVersion == Line.Version &&
                                                                     (connection.Inbound
                                                                          ? connection.InboundName == Line.FarEnd.ToString() || NextHopOf(connection) == Line.FarEnd
                                                                          : NextHopOf(connection) == Line.FarEnd));

        #endregion

        #region (private) PartnerOf(Line)

        /// <summary>
        /// The party at the far end of a line of OCPI: that of the connection
        /// of the roaming partner it is - or none, and what it asks is refused.
        /// </summary>
        private OCPIParty? PartnerOf(OCPIMessageLine Line)

            => PartnerConnectionOf(Line) is ConnectionEntry connection
                   ? PartyOf(connection)
                   : null;

        #endregion

        #region (private) PushToPartners(Subject, CancellationToken)

        /// <summary>
        /// Tell every roaming partner connected over a WebSocket or SSH what
        /// became of the subject - but the subject itself, which knows.
        /// </summary>
        private async Task PushToPartners(PeerPresence       Subject,
                                          CancellationToken  CancellationToken)
        {

            if (ocpiNetworkingNode is null || Connections is null)
                return;

            foreach (var connection in Connections.Connections)
            {

                if (connection.OCPIVersion is null ||
                    PartyOf(connection) is not OCPIParty party ||
                    party.Id == Subject.PartyId)
                {
                    continue;
                }

                var destination = connection.Inbound && NetworkingNode_Id.TryParse(connection.InboundName, out var cameUnder) &&
                                  ocpiNetworkingNode.Messaging.LineTo(cameUnder) is not null
                                      ? cameUnder
                                      : NextHopOf(connection);

                if (ocpiNetworkingNode.Messaging.LineTo(destination) is not OCPIMessageLine line ||
                    OCPIVersions.FirstOrDefault(version => version.Label == line.Version) is not OCPIVersion version)
                {
                    continue;
                }

                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);

                deadline.CancelAfter(PushTimeout);

                String? problem;

                try
                {
                    problem = await version.PushClientInfoOverTheLine(ocpiNetworkingNode.Messaging, destination, Subject, deadline.Token);
                }
                catch (OperationCanceledException) when (!CancellationToken.IsCancellationRequested)
                {
                    problem = "no answer in time";
                }

                if (problem is null)
                    Log.Debug($"HubClientInfo: the roaming partner '{connection.Id}' was told over {line.Subprotocol} that '{Subject.PartyId}' is {Subject.Status}.", "ocpi", "hubclientinfo", "partner");

                else
                    Log.Debug($"HubClientInfo: the roaming partner '{connection.Id}' could not be told about '{Subject.PartyId}': {problem}", "ocpi", "hubclientinfo", "partner");

            }

        }

        #endregion

    }

}
