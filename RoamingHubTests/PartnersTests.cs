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

using System.Net;
using System.Net.Http.Headers;
using System.Text;

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;
using org.GraphDefined.Vanaheimr.Hermod.Mail;
using org.GraphDefined.Vanaheimr.Hermod.WebSocket;

using cloud.charging.open.protocols.WWCP.Node.Logins;
using cloud.charging.open.protocols.WWCP.Node.TestKit;
using cloud.charging.open.protocols.WWCP.Node.Connections;
using cloud.charging.open.protocols.OCPI;
using cloud.charging.open.protocols.OCPI.Transport;
using cloud.charging.open.protocols.WWCP.WebSockets;
using cloud.charging.open.protocols.WWCP.NetworkingNode;
using cloud.charging.open.RoamingHub.CommandLine;
using cloud.charging.open.RoamingHub.Configuration;

using V2_2_1 = cloud.charging.open.protocols.OCPIv2_2_1;
using V2_3_0 = cloud.charging.open.protocols.OCPIv2_3_0;

#endregion

namespace cloud.charging.open.RoamingHub.Tests
{

    /// <summary>
    /// The roaming partners that connect to a hub over a WebSocket or SSH to
    /// speak OCPI - CPOs and EMSPs -: the "webSocketServer" section, who gets
    /// in over the subprotocols of OCPI, the routes of the server, its logins
    /// and the connections at the resource "partners", and the command
    /// "partners".
    /// </summary>
    public class PartnersTests
    {

        #region Data

        private String       directory  = default!;
        private RoamingHub?  hub;

        #endregion

        #region SetUp / TearDown

        [SetUp]
        public void MakeADirectory()
        {
            directory = TestRoamingHubs.TemporaryDirectory("partners");
        }

        [TearDown]
        public async Task StopAndRemove()
        {

            if (hub is not null)
                await hub.DisposeAsync();

            hub = null;

            TestRoamingHubs.Remove(directory);

        }

        #endregion


        #region (private) AHubThatLetsPartnersIn(Enabled = true)

        private async Task<RoamingHub> AHubThatLetsPartnersIn(Boolean Enabled = true)
        {

            var configuration = TestRoamingHubs.Offline;

            // Both versions that go over a WebSocket or SSH and the hub speaks.
            configuration.Add(new JProperty("ocpi", new JObject(
                                  new JProperty("versions", new JArray("2.2.1", "2.3.0"))
                              )));

            configuration.Add(new JProperty("webSocketServer", new JObject(
                                  new JProperty("enabled",               Enabled),
                                  new JProperty("address",               "127.0.0.1"),
                                  new JProperty("port",                  TestPorts.Free().ToUInt16()),
                                  new JProperty("clientAuthentication",  new JArray("httpAuthWithoutTLS"))
                              )));

            hub = TestRoamingHubs.New(directory, configuration);

            await hub.Start();

            Assert.That(hub.OCPIServer.Running, Is.EqualTo(Enabled), "The WebSocket server of OCPI does not listen as the file says.");

            return hub;

        }

        #endregion

        #region (private static) ConnectAs(Hub, Login, Password, Subprotocol)

        private static async Task<(WebSocketClient Client, HTTPResponse Response)> ConnectAs(RoamingHub  Hub,
                                                                                             String      Login,
                                                                                             String      Password,
                                                                                             String      Subprotocol)
        {

            var client = new WebSocketClient(
                             URL.Parse($"ws://127.0.0.1:{Hub.OCPIServer.Settings.TCPPort}/{Login}"),
                             HTTPAuthentication:     HTTPBasicAuthentication.Create(Login, Password),
                             SecWebSocketProtocols:  [ Subprotocol ]
                         );

            var (_, response) = await client.Connect(MaxNumberOfRetries: 0);

            return (client, response);

        }

        #endregion

        #region (private static) APartnerThatConnects(Hub, Login, Password, Type, Version)

