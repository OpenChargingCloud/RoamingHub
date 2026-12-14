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

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Hermod.HTTP;

using cloud.charging.open.protocols.WWCP.POI;
using cloud.charging.open.protocols.WWCP.Node.TestKit;
using cloud.charging.open.RoamingHub.CommandLine;
using cloud.charging.open.RoamingHub.Configuration;

#endregion

namespace cloud.charging.open.RoamingHub.Tests
{

    /// <summary>
    /// Whose pushed commits a roaming network several make takes (POI3-ISSUES.md, task "commit pushes between hubs", part
    /// 2, step 2): the hub of the fixture makes QA, and its "poi" section names the peer DE-HBB_HUB for it; another hub
    /// holds the keys of its operator as well, and pushes what it commits there - taken only while it shows the token of
    /// that peer.
    /// </summary>
    [TestFixture]
    public class CommitPushTests : ARoamingHubTests
    {

        #region Data

        private const String NamedPeer = "DE-HBB_HUB";

        private readonly List<(RoamingHub Hub, String Directory)> others = [];

        #endregion

        #region Configuration

        protected override JObject Configuration
        {
            get
            {

                var configuration = TestRoamingHubs.Offline;

                configuration.Add(POIConfiguration.SectionName,
                                  new JObject(new JProperty(POIConfiguration.PushesFromName,
                                                            new JObject(new JProperty("QA", new JArray(NamedPeer))))));

                return configuration;

            }
        }

        #endregion

        #region (helper) AnotherHub() / StopTheOthers() / HistoryOf(Hub, Id) / URLOf(Hub, Id) / Until(Condition)

        private async Task<RoamingHub> AnotherHub()
        {

            var directory  = TestRoamingHubs.TemporaryDirectory("pushing");
            var hub        = await TestPorts.StartedOnFreshPorts(() => TestRoamingHubs.New(directory, TestRoamingHubs.Offline));

            hub.LooksWhenTold = false;

            others.Add((hub, directory));

            return hub;

        }

        [TearDown]
        public async Task StopTheOthers()
        {

            foreach (var (hub, _) in others)
                await hub.DisposeAsync();

            foreach (var directory in others.Select(other => other.Directory).Distinct())
                TestRoamingHubs.Remove(directory);

            others.Clear();

        }

        private static RoamingNetworkHistory HistoryOf(RoamingHub Hub, String Id)
        {

            Assert.That(Hub.POI.TryGetRoamingNetworkHistory(RoamingNetwork_Id.Parse(Id), out var history), Is.True, $"'{Id}' is not served");

            return history!;

        }

        private static URL URLOf(RoamingHub Hub, String Id)

            => URL.Parse($"{Hub.WebInterfaceURL.ToString().TrimEnd('/')}/{RoamingHub.POIPathSegment}/RNs/{Id}");

        private static async Task<Boolean> Until(Func<Boolean> Condition, Int32 Seconds = 15)
        {

            for (var tries = 0; tries < Seconds * 20; tries++)
            {

                if (Condition())
                    return true;

                await Task.Delay(50);

            }

            return Condition();

        }

        #endregion

        #region (helper) AddPeer(Admin, PartyId)

        /// <summary>
        /// A peer added through the JSON API, the hub of another holder; its identification and the token this hub made up for it.
        /// </summary>
        private static async Task<(String Id, String Token)> AddPeer(HttpClient  Admin,
                                                                     String      PartyId)
        {

            var response  = await Admin.PostAsync("/api/v1/ocpi/partners",
                                                  JSONBody(new JProperty("version",      "2.2.1"),
                                                           new JProperty("countryCode",  "DE"),
                                                           new JProperty("partyId",      PartyId),
                                                           new JProperty("role",         "HUB"),
                                                           new JProperty("name",         $"Hub {PartyId}")));

            var text      = await response.Content.ReadAsStringAsync();

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), text);

            var answer    = JObject.Parse(text);

