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

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Aegir;
using org.GraphDefined.Vanaheimr.Illias;

using Org.BouncyCastle.Crypto.Parameters;

using cloud.charging.open.protocols.WWCP;
using cloud.charging.open.protocols.WWCP.POI;
using cloud.charging.open.protocols.WWCP.Node.TestKit;
using cloud.charging.open.RoamingHub.Configuration;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.RoamingHub.Tests
{

    #region POITrustList (the lists of a curator, as the tests sign them)

    /// <summary>
    /// The trust and witness discovery lists of one curator, "DE-TL", signed by its one key.
    /// </summary>
    internal static class POITrustList
    {

        public  static readonly Ed25519PrivateKeyParameters  CuratorKey        = new (Enumerable.Repeat((Byte) 0x31, 32).ToArray(), 0);
        public  static readonly POIPublicKey                 CuratorPublicKey  = POIPublicKey.From(CuratorKey, Holder: "Curator");
        public  static readonly String                       URL               = "https://curator.example.org/poi/trustLists/DE-TL";

        public  static readonly TrustListCuratorAnchor       Curator           = new ("DE-TL",
                                                                                       [ [ CuratorPublicKey.Id ] ],
                                                                                       MinConsensus: 1,
                                                                                       URLs:         [ URL ]);

        // Whole seconds, written with their milliseconds: a hub reading the time as a date writes it back without
        // them, and the list it kept would no longer be the one signed.
        private static String Time(DateTimeOffset Time)
            => new DateTimeOffset(Time.UtcTicks - Time.UtcTicks % TimeSpan.TicksPerSecond, TimeSpan.Zero).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fff'Z'");

        private static JObject Embedded(POIPublicKey Key)
        {
            var json = Key.ToJSON();
            json.Remove("@context");
            return json;
        }

        /// <summary>
        /// A witness of a list, with one checkpoint key, for the given roaming networks.
        /// </summary>
        public static JObject Witness(String Id, String Organization, POIPublicKey Key, params String[] Networks)

            => new () {
                   ["id"]              = Id,
                   ["organization"]    = Organization,
                   ["networks"]        = new JArray(Networks.Order(StringComparer.Ordinal)),
                   ["checkpointKeys"]  = new JArray(Embedded(Key)),
                   ["notBefore"]       = Time(DateTimeOffset.UtcNow.AddDays(-1)),
                   ["notAfter"]        = Time(DateTimeOffset.UtcNow.AddDays(365))
               };

        /// <summary>
        /// The list at the given sequence, after the list of the given digest, naming the given witnesses.
        /// </summary>
        public static JObject List(UInt64 Sequence, String? Previous, params JObject[] Witnesses)
        {

            var unsigned = new JObject {
                               ["@context"]    = TrustList.JSONLDContext,
                               ["issuer"]      = new JObject {
                                                     ["id"]            = "DE-TL",
                                                     ["minConsensus"]  = 1,
                                                     ["identityKeys"]  = new JArray(Embedded(CuratorPublicKey))
                                                 },
                               ["sequence"]    = Sequence
                           };

            if (Previous is not null)
                unsigned["previous"] = Previous;

            unsigned["signedAt"]    = Time(DateTimeOffset.UtcNow.AddMinutes(-10).AddSeconds(Sequence));
            unsigned["validUntil"]  = Time(DateTimeOffset.UtcNow.AddDays(30));
            unsigned["witnesses"]   = new JArray(Witnesses.OrderBy(witness => witness["id"]!.Value<String>(), StringComparer.Ordinal));

            var signed = (JObject) unsigned.DeepClone();

            signed["signatures"] = new JArray(TrustList.CreateSignature(unsigned, CuratorKey, CuratorPublicKey.Id, COSEAlgorithm.Ed25519));

            return signed;

        }

        /// <summary>
        /// The digest of the given list, which the next one names.
        /// </summary>
        public static String Digest(JObject List)
        {
            // As the hub reads it: from its text.
            Assert.That(TrustList.TryParse(List.ToString(), out var list, out var error), Is.True, error);
            return list!.Digest;
        }

    }

    #endregion


    #region POITrustListConfigurationTests

    /// <summary>
    /// The lists of curators the "poi" section takes compaction witnesses from, read and written again, and the one
    /// sentence naming the field when it is wrong.
    /// </summary>
    [TestFixture]
    public class POITrustListConfigurationTests
    {

        private static JObject Entry(TrustListCuratorAnchor Curator, String[]? Approved, String[]? AllowWarnings = null)
        {

            var json = new JObject(new JProperty("curator", Curator.ToJSON()));

            if (Approved is not null)
                json.Add("approvedWitnesses", new JArray(Approved));

            if (AllowWarnings is not null)
                json.Add("allowWarnings", new JArray(AllowWarnings));

            return json;

        }

        #region ATrustListSectionIsReadAndWrittenAgain()

        [Test]
        public void ATrustListSectionIsReadAndWrittenAgain()
        {

            var section = new JObject(
                              new JProperty(POIConfiguration.CompactionName, new JObject(
                                  new JProperty("requiredWitnesses", 2),
                                  new JProperty(POIConfiguration.TrustListsName, new JArray(
                                      Entry(POITrustList.Curator, [ "WITNESS-A", "WITNESS-B" ], [ "WITNESS-B" ])
                                  ))
                              ))
                          );

            Assert.That(RoamingHubConfiguration.TryParse(new JObject(new JProperty(POIConfiguration.SectionName, section)), out var configuration, out var error), Is.True, error);

            var compaction = configuration!.POI!.Compaction!;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(compaction.Witnesses,                                                Is.Empty);
                Assert.That(compaction.EffectiveTrustLists,                                      Has.Count.EqualTo(1));
                Assert.That(compaction.EffectiveTrustLists[0].Curator.IssuerId,                  Is.EqualTo("DE-TL"));
                Assert.That(compaction.EffectiveTrustLists[0].ApprovedWitnesses,                 Is.EqualTo(new[] { "WITNESS-A", "WITNESS-B" }));
                Assert.That(compaction.EffectiveTrustLists[0].AllowWarnings,                     Is.EqualTo(new[] { "WITNESS-B" }));
                Assert.That(configuration.POI.EffectiveRetention.Witnesses?.Required,            Is.EqualTo(2));
                Assert.That(configuration.POI.EffectiveRetention.Witnesses?.Witnesses,           Is.Empty, "Until a list is accepted, no witness counts.");
                Assert.That(JToken.DeepEquals(configuration.ToJSON()[POIConfiguration.SectionName], section), Is.True, configuration.ToJSON().ToString());
                Assert.That(configuration.ToString(),                                            Does.Contain("and the witnesses approved of the lists of 'DE-TL'"));
            }

        }

        #endregion

        #region ATrustListSectionThatIsWrongIsNamed(Case, Said)

        [TestCase("no curator",          "'poi.compaction.trustLists[0].curator' is missing or no JSON object")]
        [TestCase("no urls",             "'poi.compaction.trustLists[0].curator' names no \"urls\"")]
        [TestCase("no approved",         "'poi.compaction.trustLists[0].approvedWitnesses' is missing")]
        [TestCase("approved twice",      "'poi.compaction.trustLists[0].approvedWitnesses' names 'WITNESS-A' twice.")]
        [TestCase("warning not approved","'poi.compaction.trustLists[0].allowWarnings' names 'WITNESS-C', which 'poi.compaction.trustLists[0].approvedWitnesses' does not.")]
        [TestCase("curator twice",       "'poi.compaction.trustLists' names the curator 'DE-TL' twice.")]
        [TestCase("other field",         "'poi.compaction.trustLists[0]' says 'witnesses', which is none of")]
        [TestCase("too many required",   "'poi.compaction.requiredWitnesses' is 3, but 'poi.compaction.witnesses' and 'poi.compaction.trustLists' name at most 2 organizations")]
        [TestCase("no lists",            "'poi.compaction.trustLists' must be a JSON array of the curators")]
        public void ATrustListSectionThatIsWrongIsNamed(String Case, String Said)
        {

            var noURLs  = new TrustListCuratorAnchor("DE-TL", [ [ POITrustList.CuratorPublicKey.Id ] ], MinConsensus: 1);

            var lists   = Case switch {
                              "no curator"            => new JArray(new JObject(new JProperty("approvedWitnesses", new JArray("WITNESS-A")))),
                              "no urls"               => new JArray(Entry(noURLs,               [ "WITNESS-A" ])),
                              "no approved"           => new JArray(Entry(POITrustList.Curator, null)),
                              "approved twice"        => new JArray(Entry(POITrustList.Curator, [ "WITNESS-A", "WITNESS-A" ])),
                              "warning not approved"  => new JArray(Entry(POITrustList.Curator, [ "WITNESS-A" ], [ "WITNESS-C" ])),
                              "curator twice"         => new JArray(Entry(POITrustList.Curator, [ "WITNESS-A" ]), Entry(POITrustList.Curator, [ "WITNESS-B" ])),
                              "other field"           => new JArray(new JObject(new JProperty("curator", POITrustList.Curator.ToJSON()), new JProperty("approvedWitnesses", new JArray("WITNESS-A")), new JProperty("witnesses", new JArray()))),
                              "too many required"     => new JArray(Entry(POITrustList.Curator, [ "WITNESS-A", "WITNESS-B" ])),
                              "no lists"              => new JArray(),
                              _                       => throw new ArgumentException(Case)
                          };

            var json    = new JObject(new JProperty(POIConfiguration.SectionName, new JObject(
                              new JProperty(POIConfiguration.CompactionName, new JObject(
                                  new JProperty("requiredWitnesses", Case == "too many required" ? 3 : 1),
                                  new JProperty(POIConfiguration.TrustListsName, lists)
                              ))
                          )));

            Assert.That(RoamingHubConfiguration.TryParse(json, out _, out var error), Is.False);
            Assert.That(error, Does.Contain(Said));

        }

        #endregion

    }

    #endregion


    #region POICompactionTrustListTests

    /// <summary>
    /// A hub whose "poi" section takes compaction witnesses from the list of a curator (POI3-ISSUES.md W1): a witness of
    /// it counts only once a list naming it was accepted, where it is approved, for the roaming networks the list names
    /// it for; a newer list is taken, an older or forked one refused; a witness whose organization changed counts only
    /// where warnings are allowed for it; a list no longer valid counts for nothing; and the list accepted last is kept
    /// over a restart.
    /// </summary>
    public class POICompactionTrustListTests : ARoamingHubTests
    {

        #region Data

        private static readonly ECPrivateKeyParameters  keyA     = POITests.NewKey(COSECurve.P256);
        private static readonly POIPublicKey            publicA  = POIPublicKey.From(keyA);
        private static readonly ECPrivateKeyParameters  keyA2    = POITests.NewKey(COSECurve.P256);
        private static readonly POIPublicKey            publicA2 = POIPublicKey.From(keyA2);
        private static readonly POIPublicKey            publicB  = POIPublicKey.From(POITests.NewKey(COSECurve.P256));
        private static readonly ECPrivateKeyParameters  keyX     = POITests.NewKey(COSECurve.P256);
        private static readonly POIPublicKey            publicX  = POIPublicKey.From(keyX);

        private volatile String? served;
        private readonly List<String> fetchedFrom = [];

        #endregion

        #region Configuration / NewRoamingHub()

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
                                                                       new JProperty(POIConfiguration.TrustListsName, new JArray(
                                                                           new JObject(new JProperty("curator",           POITrustList.Curator.ToJSON()),
                                                                                       new JProperty("approvedWitnesses", new JArray("WITNESS-A", "WITNESS-B")),
                                                                                       new JProperty("allowWarnings",     new JArray("WITNESS-B")))
                                                                       ))
                                                                   ))
                                                               );
                return configuration;
            }
        }

        /// <summary>
        /// The hub, fetching its list from this fixture: what it serves now, or nothing.
        /// </summary>
        protected override RoamingHub NewRoamingHub()
        {

            // One instance serves every test of the fixture: what the one before served is not served to the next.
            served = null;

            lock (fetchedFrom)
                fetchedFrom.Clear();

            var hub = base.NewRoamingHub();
            hub.FetchTrustList = Fetch;
            return hub;
        }

        private Task<String> Fetch(String URL, CancellationToken CancellationToken)
        {

            lock (fetchedFrom)
                fetchedFrom.Add(URL);

            return served is String text
                       ? Task.FromResult(text)
                       : throw new HttpRequestException("Nothing is served there.");

        }

        #endregion

        #region (private) Helpers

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

        private async Task<CompactionTrustListStatus> Serve(JObject List)
        {
            served = List.ToString();
            await RoamingHub.RefreshTrustLists();
            return RoamingHub.CompactionTrustLists.Single();
        }

        private static String? StatusOf(CompactionTrustListStatus Status, String WitnessId)
            => Status.Witnesses.FirstOrDefault(witness => witness.Id == WitnessId)?.Status;

        private RoamingNetworkHistory ANetwork(String Id)
        {

            var id = RoamingNetwork_Id.Parse(Id);

            Assert.That(RoamingHub.CreateRoamingNetwork(id).Success,                      Is.True);
            Assert.That(RoamingHub.POI.TryGetRoamingNetworkHistory(id, out var history),  Is.True);

            return history!;

        }

        private void Added(String NetworkId, Int32 Number)
        {
            var added = POITests.AddedParty(RoamingHub, NetworkId, $"DE*{NetworkId}{(Char) ('A' + Number)}");
            Assert.That(added.Status, Is.EqualTo(RoamingNetworkPartyStatus.Added), added.Message);
        }

        private static IEnumerable<String> KeysOf(RoamingNetworkHistory History, String WitnessId)
            => History.Retention.Witnesses?.Witnesses.Where(witness => witness.Witness == WitnessId).Select(witness => witness.Key.Id) ?? [];

        #endregion


        #region AWitnessOfTheListCountsWhereApprovedForTheNetworksItIsNamedFor()

        [Test]
        public async Task AWitnessOfTheListCountsWhereApprovedForTheNetworksItIsNamedFor()
        {

            var history  = ANetwork("QW");
            var other    = ANetwork("QZ");
            var genesis  = history.Root;

            Added("QW", 1);

            history.CheckpointSigners = [ RoamingHub.NetworkOperator.CommitSigner(history.Head.RoamingNetwork)! ];

            Assert.That(history.TryMakeCheckpoint(out var checkpoint, out var checkpointError), Is.True, checkpointError);

            for (var i = 2; i <= 4; i++)
                Added("QW", i);

            var waitedBefore  = await Eventually(() => history.WaitsForCompactionWitnesses);
            var noneBefore    = history.Retention.Witnesses?.Witnesses.Count;

            // WITNESS-X is not approved; WITNESS-B is, but for another roaming network.
            var status        = await Serve(POITrustList.List(0, null,
                                                              POITrustList.Witness("WITNESS-A", "A", publicA, "QW"),
                                                              POITrustList.Witness("WITNESS-B", "B", publicB, "QZ"),
                                                              POITrustList.Witness("WITNESS-X", "X", publicX, "QW")));

            var keysOfA       = history.Retention.Witnesses?.Witnesses.Where(witness => witness.Witness == "WITNESS-A").ToArray() ?? [];

            // Signed by a witness not approved: still waits.
            Assert.That(history.TryAddCheckpointSignatures(checkpoint!.Id,
                                                           [ new RoamingNetworkCommitSigner(keyX, publicX.Id, COSEAlgorithm.ES256, RoamingNetworkCommitSignatureRoles.Witness, "WITNESS-X").Sign(checkpoint) ],
                                                           (_, _) => true, out _, out _, out var signatureError),
                        Is.True, signatureError);

            for (var i = 5; i <= 7; i++)
                Added("QW", i);

            await Task.Delay(500);

            var rootAfterX    = history.Root.Id;

            // Signed by WITNESS-A, approved and named for it: compacted.
            Assert.That(history.TryAddCheckpointSignatures(checkpoint.Id,
                                                           [ new RoamingNetworkCommitSigner(keyA, publicA.Id, COSEAlgorithm.ES256, RoamingNetworkCommitSignatureRoles.Witness, "WITNESS-A").Sign(checkpoint) ],
                                                           (_, _) => true, out _, out _, out signatureError),
                        Is.True, signatureError);

            for (var i = 8; i <= 10; i++)
                Added("QW", i);

            var compacted     = await Eventually(() => history.Root.Id == checkpoint.CommitId && !history.WaitsForCompactionWitnesses);

            using var http    = Anonymous();
            var said          = JObject.Parse(await http.GetStringAsync("api/v1/poi/compaction"))["trustLists"] as JArray;

            using (Assert.EnterMultipleScope())
            {

                Assert.That(waitedBefore,                      Is.True, "Without a list, the history did not wait.");
                Assert.That(noneBefore,                        Is.Zero, "A witness counted before a list was accepted.");

                Assert.That(status.Sequence,                   Is.EqualTo(0UL));
                Assert.That(status.Error,                      Is.Null);
                Assert.That(StatusOf(status, "WITNESS-A"),     Is.EqualTo(CompactionTrustListWitness.Counts));
                Assert.That(StatusOf(status, "WITNESS-B"),     Is.EqualTo(CompactionTrustListWitness.Counts));
                Assert.That(StatusOf(status, "WITNESS-X"),     Is.Null, "A witness not approved is shown.");
                Assert.That(fetchedFrom,                       Has.Some.EqualTo(POITrustList.URL));

                Assert.That(KeysOf(history, "WITNESS-A"),      Is.EqualTo(new[] { publicA.Id }));
                Assert.That(KeysOf(history, "WITNESS-B"),      Is.Empty, "A witness counts for a roaming network its list does not name it for.");
                Assert.That(KeysOf(history, "WITNESS-X"),      Is.Empty, "A witness not approved counts.");
                Assert.That(KeysOf(other,   "WITNESS-B"),      Is.EqualTo(new[] { publicB.Id }));
                Assert.That(KeysOf(other,   "WITNESS-A"),      Is.Empty);
                Assert.That(keysOfA.Single().Key.NotBefore,    Is.Not.Null, "The key of a witness is not bound to its 'notBefore'.");
                Assert.That(keysOfA.Single().Key.NotAfter,     Is.Not.Null, "The key of a witness is not bound to its 'notAfter'.");

                Assert.That(rootAfterX,                        Is.EqualTo(genesis.Id), "Commits were dropped for the signature of a witness not approved.");
                Assert.That(compacted,                         Is.True, "The history was not compacted to the checkpoint the witness of the list signed.");

                Assert.That(said?[0]?["issuerId"]?.Value<String>(),                                Is.EqualTo("DE-TL"));
                Assert.That(said?[0]?["sequence"]?.Value<UInt64>(),                                Is.EqualTo(0UL));
                Assert.That(said?[0]?["witnesses"]?[0]?["status"]?.Value<String>(),                Is.EqualTo("counts"));
                Assert.That(File.Exists(Path.Combine(Directory, RoamingHub.POITrustListsFileName)), Is.True);

            }

        }

        #endregion

        #region ANewerListIsTakenAndAnOlderOrForkedOneRefused()

        [Test]
        public async Task ANewerListIsTakenAndAnOlderOrForkedOneRefused()
        {

            var history  = ANetwork("QW");

            var list0    = POITrustList.List(0, null,                       POITrustList.Witness("WITNESS-A", "A", publicA,  "QW"));
            var list1    = POITrustList.List(1, POITrustList.Digest(list0), POITrustList.Witness("WITNESS-A", "A", publicA2, "QW"));
            var forked   = POITrustList.List(2, POITrustList.Digest(list0), POITrustList.Witness("WITNESS-A", "A", publicA,  "QW"));
            var skipping = POITrustList.List(3, POITrustList.Digest(list1), POITrustList.Witness("WITNESS-A", "A", publicA,  "QW"));

            var first    = await Serve(list0);
            var keys0    = KeysOf(history, "WITNESS-A").ToArray();
            var second   = await Serve(list1);
            var keys1    = KeysOf(history, "WITNESS-A").ToArray();
            var older    = await Serve(list0);
            var fork     = await Serve(forked);
            var skipped  = await Serve(skipping);
            var keysNow  = KeysOf(history, "WITNESS-A").ToArray();

            var kept     = JObject.Parse(File.ReadAllText(Path.Combine(Directory, RoamingHub.POITrustListsFileName)));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(first.  Sequence,   Is.EqualTo(0UL));
                Assert.That(keys0,              Is.EqualTo(new[] { publicA.Id }));
                Assert.That(second. Sequence,   Is.EqualTo(1UL));
                Assert.That(second. Error,      Is.Null);
                Assert.That(keys1,              Is.EqualTo(new[] { publicA2.Id }), "The key of the newer list does not count in place of the one before.");

                foreach (var (refused, what) in new[] { (older, "an older list"), (fork, "a forked list"), (skipped, "a list skipping a sequence") })
                {
                    Assert.That(refused.Sequence,  Is.EqualTo(1UL),                $"{what} was taken.");
                    Assert.That(refused.Error,     Does.Contain("was refused"),   $"{what} was not said to be refused.");
                }

                Assert.That(keysNow,                                                Is.EqualTo(new[] { publicA2.Id }));
                Assert.That(kept["DE-TL"]?["list"]?["sequence"]?.Value<UInt64>(),  Is.EqualTo(1UL));
                Assert.That(kept["DE-TL"]?["organizations"]?["WITNESS-A"]?.Value<String>(), Is.EqualTo("A"));

            }

        }

        #endregion

        #region AWitnessWhoseOrganizationChangedCountsOnlyWhereWarningsAreAllowed()

        [Test]
        public async Task AWitnessWhoseOrganizationChangedCountsOnlyWhereWarningsAreAllowed()
        {

            var history  = ANetwork("QW");

            var list0    = POITrustList.List(0, null,
                                             POITrustList.Witness("WITNESS-A", "A", publicA, "QW"),
                                             POITrustList.Witness("WITNESS-B", "B", publicB, "QW"));

            var list1    = POITrustList.List(1, POITrustList.Digest(list0),
                                             POITrustList.Witness("WITNESS-A", "A2", publicA, "QW"),
                                             POITrustList.Witness("WITNESS-B", "B2", publicB, "QW"));

            var before   = await Serve(list0);
            var after    = await Serve(list1);

            var said     = after.Witnesses.Single(witness => witness.Id == "WITNESS-A").Text;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(StatusOf(before, "WITNESS-A"),                   Is.EqualTo(CompactionTrustListWitness.Counts));
                Assert.That(StatusOf(before, "WITNESS-B"),                   Is.EqualTo(CompactionTrustListWitness.Counts));
                Assert.That(after.Sequence,                                  Is.EqualTo(1UL));
                Assert.That(StatusOf(after,  "WITNESS-A"),                   Is.EqualTo(CompactionTrustListWitness.Warning));
                Assert.That(said,                                            Does.Contain("until it is named in 'allowWarnings'"));
                Assert.That(StatusOf(after,  "WITNESS-B"),                   Is.EqualTo(CompactionTrustListWitness.Counts), "A witness allowed warnings does not count.");
                Assert.That(KeysOf(history, "WITNESS-A"),                    Is.Empty, "A witness whose organization changed counts.");
                Assert.That(KeysOf(history, "WITNESS-B"),                    Is.EqualTo(new[] { publicB.Id }));
                Assert.That(history.Retention.Witnesses?.Organizations?["WITNESS-B"], Is.EqualTo("B2"));
            }

        }

        #endregion

        #region AListNoLongerValidCountsForNothing()

        [Test]
        public async Task AListNoLongerValidCountsForNothing()
        {

            var history  = ANetwork("QW");

            await Serve(POITrustList.List(0, null, POITrustList.Witness("WITNESS-A", "A", publicA, "QW")));

            var valid    = KeysOf(history, "WITNESS-A").ToArray();

            RoamingHub.ApplyTrustListWitnesses(DateTimeOffset.UtcNow.AddDays(31));

            var expired  = RoamingHub.CompactionTrustLists.Single();
            var keysThen = KeysOf(history, "WITNESS-A").ToArray();

            RoamingHub.ApplyTrustListWitnesses();

            var again    = KeysOf(history, "WITNESS-A").ToArray();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(valid,                           Is.EqualTo(new[] { publicA.Id }));
                Assert.That(expired.NotValid,                Is.Not.Null);
                Assert.That(StatusOf(expired, "WITNESS-A"),  Is.EqualTo(CompactionTrustListWitness.ListNotValid));
                Assert.That(keysThen,                        Is.Empty, "The witness of a list no longer valid counts.");
                Assert.That(again,                           Is.EqualTo(new[] { publicA.Id }));
            }

        }

        #endregion

        #region TheListAcceptedLastIsKeptOverARestart()

        [Test]
        public async Task TheListAcceptedLastIsKeptOverARestart()
        {

            ANetwork("QW");

            await Serve(POITrustList.List(0, null, POITrustList.Witness("WITNESS-A", "A", publicA, "QW")));

            await RoamingHub.DisposeAsync();

            var again = await TestPorts.StartedOnFreshPorts(() => {
                                                                var hub = TestRoamingHubs.New(Directory, Configuration, Clock);
                                                                hub.FetchTrustList = (url, cancellationToken) => throw new HttpRequestException("Nothing is served there.");
                                                                return hub;
                                                            });

            try
            {

                var status = again.CompactionTrustLists.Single();

                Assert.That(again.POI.TryGetRoamingNetworkHistory(RoamingNetwork_Id.Parse("QW"), out var loaded), Is.True);

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(status.Sequence,               Is.EqualTo(0UL), "The list accepted before the restart is not kept.");
                    Assert.That(StatusOf(status, "WITNESS-A"), Is.EqualTo(CompactionTrustListWitness.Counts));
                    Assert.That(KeysOf(loaded!, "WITNESS-A"),  Is.EqualTo(new[] { publicA.Id }), "The history loaded does not wait for the witness of the list kept.");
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

}
