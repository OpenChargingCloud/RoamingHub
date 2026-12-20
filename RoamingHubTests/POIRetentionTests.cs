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

using org.GraphDefined.Vanaheimr.Aegir;
using org.GraphDefined.Vanaheimr.Illias;

using Org.BouncyCastle.Crypto.Parameters;

using cloud.charging.open.protocols.WWCP;
using cloud.charging.open.protocols.WWCP.POI;
using cloud.charging.open.protocols.WWCP.Node.TestKit;
using cloud.charging.open.RoamingHub.Configuration;

using ChargingStationOperator  = cloud.charging.open.protocols.WWCP.POI.ChargingStationOperator;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.RoamingHub.Tests
{

    #region POIConfigurationTests

    /// <summary>
    /// The "poi" section of the configuration file: what the histories of the roaming networks keep, and whether the
    /// commits they drop are archived; the one sentence naming the field when it is wrong.
    /// </summary>
    [TestFixture]
    public class POIConfigurationTests
    {

        #region WithoutTheSectionTheDefaultsOfWWCPPOIHold()

        [Test]
        public void WithoutTheSectionTheDefaultsOfWWCPPOIHold()
        {

            Assert.That(RoamingHubConfiguration.TryParse([], out var configuration, out var error), Is.True, error);

            var poi       = configuration!.POI ?? new POIConfiguration();
            var defaults  = new RoamingNetworkHistoryRetention();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(configuration.POI,                                      Is.Null);
                Assert.That(poi.EffectiveRetention,                                 Is.EqualTo(defaults));
                Assert.That(poi.EffectiveArchive,                                   Is.True, "Archived, unless the file says not to.");
            }

        }

        #endregion

        #region AFullSectionIsReadAndWrittenAgain()

        [Test]
        public void AFullSectionIsReadAndWrittenAgain()
        {

            var section = new JObject(
                              new JProperty("retainCommits",              5000),
                              new JProperty("compactAfterLogEntries",     20000),
                              new JProperty("versionCheckpointInterval",  50),
                              new JProperty("recentVersions",             10),
                              new JProperty("archive",                    false)
                          );

            Assert.That(RoamingHubConfiguration.TryParse(new JObject(new JProperty(POIConfiguration.SectionName, section)), out var configuration, out var error), Is.True, error);

            var retention = configuration!.POI!.EffectiveRetention;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(retention.RetainCommits,                                Is.EqualTo(5000));
                Assert.That(retention.CompactAfterLogEntries,                       Is.EqualTo(20000));
                Assert.That(retention.VersionCheckpointInterval,                    Is.EqualTo(50));
                Assert.That(retention.RecentVersions,                               Is.EqualTo(10));
                Assert.That(configuration.POI.EffectiveArchive,                     Is.False);
                Assert.That(JToken.DeepEquals(configuration.ToJSON()[POIConfiguration.SectionName], section), Is.True);
                Assert.That(configuration.ToString(),                               Does.Contain("not archived"));
            }

        }

        #endregion

        #region AFieldThatIsWrongIsNamed(Field, Value, Said)

        [TestCase("retainCommits",           "-1",     "'poi.retainCommits' must be between 0 and")]
        [TestCase("compactAfterLogEntries",  "0",      "'poi.compactAfterLogEntries' must be between 1 and")]
        [TestCase("recentVersions",          "1.5",    "'poi.recentVersions' must be a whole number")]
        [TestCase("archive",                 "\"no\"", "'poi.archive'")]
        public void AFieldThatIsWrongIsNamed(String Field, String Value, String Said)
        {

            var json = new JObject(new JProperty(POIConfiguration.SectionName, new JObject(new JProperty(Field, JToken.Parse(Value)))));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(RoamingHubConfiguration.TryParse(json, out _, out var error), Is.False);
                Assert.That(error,                                                         Does.Contain(Said));
            }

        }

        #endregion

        #region ACompactionSectionIsReadAndWrittenAgain()

        [Test]
        public void ACompactionSectionIsReadAndWrittenAgain()
        {

            var keyA1    = POIPublicKey.From(POITests.NewKey(COSECurve.P256));
            var keyA2    = POIPublicKey.From(POITests.NewKey(COSECurve.P256));
            var keyB     = POIPublicKey.From(POITests.NewKey(COSECurve.P256));

            var section  = new JObject(
                               new JProperty(POIConfiguration.CompactionName, new JObject(
                                   new JProperty("requiredWitnesses", 2),
                                   new JProperty("witnesses", new JArray(
                                       new JObject(new JProperty("witness", "witness-a1.example"), new JProperty("organization", "A"), new JProperty("key", keyA1.ToJSON())),
                                       new JObject(new JProperty("witness", "witness-a2.example"), new JProperty("organization", "A"), new JProperty("key", keyA2.ToJSON())),
                                       new JObject(new JProperty("witness", "witness-b.example"),                                      new JProperty("key", keyB. ToJSON()))
                                   ))
                               ))
                           );

            Assert.That(RoamingHubConfiguration.TryParse(new JObject(new JProperty(POIConfiguration.SectionName, section)), out var configuration, out var error), Is.True, error);

            var witnesses = configuration!.POI!.EffectiveRetention.Witnesses;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(witnesses,                                              Is.Not.Null);
                Assert.That(witnesses!.Required,                                    Is.EqualTo(2));
                Assert.That(witnesses.Witnesses.Select(witness => witness.Key.Id),  Is.EqualTo(new[] { keyA1.Id, keyA2.Id, keyB.Id }));
                Assert.That(witnesses.Organizations,                                Is.EquivalentTo(new Dictionary<String, String> { ["witness-a1.example"] = "A", ["witness-a2.example"] = "A" }));
                Assert.That(configuration.POI.Compaction!.Organizations,            Is.EqualTo(2));
                Assert.That(JToken.DeepEquals(configuration.ToJSON()[POIConfiguration.SectionName], section), Is.True);
                Assert.That(configuration.ToString(),                               Does.Contain("compacted only to checkpoints signed by 2 of the 2 witness organizations named"));
            }

        }

        #endregion

        #region ACompactionSectionThatIsWrongIsNamed(Case, Said)

        [TestCase("no number",           "'poi.compaction.requiredWitnesses' is missing")]
        [TestCase("zero",                "'poi.compaction.requiredWitnesses' must be between 1 and")]
        [TestCase("no witnesses",        "'poi.compaction.witnesses' must be a JSON array of the trusted witnesses")]
        [TestCase("other field",         "'poi.compaction' says 'trustedWitnesses', which is none of")]
        [TestCase("no witness",          "'poi.compaction.witnesses[0].witness' is missing")]
        [TestCase("no key",              "'poi.compaction.witnesses[0].key' is missing or no JSON object")]
        [TestCase("key not of a party",  "'poi.compaction.witnesses[0].key' may not sign as a party")]
        [TestCase("key twice",           "'poi.compaction.witnesses' names the key '")]
        [TestCase("two organizations",   "'poi.compaction.witnesses' names the witness 'witness-a.example' of the organization 'A' and of the organization 'B'.")]
        [TestCase("too few",             "'poi.compaction.requiredWitnesses' is 2, but 'poi.compaction.witnesses' names 1 organization, so no checkpoint could ever be signed by enough of them")]
        public void ACompactionSectionThatIsWrongIsNamed(String Case, String Said)
        {

            var key     = POIPublicKey.From(POITests.NewKey(COSECurve.P256)).ToJSON();
            var other   = POIPublicKey.From(POITests.NewKey(COSECurve.P256)).ToJSON();
            var status  = POIPublicKey.From(POITests.NewKey(COSECurve.P256), Usages: [ POIKeyUsages.StatusStatements ]).ToJSON();

            static JObject Witness(String Name, String? Organization, JObject? Key)
            {
                var json = new JObject(new JProperty("witness", Name));
                if (Organization is not null) json.Add("organization", Organization);
                if (Key          is not null) json.Add("key",          Key);
                return json;
            }

            var compaction = Case switch {
                "no number"           => new JObject(new JProperty("witnesses", new JArray(Witness("witness-a.example", null, key)))),
                "zero"                => new JObject(new JProperty("requiredWitnesses", 0), new JProperty("witnesses", new JArray(Witness("witness-a.example", null, key)))),
                "no witnesses"        => new JObject(new JProperty("requiredWitnesses", 1), new JProperty("witnesses", new JArray())),
                "other field"         => new JObject(new JProperty("requiredWitnesses", 1), new JProperty("trustedWitnesses", new JArray())),
                "no witness"          => new JObject(new JProperty("requiredWitnesses", 1), new JProperty("witnesses", new JArray(new JObject(new JProperty("key", key))))),
                "no key"              => new JObject(new JProperty("requiredWitnesses", 1), new JProperty("witnesses", new JArray(Witness("witness-a.example", null, null)))),
                "key not of a party"  => new JObject(new JProperty("requiredWitnesses", 1), new JProperty("witnesses", new JArray(Witness("witness-a.example", null, status)))),
                "key twice"           => new JObject(new JProperty("requiredWitnesses", 1), new JProperty("witnesses", new JArray(Witness("witness-a.example", null, key), Witness("witness-b.example", null, (JObject) key.DeepClone())))),
                "two organizations"   => new JObject(new JProperty("requiredWitnesses", 1), new JProperty("witnesses", new JArray(Witness("witness-a.example", "A", key), Witness("witness-a.example", "B", other)))),
                "too few"             => new JObject(new JProperty("requiredWitnesses", 2), new JProperty("witnesses", new JArray(Witness("witness-a.example", "A", key), Witness("witness-b.example", "A", other)))),
                _                     => throw new ArgumentException(Case)
            };

            var json = new JObject(new JProperty(POIConfiguration.SectionName, new JObject(new JProperty(POIConfiguration.CompactionName, compaction))));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(RoamingHubConfiguration.TryParse(json, out _, out var error), Is.False);
                Assert.That(error,                                                         Does.Contain(Said));
            }

        }

        #endregion

        #region ASectionThatIsNoObjectIsRefused()

        [Test]
        public void ASectionThatIsNoObjectIsRefused()
        {

            using (Assert.EnterMultipleScope())
            {
                Assert.That(RoamingHubConfiguration.TryParse(new JObject(new JProperty(POIConfiguration.SectionName, new JArray())), out _, out var error), Is.False);
                Assert.That(error,                                                                                                                     Is.EqualTo("'poi' must be a JSON object."));
            }

        }

        #endregion

    }

    #endregion

    #region POIRetentionTests

    /// <summary>
    /// A hub keeping little of the histories of its roaming networks: it compacts their logs, and the commits it drops go
    /// into the archive beside their stores, from where they are served and proved as before, also after a restart.
    /// </summary>
    public class POIRetentionTests : ARoamingHubTests
    {

        #region Configuration

        protected override JObject Configuration
        {
            get
            {
                var configuration = TestRoamingHubs.Offline;
                configuration[POIConfiguration.SectionName] = new JObject(
                                                                   new JProperty("retainCommits",              1),
                                                                   new JProperty("compactAfterLogEntries",     4),
                                                                   new JProperty("versionCheckpointInterval",  1),
                                                                   new JProperty("recentVersions",             1)
                                                               );
                return configuration;
            }
        }

        #endregion

        #region (static) Eventually(Condition)

        private static async Task<Boolean> Eventually(Func<Boolean> Condition)
        {

            for (var i = 0; i < 200; i++)
            {

                if (Condition())
                    return true;

                await Task.Delay(25);

            }

            return Condition();

        }

        #endregion


        #region TheCommitsDroppedAreArchivedAndStillServed()

        [Test]
        public async Task TheCommitsDroppedAreArchivedAndStillServed()
        {

            var id       = RoamingNetwork_Id.Parse("QA");

            Assert.That(RoamingHub.CreateRoamingNetwork(id).Success,                         Is.True);
            Assert.That(RoamingHub.POI.TryGetRoamingNetworkHistory(id, out var history),     Is.True);

            var genesis  = history!.Root;

            for (var i = 1; i <= 6; i++)
            {

                var added = POITests.AddedParty(RoamingHub, id.ToString(), $"DE*QA{i}");

                Assert.That(added.Status, Is.EqualTo(RoamingNetworkPartyStatus.Added), added.Message);

            }

            // Compacted in the background, once the log is long enough.
            var compacted     = await Eventually(() => history.Root.Id != genesis.Id && history.Archive?.Segments.Count > 0);

            var archived      = !history.TryGetCommit(genesis.Id, out _) && history.TryGetArchivedCommit(genesis.Id, out _);
            var segmentsFile  = Path.Combine(RoamingHub.POIDirectory, "QA", POIConfiguration.ArchiveDirectoryName, RoamingNetworkHistoryFileArchive.SegmentsFileName);

            using var http    = Anonymous();

            var served        = await http.GetAsync($"poi/RNs/QA/history/commits/{genesis.Id}");
            var segments      = JObject.Parse(await http.GetStringAsync("poi/RNs/QA/history/archive"))["segments"] as JArray;

            // After a restart, from the store and the archive beside it.
            await RoamingHub.DisposeAsync();

            // The root once stopped: a compaction still running was waited for, and none started into the store disposed.
            var root          = history.Root.Id;

            var again         = await TestPorts.StartedOnFreshPorts(() => TestRoamingHubs.New(Directory, Configuration, Clock));

            try
            {

                Assert.That(again.POI.TryGetRoamingNetworkHistory(id, out var loaded), Is.True);

                using (Assert.EnterMultipleScope())
                {

                    Assert.That(compacted,                                                Is.True, "The history was not compacted into the archive.");
                    Assert.That(archived,                                                 Is.True, "The genesis is not in the archive.");
                    Assert.That(File.Exists(segmentsFile),                                Is.True, segmentsFile);
                    Assert.That(served.StatusCode,                                        Is.EqualTo(HttpStatusCode.OK), "An archived commit is served as before.");
                    Assert.That(segments,                                                 Is.Not.Empty);

                    Assert.That(loaded!.Root.Id,                                          Is.EqualTo(root));
                    Assert.That(loaded.Head.RoamingNetwork.ChargingStationOperators.Count(),  Is.EqualTo(6));
                    Assert.That(loaded.TryGetArchivedCommit(genesis.Id, out var fromArchive) && fromArchive.Id == genesis.Id,  Is.True,
                                "After the restart, the genesis is still in the archive.");

                }

            }
            finally
            {
                await again.DisposeAsync();
            }

        }

        #endregion

    }

    #endregion


    #region POICompactionWitnessesTests

    /// <summary>
    /// A hub whose "poi" section names compaction witnesses: a history with a checkpoint drops no commits until a trusted
    /// witness signed one, says so in the log while its store keeps growing, and once more when it no longer does.
    /// </summary>
    public class POICompactionWitnessesTests : ARoamingHubTests
    {

        private static readonly ECPrivateKeyParameters  witnessKey   = POITests.NewKey(COSECurve.P256);
        private static readonly POIPublicKey            witnessPublicKey = POIPublicKey.From(witnessKey);

        #region Configuration

        protected override JObject Configuration
        {
            get
            {
                var configuration = TestRoamingHubs.Offline;
                configuration[POIConfiguration.SectionName] = new JObject(
                                                                   new JProperty("retainCommits",              1),
                                                                   new JProperty("compactAfterLogEntries",     2),
                                                                   new JProperty(POIConfiguration.CompactionName, new JObject(
                                                                       new JProperty("requiredWitnesses", 1),
                                                                       new JProperty("witnesses", new JArray(
                                                                           new JObject(new JProperty("witness", "witness.example"),
                                                                                       new JProperty("key",     witnessPublicKey.ToJSON()))
                                                                       ))
                                                                   ))
                                                               );
                return configuration;
            }
        }

        #endregion

        #region (static) Eventually(Condition)

        private static async Task<Boolean> Eventually(Func<Boolean> Condition)
        {

            for (var i = 0; i < 200; i++)
            {

                if (Condition())
                    return true;

                await Task.Delay(25);

            }

            return Condition();

        }

        #endregion


        #region AHistoryWithoutCheckpointsDropsNoCommits()

        /// <summary>
        /// A roaming network made here has no checkpoints, as the hub makes none of its own: no witness signed anything, so
        /// its history drops no commits, and the hub says that its store keeps growing.
        /// </summary>
        [Test]
        public async Task AHistoryWithoutCheckpointsDropsNoCommits()
        {

            var id       = RoamingNetwork_Id.Parse("QN");

            Assert.That(RoamingHub.CreateRoamingNetwork(id).Success,                         Is.True);
            Assert.That(RoamingHub.POI.TryGetRoamingNetworkHistory(id, out var history),     Is.True);

            var genesis  = history!.Root;

            for (var i = 1; i <= 6; i++)
            {
                var added = POITests.AddedParty(RoamingHub, id.ToString(), $"DE*QN{i}");
                Assert.That(added.Status, Is.EqualTo(RoamingNetworkPartyStatus.Added), added.Message);
            }

            var waited   = await Eventually(() => history.WaitsForCompactionWitnesses);

            using var http = Anonymous();

            var said     = JObject.Parse(await http.GetStringAsync("api/v1/poi/compaction"))["compaction"]?["QN"];

            using (Assert.EnterMultipleScope())
            {
                Assert.That(history.Checkpoints,                        Is.Empty);
                Assert.That(waited,                                     Is.True, "The history did not say it waits for the witnesses.");
                Assert.That(history.Root.Id,                            Is.EqualTo(genesis.Id), "Commits were dropped though no witness signed anything.");
                Assert.That(history.Head.Commit.Revision,               Is.EqualTo(6UL));
                Assert.That(said?["witnessed"]?.Value<Int32>(),         Is.EqualTo(0));
                Assert.That(said?["requiredWitnesses"]?.Value<Int32>(), Is.EqualTo(1));
                Assert.That(said?["text"]?.Value<String>(),             Does.EndWith("and it has no checkpoint yet."));
            }

        }

        #endregion

        #region AStoreThatKeepsGrowingIsSaidToAtTheStart()

        /// <summary>
        /// Whether a store waits for the witnesses is found out when it is loaded, not only by its first compaction after a
        /// start: the hub says it keeps growing at once (POI3-ISSUES.md W2).
        /// </summary>
        [Test]
        public async Task AStoreThatKeepsGrowingIsSaidToAtTheStart()
        {

            var id       = RoamingNetwork_Id.Parse("QS");

            Assert.That(RoamingHub.CreateRoamingNetwork(id).Success,                         Is.True);
            Assert.That(RoamingHub.POI.TryGetRoamingNetworkHistory(id, out var history),     Is.True);

            for (var i = 1; i <= 6; i++)
            {
                var added = POITests.AddedParty(RoamingHub, id.ToString(), $"DE*QS{i}");
                Assert.That(added.Status, Is.EqualTo(RoamingNetworkPartyStatus.Added), added.Message);
            }

            var waited   = await Eventually(() => history!.WaitsForCompactionWitnesses);

            await RoamingHub.DisposeAsync();

            var again    = await TestPorts.StartedOnFreshPorts(() => TestRoamingHubs.New(Directory, Configuration, Clock));

            try
            {

                // At once: no commit after the start, so no compaction either.
                var wait = again.WaitingForWitnessesOf(id);

                Assert.That(again.POI.TryGetRoamingNetworkHistory(id, out var loaded), Is.True);

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(waited,                               Is.True, "The history did not say it waits for the witnesses before the restart.");
                    Assert.That(loaded!.Head.Commit.Revision,         Is.EqualTo(6UL));
                    Assert.That(loaded.WaitsForCompactionWitnesses,   Is.True, "Not found out at the start.");
                    Assert.That(wait,                                 Is.Not.Null, "The hub does not say the store keeps growing after a start.");
                    Assert.That(wait?.NoCheckpoint,                   Is.True);
                    Assert.That(wait?.Required,                       Is.EqualTo(1));
                }

            }
            finally
            {
                await again.DisposeAsync();
            }

        }

        #endregion

        #region AHistoryWaitsForTheWitnessesBeforeItDropsCommits()

        [Test]
        public async Task AHistoryWaitsForTheWitnessesBeforeItDropsCommits()
        {

            var said     = new List<String>();
            RoamingHub.Log.OnLogged += entry => { lock (said) said.Add(entry.Message); };

            var id       = RoamingNetwork_Id.Parse("QW");

            Assert.That(RoamingHub.CreateRoamingNetwork(id).Success,                         Is.True);
            Assert.That(RoamingHub.POI.TryGetRoamingNetworkHistory(id, out var history),     Is.True);

            var genesis  = history!.Root;

            void Added(Int32 Number)
            {
                var added = POITests.AddedParty(RoamingHub, id.ToString(), $"DE*QW{Number}");
                Assert.That(added.Status, Is.EqualTo(RoamingNetworkPartyStatus.Added), added.Message);
            }

            Added(1);

            // Signed by the operator, whose keys this hub holds: the checkpoint carries its quorum.
            history.CheckpointSigners = [ RoamingHub.NetworkOperator.CommitSigner(history.Head.RoamingNetwork)! ];

            Assert.That(history.TryMakeCheckpoint(out var checkpoint, out var checkpointError), Is.True, checkpointError);
            Assert.That(history.HasOperatorQuorumOnCheckpoint(checkpoint!),                     Is.True);

            for (var i = 2; i <= 4; i++)
                Added(i);

            var waited       = await Eventually(() => history.WaitsForCompactionWitnesses);
            var rootWaiting  = history.Root.Id;

            // As the hub says it: its API, for the pages of the roaming networks, and its command line.
            using var http   = Anonymous();

            var apiWaiting   = JObject.Parse(await http.GetStringAsync("api/v1/poi/compaction"))["compaction"] as JObject;
            String[] cliWaiting;

            using (var cli = new cloud.charging.open.RoamingHub.CommandLine.HubCLI(RoamingHub))
                cliWaiting = await cli.Execute("roamingNetworks");

            Assert.That(history.TryAddCheckpointSignatures(checkpoint!.Id,
                                                           [ new RoamingNetworkCommitSigner(witnessKey, witnessPublicKey.Id, COSEAlgorithm.ES256, RoamingNetworkCommitSignatureRoles.Witness, "witness.example").Sign(checkpoint) ],
                                                           (_, _) => true,
                                                           out _,
                                                           out _,
                                                           out var signatureError),
                        Is.True,
                        signatureError);

            for (var i = 5; i <= 7; i++)
                Added(i);

            var compacted    = await Eventually(() => history.Root.Id == checkpoint.CommitId && !history.WaitsForCompactionWitnesses);

            var apiNoLonger  = JObject.Parse(await http.GetStringAsync("api/v1/poi/compaction"))["compaction"] as JObject;

            String[] lines;
            lock (said) lines = [ .. said ];

            using (Assert.EnterMultipleScope())
            {
                Assert.That(history.Retention.Witnesses?.Required,  Is.EqualTo(1));
                Assert.That(waited,                                 Is.True,  "The history did not say it waits for the witnesses.");
                Assert.That(rootWaiting,                            Is.EqualTo(genesis.Id), "Commits were dropped before a witness signed a checkpoint.");
                Assert.That(compacted,                              Is.True,  "The history was not compacted to the checkpoint the witness signed.");
                Assert.That(lines.Count(line => line.Contains("'QW' keeps growing: its latest checkpoint carrying the quorum of the operator is signed by 0 of the 1 trusted witness organizations 'poi.compaction' asks for")), Is.EqualTo(1));
                Assert.That(lines.Count(line => line.Contains("'QW' no longer waits for witnesses")),  Is.EqualTo(1));

                Assert.That(apiWaiting?["QW"]?["witnessed"]?.Value<Int32>(),          Is.EqualTo(0));
                Assert.That(apiWaiting?["QW"]?["requiredWitnesses"]?.Value<Int32>(),  Is.EqualTo(1));
                Assert.That(apiWaiting?["QW"]?["text"]?.Value<String>(),              Does.StartWith("Its store keeps growing: commits are kept until a checkpoint carrying the quorum of the operator is signed by 1 trusted witness organization, the latest one is signed by 0."));
                Assert.That(cliWaiting,                                               Has.Some.StartsWith("  waits for witnesses: Its store keeps growing"));
                Assert.That(apiNoLonger,                                              Is.Not.Null);
                Assert.That(apiNoLonger!.ContainsKey("QW"),                           Is.False, "Still said to wait after the compaction.");
            }

        }

        #endregion

    }

    #endregion

}