            return (answer.Value<String>("id")!, answer.Value<String>("ourToken")!);

        }

        #endregion


        #region ThePeersWhosePushesAreTakenAreReadAndWrittenAgain()

        [Test]
        public void ThePeersWhosePushesAreTakenAreReadAndWrittenAgain()
        {

            var section = new JObject(
                              new JProperty(POIConfiguration.PushesFromName, new JObject(
                                  new JProperty("QA",    new JArray("DE-HBB_HUB", "DE-HBC_HUB")),
                                  new JProperty("PROD",  new JArray("DE-HBB_HUB"))
                              ))
                          );

            Assert.That(RoamingHubConfiguration.TryParse(new JObject(new JProperty(POIConfiguration.SectionName, section)), out var configuration, out var error), Is.True, error);

            var poi = configuration!.POI!;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(poi.PushesFromOf(RoamingNetwork_Id.Parse("QA")),                                     Is.EqualTo(new[] { "DE-HBB_HUB", "DE-HBC_HUB" }));
                Assert.That(poi.PushesFromOf(RoamingNetwork_Id.Parse("PROD")),                                   Is.EqualTo(new[] { "DE-HBB_HUB" }));
                Assert.That(poi.PushesFromOf(RoamingNetwork_Id.Parse("TEST")),                                   Is.Empty, "anybody's, where it names none");
                Assert.That(JToken.DeepEquals(configuration.ToJSON()[POIConfiguration.SectionName], section),    Is.True);
                Assert.That(configuration.ToString(),                                                            Does.Contain("taking pushed commits of 'QA' from DE-HBB_HUB, DE-HBC_HUB only"));
                Assert.That(new POIConfiguration().EffectivePushesFrom,                                          Is.Empty);
            }

        }

        #endregion

        #region PeersWhosePushesAreTakenThatAreWrongAreNamed(Value, Said)

        [TestCase("[]",                                          "'poi.pushesFrom' must be a JSON object")]
        [TestCase("{ \"\": [ \"DE-HBB_HUB\" ] }",                "'poi.pushesFrom' names '', which is no identification of a roaming network")]
        [TestCase("{ \"QA\": [] }",                              "'poi.pushesFrom.QA' names no peer")]
        [TestCase("{ \"QA\": \"DE-HBB_HUB\" }",                  "'poi.pushesFrom.QA' must be an array")]
        [TestCase("{ \"QA\": [ \"DE HBB\" ] }",                  "'poi.pushesFrom.QA' names 'DE HBB', which is no identification of a peer")]
        [TestCase("{ \"QA\": [ \"DE-HBB_HUB\", \"DE-HBB_HUB\" ] }", "'poi.pushesFrom.QA' names the peer 'DE-HBB_HUB' twice")]
        public void PeersWhosePushesAreTakenThatAreWrongAreNamed(String Value, String Said)
        {

            var json = new JObject(new JProperty(POIConfiguration.SectionName, new JObject(new JProperty(POIConfiguration.PushesFromName, JToken.Parse(Value)))));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(RoamingHubConfiguration.TryParse(json, out _, out var error), Is.False);
                Assert.That(error,                                                         Does.Contain(Said));
            }

        }

        #endregion

        #region ThePushesOfAHolderAreTakenOnlyWhileItShowsTheTokenOfAPeerNamed()

        /// <summary>
        /// The other hub holds the keys of the operator of QA as well, and pushes what it commits. Without a token, and with
        /// the token of a peer not named, its pushes are refused, and the log says why; with the token of the peer named,
        /// set at the other hub while it runs, they are taken. The token is kept beside its copies, not in its configuration
        /// file, and nowhere read back.
        /// </summary>
        [Test]
        public async Task ThePushesOfAHolderAreTakenOnlyWhileItShowsTheTokenOfAPeerNamed()
        {

            var id                 = RoamingNetwork_Id.Parse("QA");

            Assert.That(RoamingHub.CreateRoamingNetwork(id).Success,  Is.True);

            using var admin        = await SignedIn();

            var (namedId, named)   = await AddPeer(admin, "HBB");
            var (otherId, other)   = await AddPeer(admin, "HBC");

            Assert.That(namedId,  Is.EqualTo(NamedPeer), "the peer the configuration names");

            #region The other hub follows QA, and is admitted as a holder

            var second             = await AnotherHub();
            var beta               = second.NetworkOperator.Holder!;

            var anchor             = HistoryOf(RoamingHub, "QA").Head.RoamingNetwork;
            var following          = await second.FollowRoamingNetwork(anchor.CreateTrustAnchor(anchor.Operator!.KeyStatement!, URLOf(RoamingHub, "QA")).ToQRCode());

            Assert.That(following.Status,  Is.EqualTo(RoamingNetworkFollowingStatus.Synchronized), following.Message);

            var asked              = await second.    JoinRoamingNetworkOperator(id);
            var admitted           = await RoamingHub.AdmitShareholder(id, beta);
            var proved             = await second.    JoinRoamingNetworkOperator(id);

            Assert.That(asked.   Status,  Is.EqualTo(ShareholderChangeStatus.Waiting),    asked.   Message);
            Assert.That(admitted.Status,  Is.EqualTo(ShareholderChangeStatus.Waiting),    admitted.Message);
            Assert.That(proved.  Status,  Is.EqualTo(ShareholderChangeStatus.Committed),  proved.  Message);

            Assert.That(await Until(() => HistoryOf(second, "QA").Head.Commit.Id == HistoryOf(RoamingHub, "QA").Head.Commit.Id),
                        Is.True, second.FollowedRoamingNetworks.FirstOrDefault()?.Error ?? "the copy did not catch up");

            await second.AdvanceShareholders();

            #endregion

            IReadOnlyList<String> Said()
                => [ .. RoamingHub.Log.Recent(500, Tag: "push").Select(entry => entry.Message) ];

            async Task<RoamingNetworkCommit> CommittedThere()
            {
                await second.RotateNetworkOperatorKeyEverywhere(POIKeyKind.Signing);
                return HistoryOf(second, "QA").Head.Commit;
            }

            Boolean TakenHere(RoamingNetworkCommit Commit)
                => HistoryOf(RoamingHub, "QA").TryGetCommit(Commit.Id, out _);

            #region Without a token: refused

            var withoutToken       = await CommittedThere();
            var refusedAnonymous   = await Until(() => Said().Any(said => said.Contains("was refused to push") && said.Contains("it showed no token")));
            var notTaken           = !TakenHere(withoutToken);

            #endregion

            #region With the token of a peer not named: refused

            var server             = $"{RoamingHub.WebInterfaceURL.ToString().TrimEnd('/')}/{RoamingHub.POIPathSegment}";
            var setOther           = await second.SetPushToken(URLOf(RoamingHub, "QA").ToString(), other);
            var refusedOther       = await Until(() => Said().Any(said => said.Contains($"The peer '{otherId}' was refused to push") && said.Contains("none of those named")));
            var stillNotTaken      = !TakenHere(withoutToken);

            #endregion

            #region With the token of the peer named: taken, also what was refused before

            var setNamed           = await second.SetPushToken(server, named);
            var takenNow           = await Until(() => TakenHere(withoutToken));
            var withToken          = await CommittedThere();
            var takenAtOnce        = await Until(() => TakenHere(withToken));

            #endregion

            #region Shown, and kept where nothing is read back

            using var pushes       = await admin.GetAsync("/api/v1/poi/pushes");
            var pushesJSON         = JObject.Parse(await pushes.Content.ReadAsStringAsync());

            var atSecond           = second.CommitPushesOf(id);
            var tokenFile          = File.ReadAllText(Path.Combine(second.POIDirectory, RoamingHub.PushTokensFileName));
            var configurationFile  = File.Exists(second.ConfigFile.Path) ? File.ReadAllText(second.ConfigFile.Path) : "";

            String[] listed;

            using (var cli = new HubCLI(second))
                listed = await cli.Execute("roamingNetworks pushes");

            String[] listedHere;

            using (var cli = new HubCLI(RoamingHub))
                listedHere = await cli.Execute("roamingNetworks");

            #endregion

            using (Assert.EnterMultipleScope())
            {

                Assert.That(refusedAnonymous,                                                    Is.True,  String.Join(Environment.NewLine, Said()));
                Assert.That(notTaken,                                                            Is.True,  "taken without a token");

                Assert.That(setOther.Success,                                                    Is.True,  setOther.Message);
                Assert.That(refusedOther,                                                        Is.True,  String.Join(Environment.NewLine, Said()));
                Assert.That(stillNotTaken,                                                       Is.True,  "taken with the token of a peer not named");

                Assert.That(setNamed.Success,                                                    Is.True,  setNamed.Message);
                Assert.That(setNamed.Message,                                                    Does.Contain($"at '{server}'"));
                Assert.That(takenNow,                                                            Is.True,  String.Join(Environment.NewLine, Said()));
                Assert.That(takenAtOnce,                                                         Is.True,  "a commit made with the token shown was not taken");

                Assert.That(pushes.StatusCode,                                                   Is.EqualTo(HttpStatusCode.OK));
                Assert.That(pushesJSON["pushes"]?["QA"]?["takes"]?.Value<Boolean>(),             Is.True);
                Assert.That(pushesJSON["pushes"]?["QA"]?["anybody"]?.Value<Boolean>(),           Is.False);
                Assert.That(pushesJSON["pushes"]?["QA"]?["from"]?.Values<String>(),              Is.EqualTo(new[] { NamedPeer }));
                Assert.That(pushesJSON["pushes"]?["QA"]?["unknown"],                             Is.Null, "the peer named is one of this hub");

                Assert.That(atSecond.FromAnybody,                                                Is.True,  "its configuration names no peers");
                Assert.That(second.PushTokenServers,                                             Is.EqualTo(new[] { server }));
                Assert.That(tokenFile,                                                           Does.Contain(named));
                Assert.That(tokenFile,                                                           Does.Not.Contain(other), "the token replaced is gone");
                Assert.That(configurationFile,                                                   Does.Not.Contain(named));
                Assert.That(String.Join(Environment.NewLine, listed),                            Does.Contain("QA  takes the commits pushed by anybody"));
                Assert.That(String.Join(Environment.NewLine, listed),                            Does.Contain($"This hub shows a token at {server}."));
                Assert.That(String.Join(Environment.NewLine, listed),                            Does.Not.Contain(named));
                Assert.That(String.Join(Environment.NewLine, listedHere),                        Does.Contain($"  pushed commits: it takes pushed commits from {NamedPeer} only"));
                Assert.That(Said().Concat(second.Log.Recent(500, Tag: "push").Select(entry => entry.Message)),
                            Has.None.Contains(named).And.None.Contains(other),
                            "a token is never said");

            }

        }

        #endregion

        #region ATokenRefusedThereIsLeftOutUntilItIsShownAgain()

        /// <summary>
        /// The other hub shows a token this hub does not know. That cost it the connection here altogether, also to follow;
        /// now it follows on without the token, says so, and shows it again after a while - refused again here - and at
        /// once when the token of the peer named is set.
        /// </summary>
        [Test]
        public async Task ATokenRefusedThereIsLeftOutUntilItIsShownAgain()
        {

            var id                 = RoamingNetwork_Id.Parse("QA");

            Assert.That(RoamingHub.CreateRoamingNetwork(id).Success,  Is.True);

            using var admin        = await SignedIn();

            var (_, named)         = await AddPeer(admin, "HBB");

            var second             = await AnotherHub();
            var server             = $"{RoamingHub.WebInterfaceURL.ToString().TrimEnd('/')}/{RoamingHub.POIPathSegment}";
            var unknown            = "token-of-no-peer-here-0123456789";

            IReadOnlyList<String> SaidThere()
                => [ .. second.Log.Recent(500, Tag: "push").Select(entry => entry.Message) ];

            IReadOnlyList<String> SaidHere()
                => [ .. RoamingHub.Log.Recent(500, Tag: "websocket").Select(entry => entry.Message) ];

            var set                = await second.SetPushToken(server, unknown);

            #region Followed without the token refused

            var anchor             = HistoryOf(RoamingHub, "QA").Head.RoamingNetwork;
            var following          = await second.FollowRoamingNetwork(anchor.CreateTrustAnchor(anchor.Operator!.KeyStatement!, URLOf(RoamingHub, "QA")).ToQRCode());

            var caughtUp           = await Until(() => second.POI.TryGetRoamingNetworkHistory(id, out var copy) &&
                                                       copy.Head.Commit.Id == HistoryOf(RoamingHub, "QA").Head.Commit.Id);
            var refusedHere        = SaidHere().Any(said => said.Contains("was refused the WebSocket") && said.Contains("its token is the token of no peer of this hub"));
            var leftOut            = second.RefusedPushTokens.ContainsKey(server);
            var saidThere          = SaidThere().Count(said => said.Contains($"The token set for '{server}' is refused there"));

            String[] listed;

            using (var cli = new HubCLI(second))
                listed = await cli.Execute("roamingNetworks pushes");

            #endregion

            #region Shown again after a while, and refused again

            second.PushTokenRetryAfter = TimeSpan.Zero;

            await second.AdvanceShareholders();

            var shownAgain         = SaidThere().Any(said => said.Contains($"The token set for '{server}', refused there since"));
            var refusedAgain       = await Until(() => SaidThere().Count(said => said.Contains($"The token set for '{server}' is refused there")) >= 2);

            second.PushTokenRetryAfter = TimeSpan.FromMinutes(10);

            #endregion

            #region The token of the peer named: shown at once, and taken

            var setNamed           = await second.SetPushToken(server, named);
            var takenHere          = await Until(() => SaidHere().Any(said => said.Contains($"The peer '{NamedPeer}' opened the WebSocket of the roaming network 'QA'")));
            var leftOutNoLonger    = !second.RefusedPushTokens.ContainsKey(server);
            var stillFollowed      = await Until(() => second.FollowedRoamingNetworks.Single().IsConnected);

            #endregion

            using (Assert.EnterMultipleScope())
            {

                Assert.That(set.Success,                                     Is.True,  set.Message);
                Assert.That(caughtUp,                                        Is.True,  second.FollowedRoamingNetworks.FirstOrDefault()?.Error ?? following.Message);
                Assert.That(refusedHere,                                     Is.True,  String.Join(Environment.NewLine, SaidHere()));
                Assert.That(leftOut,                                         Is.True,  "the token refused is not said to be refused");
                Assert.That(saidThere,                                       Is.EqualTo(1), String.Join(Environment.NewLine, SaidThere()));
                Assert.That(String.Join(Environment.NewLine, listed),        Does.Contain($"The token set for {server} is refused there since"));

                Assert.That(shownAgain,                                      Is.True,  String.Join(Environment.NewLine, SaidThere()));
                Assert.That(refusedAgain,                                    Is.True,  String.Join(Environment.NewLine, SaidThere()));

                Assert.That(setNamed.Success,                                Is.True,  setNamed.Message);
                Assert.That(takenHere,                                       Is.True,  String.Join(Environment.NewLine, SaidHere()));
                Assert.That(leftOutNoLonger,                                 Is.True,  "the token of the peer named is still left out");
                Assert.That(stillFollowed,                                   Is.True,  second.FollowedRoamingNetworks.Single().Error);

                Assert.That(SaidThere().Concat(SaidHere()).Concat(listed),   Has.None.Contains(unknown).And.None.Contains(named), "a token is never said");

            }

        }

        #endregion

        #region ATokenIsRefusedWhereItIsNone(URL, Token)

        [TestCase("ftp://hub-a.example/poi",       "secret")]
        [TestCase("https://hub-a.example/poi?x=1", "secret")]
        [TestCase("https://hub-a.example/poi",     "two words")]
        [TestCase("https://hub-a.example/poi",     "")]
        [TestCase("v3ry-s3cret-t0ken",             "v3ry-s3cret-t0ken")]
        public async Task ATokenIsRefusedWhereItIsNone(String URL, String Token)
        {

            var result = await RoamingHub.SetPushToken(URL, Token);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(result.Success,                Is.False);
                Assert.That(RoamingHub.PushTokenServers,   Is.Empty);
                Assert.That(result.Message,                Does.Not.Contain("secret").And.Not.Contain("s3cret"), "what was typed is said back");
            }

        }

        #endregion

    }

}