        private static String APartnerThatConnects(RoamingHub  Hub,
                                                   String      Login,
                                                   String      Password,
                                                   String      Type,
                                                   String      Version = "2.2.1")
        {

            Assert.That(Hub.OCPIServer.Logins.TrySetPasswordAuthentication(User_Id.Parse(Login), Password, null, I18NString.Create("tests"), out var error),
                        Is.True, error);

            Assert.That(Hub.Connections.TryAddConnection(I18NString.Create($"A {Type}, connecting"),
                                                         URL.Parse($"ws://127.0.0.1:{Hub.OCPIServer.Settings.TCPPort}/{Login}"),
                                                         Type, true, null, null,
                                                         out var inbound, out error,
                                                         Inbound:      true,
                                                         OCPIVersion:  Version),
                        Is.True, error);

            return inbound!;

        }

        #endregion

        #region (private) SignedInAs(Name, Role)

        private async Task<HttpClient> SignedInAs(String  Name,
                                                  String  Role)
        {

            var password = "correct-horse-battery-" + Guid.NewGuid().ToString("N")[..8];

            Assert.That(hub!.ExtAPI.TryGetOrganization(Organization_Id.Parse(RoamingHub.DefaultOrganization), out var organization) &&
                        organization is Organization, Is.True, "the hub's organization is not there");

            var account = await hub.ExtAPI.CreateUser(
                                    User_Id.Parse(Name),
                                    I18NString.Create(Languages.en, Name),
                                    SimpleEMailAddress.Parse($"{Name}@localhost"),
                                    User2OrganizationEdgeLabel.IsMember,
                                    (Organization) organization!,
                                    Password:                  password,
                                    SkipDefaultNotifications:  true,
                                    SkipNewUserEMail:          true,
                                    SkipNewUserNotifications:  true,
                                    AcceptedEULA:              DateTimeOffset.UtcNow.AddSeconds(-1),
                                    IsAuthenticated:           true
                                );

            Assert.That(account,                                                              Is.Not.Null, $"the account '{Name}' was not made");
            Assert.That(hub.ExtAPI.TryGetUser(User_Id.Parse(Name), out var stored),           Is.True);
            Assert.That(hub.ExtAPI.TryGetUserGroup(UserGroup_Id.Parse(Role), out var group),  Is.True, $"the hub has no group '{Role}'");

            var joined = await hub.ExtAPI.AddUserToUserGroup((User) stored!, User2UserGroupEdgeLabel.IsMember, (UserGroup) group!);

            Assert.That(joined.IsSuccess, Is.True, $"'{Name}' could not be put in '{Role}'");

            var client = new HttpClient {
                             BaseAddress  = new Uri($"http://127.0.0.1:{hub.HTTPPort}/"),
                             Timeout      = TimeSpan.FromSeconds(30)
                         };

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                                                             "Basic",
                                                             Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Name}:{password}"))
                                                         );

            return client;

        }

        #endregion

        #region (private static) Until(Condition)

        private static async Task<Boolean> Until(Func<Boolean> Condition)
        {

            var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(10);

            while (!Condition())
            {

                if (DateTimeOffset.UtcNow > deadline)
                    return false;

                await Task.Delay(TimeSpan.FromMilliseconds(25));

            }

            return true;

        }

        #endregion


        #region TheSection_ComesBackAsItWasWritten()

        /// <summary>
        /// The "webSocketServer" section of a hub is read with the others, and
        /// written back as it was.
        /// </summary>
        [Test]
        public void TheSection_ComesBackAsItWasWritten()
        {

            var written = new JObject(
                              new JProperty("webSocketServer", new JObject(
                                  new JProperty("enabled",               true),
                                  new JProperty("port",                  4711),
                                  new JProperty("clientAuthentication",  new JArray("tlsClientCertificate")),
                                  new JProperty("ssh",                   new JObject(new JProperty("enabled", true)))
                              ))
                          );

            Assert.That(RoamingHubConfiguration.TryParse(written, out var configuration, out var error), Is.True, error);

            Assert.Multiple(() => {
                Assert.That(configuration!.IsEmpty,                       Is.False);
                Assert.That(configuration.WebSocketServer?.IsEnabled,     Is.True);
                Assert.That(configuration.WebSocketServer?.TakesSSH,      Is.True);
                Assert.That(configuration.WebSocketServer?.TCPPort,       Is.EqualTo(IPPort.Parse(4711)));
                Assert.That(configuration.ToJSON().ToString(),            Is.EqualTo(written.ToString()));
            });

        }

        #endregion

        #region TheSection_IsRefused_WhereItIsWrong(Section, Says)

        [TestCase("""{ "webSocketServer": "on" }""",                                   "must be a JSON object")]
        [TestCase("""{ "webSocketServer": { "clientAuthentication": [ "ssh" ] } }""",  "no way a client may authenticate")]
        [TestCase("""{ "webSocketServer": { "port": "here" } }""",                     "webSocketServer")]
        public void TheSection_IsRefused_WhereItIsWrong(String  Section,
                                                        String  Says)
        {

            Assert.That(RoamingHubConfiguration.TryParse(JObject.Parse(Section), out _, out var error), Is.False);
            Assert.That(error, Does.Contain(Says));

        }

        #endregion

        #region AHub_ThatSaysNothing_DoesNotListen_AtItsOwnPort_ForTheVersionsItSpeaks()

        /// <summary>
        /// A hub whose file says nothing of the server does not listen; its port
        /// is 2357, beside the web interface's, and it would speak the versions
        /// of OCPI this hub speaks that go over a WebSocket.
        /// </summary>
        [Test]
        public async Task AHub_ThatSaysNothing_DoesNotListen_AtItsOwnPort_ForTheVersionsItSpeaks()
        {

            hub = TestRoamingHubs.New(directory, TestRoamingHubs.Offline);

            await hub.Start();

            Assert.Multiple(() => {
                Assert.That(hub.OCPIServer.Running,              Is.False);
                Assert.That(hub.OCPIServer.Settings.TCPPort,     Is.EqualTo(RoamingHub.DefaultWebSocketPort));
                Assert.That(RoamingHub.DefaultWebSocketPort,     Is.Not.EqualTo(RoamingHub.DefaultHTTPPort));
                Assert.That(hub.OCPIServer.Protocol.SshSubsystem, Is.EqualTo(OCPIWireNames.SshSubsystem));
                Assert.That(hub.OCPIServer.Protocol.Versions,    Is.EqualTo(hub.OCPIVersions.Select(version => version.Label).Where(OCPIWireNames.Versions.Contains).ToArray()));
                Assert.That(hub.OCPIServer.Protocol.Versions,    Is.Not.Empty);
                Assert.That(hub.ConnectionsResource,             Is.EqualTo(HubAccess.Partners));
            });

        }

        #endregion

        #region APartner_ThatIsWrittenDown_IsLetIn_OverTheSubprotocolOfItsVersion(Type)

        /// <summary>
        /// A CPO and an EMSP written down as connections that come in, with a
        /// login, get in over the subprotocol of their version of OCPI, and are
        /// connected.
        /// </summary>
        [TestCase("CPO")]
        [TestCase("EMSP")]
        public async Task APartner_ThatIsWrittenDown_IsLetIn_OverTheSubprotocolOfItsVersion(String Type)
        {

            var hub      = await AHubThatLetsPartnersIn();
            var password = RandomExtensions.RandomString(32);
            var inbound  = APartnerThatConnects(hub, "partner01", password, Type);

            var (client, response) = await ConnectAs(hub, "partner01", password, OCPIWireNames.SubprotocolOf("2.2.1"));

            try
            {

                Assert.That(response.HTTPStatusCode, Is.EqualTo(HTTPStatusCode.SwitchingProtocols));

                Assert.That(await Until(() => hub.ConnectionStates.GetValueOrDefault(inbound)?.Status == ConnectionStatus.Connected),
                            Is.True, $"The {Type} got in, and its connection is not up.");

                Assert.That(hub.OCPIServer.ConnectedIn, Is.EqualTo(new[] { "partner01" }));

            }
            finally
            {
                await client.Close();
            }

        }

        #endregion

        #region APartner_DoesNotSignIn_OverOCPP()

        /// <summary>
        /// A partner gets in over OCPI, and not over OCPP.
        /// </summary>
        [Test]
        public async Task APartner_DoesNotSignIn_OverOCPP()
        {

            var hub      = await AHubThatLetsPartnersIn();
            var password = RandomExtensions.RandomString(32);

            APartnerThatConnects(hub, "partner02", password, "CPO");

            foreach (var subprotocol in new[] { "ocpp2.1", "ocpp1.6" })
            {

                var (client, response) = await ConnectAs(hub, "partner02", password, subprotocol);

                try
                {
                    Assert.That(response.HTTPStatusCode, Is.Not.EqualTo(HTTPStatusCode.SwitchingProtocols), $"The partner got in over {subprotocol}.");
                }
                finally
                {
                    await client.Close();
                }

            }

        }

        #endregion

        #region ALogin_ThatIsNoPartnerThatConnects_IsTurnedAway()

        /// <summary>
        /// A login no connection comes under is turned away.
        /// </summary>
        [Test]
        public async Task ALogin_ThatIsNoPartnerThatConnects_IsTurnedAway()
        {

            var hub      = await AHubThatLetsPartnersIn();
            var password = RandomExtensions.RandomString(32);

            Assert.That(hub.OCPIServer.Logins.TrySetPasswordAuthentication(User_Id.Parse("partner03"), password, null, I18NString.Create("tests"), out var error),
                        Is.True, error);

            var (client, response) = await ConnectAs(hub, "partner03", password, OCPIWireNames.SubprotocolOf("2.2.1"));

            try
            {
                Assert.That(response.HTTPStatusCode, Is.Not.EqualTo(HTTPStatusCode.SwitchingProtocols));
            }
            finally
            {
                await client.Close();
            }

        }

        #endregion

        #region AConnectionOfAnotherKind_IsNoConnectionOfAHub()

        /// <summary>
        /// A hub's connections are CPOs and EMSPs, over OCPI: a CSMS is no
        /// connection of a hub.
        /// </summary>
        [Test]
        public async Task AConnectionOfAnotherKind_IsNoConnectionOfAHub()
        {

            hub = TestRoamingHubs.New(directory, TestRoamingHubs.Offline);

            await hub.Start();

            Assert.That(hub.Connections.TryAddConnection(I18NString.Create("A CSMS"),
                                                         URL.Parse("wss://csms.example.org/hub"),
                                                         "CSMS", true, null, null,
                                                         out _, out var error),
                        Is.False);

            Assert.That(error, Is.Not.Null);

        }

        #endregion

        #region APartnerTheHubConnectsTo_IsNamedByItsParty()

        /// <summary>
        /// A partner the hub connects to does not say who it is: the connection
        /// names its party, and that is who speaks OCPI over the line.
        /// </summary>
        [Test]
        public void APartnerTheHubConnectsTo_IsNamedByItsParty()
        {

            hub = TestRoamingHubs.New(directory, TestRoamingHubs.Offline);

            Assert.That(hub.Connections.TryAddConnection(I18NString.Create("A CPO"),
                                                         URL.Parse("wss://cpo.example.org/hub"),
                                                         "CPO", false, null, null,
                                                         out var id, out var error,
                                                         RemoteNodeId:  "DE-GEF",
                                                         OCPIVersion:   "2.3.0"),
                        Is.True, error);

            Assert.That(RoamingHub.PartyOf(hub.Connections.Connections.Single(connection => connection.Id == id)),
                        Is.EqualTo(new OCPIParty(Party_Idv3.Parse("DEGEF"), Role.CPO)));

        }

        #endregion

        #region (private) APartnerOnTheLine(Hub, Login, Version)

        /// <summary>
        /// A CPO, written down under the given login, connected to the hub over
        /// a WebSocket of the given version - as a networking node of OCPI of
        /// its own, which reaches the hub as "hub".
        /// </summary>
        private static async Task<OCPINetworkingNode> APartnerOnTheLine(RoamingHub  Hub,
                                                                        String      Login,
                                                                        String      Version)
        {

            var password  = RandomExtensions.RandomString(32);
            var inbound   = APartnerThatConnects(Hub, Login, password, "CPO", Version);

            var cpo       = new OCPINetworkingNode(NetworkingNode_Id.Parse(Login));

            var client    = new WWCPWebSocketClient(
                                cpo,
                                URL.Parse($"ws://127.0.0.1:{Hub.OCPIServer.Settings.TCPPort}/{Login}"),
                                HTTPAuthentication:     HTTPBasicAuthentication.Create(Login, password),
                                SecWebSocketProtocols:  [ OCPIWireNames.SubprotocolOf(Version) ],
                                DisableWebSocketPings:  true
                            );

            var response  = await cpo.ConnectWebSocketClient(client, HubOnTheLine);

            Assert.That(response.HTTPStatusCode, Is.EqualTo(HTTPStatusCode.SwitchingProtocols));

            Assert.That(await Until(() => Hub.ConnectionStates.GetValueOrDefault(inbound)?.Status == ConnectionStatus.Connected),
                        Is.True, "The CPO got in, and its connection is not up.");

            return cpo;

        }

        private static readonly NetworkingNode_Id HubOnTheLine = NetworkingNode_Id.Parse("hub");

        #endregion

        #region APartner_AsksTheHub_WhoIsOnIt_OverItsLine(Version)

        /// <summary>
        /// A CPO connected over a WebSocket asks the hub whom it knows - a
        /// GetClientInfos of its version - and is answered, as the party its
        /// login names.
        /// </summary>
        [TestCase("2.2.1")]
        [TestCase("2.3.0")]
        public async Task APartner_AsksTheHub_WhoIsOnIt_OverItsLine(String Version)
        {

            var hub  = await AHubThatLetsPartnersIn();
            var cpo  = await APartnerOnTheLine(hub, "DE-GEF", Version);

            if (Version == "2.2.1")
            {
                var answer = await V2_2_1.HubClientInfoMessages.SendGetClientInfos(cpo.Messaging, HubOnTheLine);
                Assert.That(answer.IsAnswer,          Is.True, answer.ToString());
                Assert.That(answer.Data!.TotalCount,  Is.EqualTo((UInt64) hub.Peers.Count()));
            }
            else
            {
                var answer = await V2_3_0.HubClientInfoMessages.SendGetClientInfos(cpo.Messaging, HubOnTheLine);
                Assert.That(answer.IsAnswer,          Is.True, answer.ToString());
                Assert.That(answer.Data!.TotalCount,  Is.EqualTo((UInt64) hub.Peers.Count()));
            }

            var line = hub.OCPINetworkingNode.Messaging.LineTo(NetworkingNode_Id.Parse("DE-GEF"));

            Assert.That(line,                                     Is.Not.Null, "The hub has the CPO's line.");
            Assert.That(hub.PartnerConnectionOf(line!)?.InboundName,  Is.EqualTo("DE-GEF"));
            Assert.That(RoamingHub.PartyOf(hub.PartnerConnectionOf(line!)!),
                        Is.EqualTo(new OCPIParty(Party_Idv3.Parse("DEGEF"), Role.CPO)));

        }

        #endregion

        #region APartner_WhoseNameIsNoParty_IsRefused()

        /// <summary>
        /// A partner whose login names no OCPI party is let in - it is written
        /// down -, but nothing it asks over OCPI is answered.
        /// </summary>
        [Test]
        public async Task APartner_WhoseNameIsNoParty_IsRefused()
        {

            var hub     = await AHubThatLetsPartnersIn();
            var cpo     = await APartnerOnTheLine(hub, "partner01", "2.3.0");

            var result  = await V2_3_0.HubClientInfoMessages.SendGetClientInfos(cpo.Messaging, HubOnTheLine);

            Assert.That(result.ErrorCode, Is.EqualTo(OCPIFrameErrors.SecurityError), result.ToString());

        }

        #endregion

        #region TheHub_TellsAPartner_OverItsLine()

        /// <summary>
        /// The hub tells a CPO connected over a WebSocket what became of another
        /// party - a PutClientInfo -, and the CPO takes it from the hub.
        /// </summary>
        [Test]
        public async Task TheHub_TellsAPartner_OverItsLine()
        {

            var hub   = await AHubThatLetsPartnersIn();
            var cpo   = await APartnerOnTheLine(hub, "DE-GEF", "2.3.0");
            var told  = new List<V2_3_0.ClientInfo>();

            cpo.Messaging.PartyOf = line => new OCPIParty(Party_Idv3.Parse("DEHUB"), Role.HUB);

            V2_3_0.HubClientInfoMessages.OnPutClientInfo(cpo.Messaging, (request, clientInfo, cancellationToken) => {
                lock (told)
                    told.Add(clientInfo);
                return Task.FromResult(OCPIReply.Answer());
            });

            var now      = DateTimeOffset.UtcNow;
            var problem  = await hub.OCPIVersions.First(version => version.Label == "2.3.0").
                                     PushClientInfoOverTheLine(hub.OCPINetworkingNode.Messaging,
                                                               NetworkingNode_Id.Parse("DE-GEF"),
                                                               new PeerPresence(Party_Idv3.Parse("NLABC"), Role.EMSP, PeerStatus.OFFLINE, true, now, now));

            Assert.That(problem, Is.Null);

            Assert.That(told.Single().PartyId.ToString(),  Is.EqualTo("ABC"));
            Assert.That(told.Single().Status,              Is.EqualTo(V2_3_0.ConnectionStatus.OFFLINE));
            Assert.That(told.Single().Role,                Is.EqualTo(Role.EMSP));

        }

        #endregion

        #region APartner_IsHeldToItsRights_InWhatItAsks_AndWhatItIsTold()

        /// <summary>
        /// What a partner asks over its line, and what the hub tells it, is
        /// what the rights profile of its login allows - "full" where it says
        /// nothing, the hub's "readOnly" reads and changes nothing, and a
        /// profile of the node's own that allows nothing refuses both ways -,
        /// from the next message on.
        /// </summary>
        [Test]
        public async Task APartner_IsHeldToItsRights_InWhatItAsks_AndWhatItIsTold()
        {

            var hub     = await AHubThatLetsPartnersIn();
            var cpo     = await APartnerOnTheLine(hub, "DE-GEF", "2.3.0");
            var login   = User_Id.Parse("DE-GEF");
            var logins  = hub.OCPIServer.Logins;
            var now     = DateTimeOffset.UtcNow;

            cpo.Messaging.PartyOf = line => new OCPIParty(Party_Idv3.Parse("DEHUB"), Role.HUB);
            V2_3_0.HubClientInfoMessages.OnPutClientInfo(cpo.Messaging, (request, clientInfo, cancellationToken) => Task.FromResult(OCPIReply.Answer()));

            Task<String?> Tell()
                => hub.OCPIVersions.First(version => version.Label == "2.3.0").
                       PushClientInfoOverTheLine(hub.OCPINetworkingNode.Messaging,
                                                 NetworkingNode_Id.Parse("DE-GEF"),
                                                 new PeerPresence(Party_Idv3.Parse("NLABC"), Role.EMSP, PeerStatus.OFFLINE, true, now, now));

            Assert.That(logins.GetRightsProfile(ConnectionUse.OCPI, "readOnly"), Is.Not.Null, "The hub's preset is not written.");

            Assert.That(logins.TrySetRights(login, ConnectionUse.OCPI, "readOnly", out var error, out _), Is.True, error);

            var asked = await V2_3_0.HubClientInfoMessages.SendGetClientInfos(cpo.Messaging, HubOnTheLine);

            Assert.Multiple(async () => {
                Assert.That(asked.IsAnswer,  Is.True, asked.ToString());
                Assert.That(await Tell(),    Is.Null, "A read-only partner is told everything.");
            });

            Assert.That(RightsProfile.TryCreate("nothing", "Nothing", ConnectionUse.OCPI, [], [], null, out var nothing, out error), Is.True, error);
            Assert.That(logins.TryAddOrUpdateRightsProfile(nothing!, out error, out _), Is.True, error);
            Assert.That(logins.TrySetRights(login, ConnectionUse.OCPI, "nothing", out error, out _), Is.True, error);

            var refused = await V2_3_0.HubClientInfoMessages.SendGetClientInfos(cpo.Messaging, HubOnTheLine);
            var told    = await Tell();

            Assert.Multiple(() => {
                Assert.That(refused.ErrorCode,  Is.EqualTo(OCPIFrameErrors.SecurityError), refused.ToString());
                Assert.That(told,               Does.Contain("hubclientinfo:edit"));
            });

        }

        #endregion

        #region TheRights_OfThePartners_AreAtTheResourcePartners()

        /// <summary>
        /// The rights profiles, and the rights and protocols of a login, are read
        /// with the logins and changed by an administrator, not a viewer; a
        /// profile that is named is not removed.
        /// </summary>
        [Test]
        public async Task TheRights_OfThePartners_AreAtTheResourcePartners()
        {

            var hub     = await AHubThatLetsPartnersIn();
            var viewer  = await SignedInAs("viewer02", "viewer");
            var admin   = await SignedInAs("admin02",  "systemadmin");
            var root    = "api/v1/configuration/ocpi-server/";

            APartnerThatConnects(hub, "cpo02", RandomExtensions.RandomString(32), "CPO");

            static StringContent Body(String JSON)
                => new (JSON, Encoding.UTF8, "application/json");

            var read     = JObject.Parse(await (await viewer.GetAsync(root + "logins")).Content.ReadAsStringAsync());

            Assert.Multiple(() => {
                Assert.That(read["protocols"]?.ToObject<String[]>(),                                            Is.EqualTo(new[] { "OCPI" }));
                Assert.That(read["rightsProfiles"]?.Select(profile => profile["id"]?.Value<String>()).ToArray(), Is.EqualTo(new[] { "full", "readOnly" }));
            });

            var byTheViewer  = await viewer.PutAsync(root + "logins/cpo02/rights",    Body("""{ "rights": { "OCPI": "readOnly" } }"""));
            var byTheAdmin   = await admin. PutAsync(root + "logins/cpo02/rights",    Body("""{ "rights": { "OCPI": "readOnly" } }"""));
            var protocols    = await admin. PutAsync(root + "logins/cpo02/protocols", Body("""{ "protocols": [ "OCPI" ] }"""));
            var unknown      = await admin. PutAsync(root + "logins/cpo02/rights",    Body("""{ "rights": { "OCPI": "nothing" } }"""));
            var made         = await admin. PostAsync(root + "rights",                Body("""{ "id": "readMore", "protocol": "OCPI", "inbound": [ "GetClientInfos" ], "outbound": [ "*" ] }"""));
            var named        = await admin. DeleteAsync(root + "rights/OCPI/readOnly");

            Assert.Multiple(async () => {
                Assert.That(byTheViewer.StatusCode,          Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(byTheAdmin. IsSuccessStatusCode,  Is.True, await byTheAdmin.Content.ReadAsStringAsync());
                Assert.That(protocols.  IsSuccessStatusCode,  Is.True, await protocols.Content.ReadAsStringAsync());
                Assert.That(unknown.    StatusCode,          Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That(made.       IsSuccessStatusCode,  Is.True, await made.Content.ReadAsStringAsync());
                Assert.That(named.      StatusCode,          Is.EqualTo(HttpStatusCode.Conflict));
            });

            Assert.That(hub.OCPIServer.Logins.TryGet(User_Id.Parse("cpo02"), out var cpo02), Is.True);

            Assert.Multiple(() => {
                Assert.That(cpo02!.Rights?[ConnectionUse.OCPI],                                         Is.EqualTo("readOnly"));
                Assert.That(cpo02.Protocols,                                                            Is.EquivalentTo(new[] { ConnectionUse.OCPI }));
                Assert.That(hub.OCPIServer.Logins.GetRightsProfile(ConnectionUse.OCPI, "readMore"),    Is.Not.Null);
            });

        }

        #endregion

        #region TheServer_ItsLoginsAndTheConnections_AreAtTheResourcePartners()

        /// <summary>
        /// GET of the server says it as it is, and who is connected; a viewer
        /// reads it, its logins and the connections, and changes none of them;
        /// an administrator does.
        /// </summary>
        [Test]
        public async Task TheServer_ItsLoginsAndTheConnections_AreAtTheResourcePartners()
        {

            var hub     = await AHubThatLetsPartnersIn();
            var viewer  = await SignedInAs("viewer01", "viewer");
            var admin   = await SignedInAs("admin01",  "systemadmin");

            var server  = await viewer.GetAsync("api/v1/configuration/ocpi-server");

            Assert.That(server.StatusCode, Is.EqualTo(HttpStatusCode.OK), await server.Content.ReadAsStringAsync());

            var json    = JObject.Parse(await server.Content.ReadAsStringAsync());

            Assert.Multiple(() => {
                Assert.That(json["protocol"]?.Value<String>(),            Is.EqualTo("OCPI"));
                Assert.That(json["section"]?.Value<String>(),             Is.EqualTo("webSocketServer"));
                Assert.That(json["state"]?["running"]?.Value<Boolean>(),  Is.True);
                Assert.That(json["connected"]?.Count(),                   Is.Zero);
            });

            var logins       = await viewer.GetAsync("api/v1/configuration/ocpi-server/logins");
            var connections  = await viewer.GetAsync("api/v1/configuration/connections");

            Assert.Multiple(() => {
                Assert.That(logins.StatusCode,       Is.EqualTo(HttpStatusCode.OK));
                Assert.That(connections.StatusCode,  Is.EqualTo(HttpStatusCode.OK));
            });

            var aPartner = new JObject(
                               new JProperty("description",  new JObject(new JProperty("en", "CPO 01"))),
                               new JProperty("url",          $"ws://127.0.0.1:{hub.OCPIServer.Settings.TCPPort}/cpo01"),
                               new JProperty("connectionType", "CPO"),
                               new JProperty("inbound",      true),
                               new JProperty("ocpiVersion",  "2.2.1"),
                               new JProperty("autoConnect",  true)
                           ).ToString();

            var byTheViewer  = await viewer.PostAsync("api/v1/configuration/connections", new StringContent(aPartner, Encoding.UTF8, "application/json"));
            var byTheAdmin   = await admin. PostAsync("api/v1/configuration/connections", new StringContent(aPartner, Encoding.UTF8, "application/json"));

            Assert.Multiple(async () => {
                Assert.That(byTheViewer.StatusCode,  Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(byTheAdmin. IsSuccessStatusCode, Is.True, await byTheAdmin.Content.ReadAsStringAsync());
            });

            Assert.That(hub.Connections.Connections.Any(entry => entry.Inbound && entry.InboundName == "cpo01" && entry.OCPIVersion == "2.2.1"),
                        Is.True, "The administrator's partner is not written down.");

        }

        #endregion

        #region TheCommandPartners_SaysTheServerAndWhoConnects()

        /// <summary>
        /// "partners" says where the server listens, and every partner that
        /// connects with what it signs in with.
        /// </summary>
        [Test]
        public async Task TheCommandPartners_SaysTheServerAndWhoConnects()
        {

            var hub      = await AHubThatLetsPartnersIn();

            APartnerThatConnects(hub, "emsp01", RandomExtensions.RandomString(32), "EMSP");

            using var cli  = new HubCLI(hub);
            var lines      = await cli.Execute(PartnersCommand.CommandName);

            Assert.Multiple(() => {
                Assert.That(lines[0],                     Does.Contain($"listens at port {hub.OCPIServer.Settings.TCPPort?.ToUInt16()}"));
                Assert.That(lines[1],                     Is.EqualTo("OCPI is not served over SSH."));
                Assert.That(String.Join("\n", lines),     Does.Contain("emsp01  EMSP  on  not connected"));
                Assert.That(String.Join("\n", lines),     Does.Contain("signs in with a password"));
            });

        }

        #endregion

    }

}
