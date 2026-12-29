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

using System.Net.Sockets;
using System.Numerics;
using System.Reflection;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Hermod.HTTP;

using cloud.charging.open.protocols.WWCP.POI;
using cloud.charging.open.protocols.WWCP.Node;
using cloud.charging.open.protocols.WWCP.Node.Certificates;
using cloud.charging.open.protocols.WWCP.Node.CommandLine;
using cloud.charging.open.protocols.WWCP.Node.TestKit;

#endregion

namespace cloud.charging.open.RoamingHub.Tests
{

    /// <summary>
    /// Whether the hub judges another hub by its certificate, for "poi": the WebSocket of a history it follows there,
    /// and what it asks there of what waits. The other hub makes the roaming network followed and serves it over HTTPS,
    /// with a certificate of a root of the test naming a revocation list served here on the loopback.
    /// </summary>
    [TestFixture]
    public class POIServerCertificateTests : ARoamingHubTests
    {

        #region Data

        private const String  CertificatePassword  = "poi-server-test";

        private Lists              lists   = default!;
        private readonly List<(RoamingHub Hub, String Directory)>  others  = [];

        #endregion

        #region SetUp / TearDown

        [SetUp]
        public void StartTheLists()
        {
            lists = new Lists();
        }

        [TearDown]
        public async Task StopTheListsAndTheOthers()
        {

            lists?.Dispose();

            foreach (var (hub, _) in others)
                await hub.DisposeAsync();

            foreach (var directory in others.Select(other => other.Directory).Distinct())
                TestRoamingHubs.Remove(directory);

            others.Clear();

        }

        #endregion


        #region (class) Lists

        /// <summary>
        /// Revocation lists over HTTP on the loopback, each at a URL of its own, so that no cache of the machine answers
        /// for another test.
        /// </summary>
        private sealed class Lists : IDisposable
        {

            private readonly TcpListener                           listener;
            private readonly CancellationTokenSource               stop    = new ();
            private readonly ConcurrentDictionary<String, Byte[]>  served  = new ();

            public Int32  Port  { get; }

            public Lists()
            {
                listener  = new TcpListener(System.Net.IPAddress.Loopback, 0);
                listener.Start();
                Port      = ((System.Net.IPEndPoint) listener.LocalEndpoint).Port;
                _         = Task.Run(Accept);
            }

            public String NewURL()
                => $"http://127.0.0.1:{Port}/{Guid.NewGuid():N}.crl";

            public void Put(String URL, Byte[] List)
                => served[new Uri(URL).AbsolutePath] = List;

            private async Task Accept()
            {
                while (!stop.IsCancellationRequested)
                {

                    TcpClient client;

                    try
                    {
                        client = await listener.AcceptTcpClientAsync(stop.Token);
                    }
                    catch
                    {
                        return;
                    }

                    _ = Task.Run(() => Answer(client));

                }
            }

            private async Task Answer(TcpClient Client)
            {
                using (Client)
                {
                    try
                    {

                        var stream   = Client.GetStream();
                        var request  = new StringBuilder();
                        var buffer   = new Byte[1024];

                        while (!request.ToString().Contains("\r\n\r\n"))
                        {

                            var read = await stream.ReadAsync(buffer, stop.Token);
                            if (read == 0)
                                return;

                            request.Append(Encoding.ASCII.GetString(buffer, 0, read));

                        }

                        var path = request.ToString().Split(' ', 3) is [ _, var target, _ ]
                                       ? new Uri(new Uri("http://127.0.0.1/"), target).AbsolutePath
                                       : "";

                        var body = served.GetValueOrDefault(path);
                        var head = body is null
                                       ? "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                                       : $"HTTP/1.1 200 OK\r\nContent-Type: application/pkix-crl\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";

                        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), stop.Token);

                        if (body is not null)
                            await stream.WriteAsync(body, stop.Token);

                    }
                    catch
                    { }
                }
            }

            public void Dispose()
            {
                stop.Cancel();
                listener.Stop();
            }

        }

        #endregion

        #region (private static) Root() / Leaf(Root, List) / ListOf(Root, Revoked)

        private static X509Certificate2 Root()
        {

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var request = new CertificateRequest("CN=POI Hub Test CA", key, HashAlgorithmName.SHA256);

            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

            return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

        }

        /// <summary>
        /// The other hub's certificate for 127.0.0.1, with its key, naming the root's list at the given URL.
        /// </summary>
        private static X509Certificate2 Leaf(X509Certificate2  Root,
                                            String            List)
        {

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256);
            var names   = new SubjectAlternativeNameBuilder();

            names.AddIpAddress(System.Net.IPAddress.Loopback);
            names.AddDnsName("localhost");

            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([ new Oid("1.3.6.1.5.5.7.3.1") ], false));
            request.CertificateExtensions.Add(names.Build());
            request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(Root, true, false));
            request.CertificateExtensions.Add(CertificateRevocationListBuilder.BuildCrlDistributionPointExtension([ List ]));

            using var issued   = request.Create(Root, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(10), Guid.NewGuid().ToByteArray());
            using var withKey  = issued.CopyWithPrivateKey(key);

            // Through PKCS #12, as the TLS of Windows wants a key it signs with; exportable, for the other hub's store.
            return X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pkcs12, CertificatePassword), CertificatePassword, X509KeyStorageFlags.Exportable);

        }

        /// <summary>
        /// The root's revocation list, naming the given certificates.
        /// </summary>
        private static Byte[] ListOf(X509Certificate2           Root,
                                     params X509Certificate2[]  Revoked)
        {

            var builder = new CertificateRevocationListBuilder();

            foreach (var certificate in Revoked)
                builder.AddEntry(certificate, DateTimeOffset.UtcNow.AddHours(-1), X509RevocationReason.KeyCompromise);

            return builder.Build(Root,
                                 BigInteger.One,
                                 DateTimeOffset.UtcNow.AddDays(1),
                                 HashAlgorithmName.SHA256,
                                 thisUpdate: DateTimeOffset.UtcNow.AddHours(-1));

        }

        #endregion

        #region (private) Followed(Leaf, Root)

        /// <summary>
        /// The hub under test, with the given root kept for "poi", following a roaming network another hub makes and
        /// serves over HTTPS with the given certificate: what it said, and the root as the store keeps it.
        /// </summary>
        private async Task<(RoamingNetworkFollowing Following, CertificateEntry Root)> Followed(X509Certificate2  Leaf,
                                                                                               X509Certificate2  Root)
        {

            Assert.That(RoamingHub.Certificates.Import(Encoding.ASCII.GetBytes(Root.ExportCertificatePem()), CertificateKind.TLSRoot, null, null, [ RoamingHub.POICertificateUsage ], out var root, out var error),
                        Is.True, error);

            // The other hub, its web interface over HTTPS showing the given certificate, as RoamingHubCLI makes it.
            var directory  = TestRoamingHubs.TemporaryDirectory("operator");
            System.IO.Directory.CreateDirectory(directory);

            var identity   = Path.Combine(directory, "operator-web.p12");
            File.WriteAllBytes(identity, Leaf.Export(X509ContentType.Pkcs12));

            var arguments  = NodeArguments.Parse([ "--https", "--import-certificate", $"tlsServerIdentity={identity}" ]);
            Assert.That(arguments.Problem, Is.Null);

            var operating  = await TestPorts.StartedOnFreshPorts(() => {

                                 var home  = Path.Combine(directory, "hub");
                                 var made  = new RoamingHub(HTTPPort:        TestPorts.Free(),
                                                            AccountsPath:    Path.Combine(home, "accounts"),
                                                            ConfigFile:      TestRoamingHubs.ConfigFile(home, TestRoamingHubs.Offline),
                                                            LogToConsole:    false,
                                                            BridgeDebugLog:  false,
                                                            Web:             arguments.Web);

                                 Assert.That(made.ImportCertificates(arguments, out _, new StringWriter(), new StringWriter()), Is.Null);

                                 return made;

                             });

            others.Add((operating, directory));

            Assert.That(operating.WebInterfaceURL.ToString(),                                   Does.StartWith("https://"));
            Assert.That(operating.CreateRoamingNetwork(RoamingNetwork_Id.Parse("QA")).Success,  Is.True);
            Assert.That(operating.POI.TryGetRoamingNetworkHistory(RoamingNetwork_Id.Parse("QA"), out var history), Is.True);

            var network     = history!.Head.RoamingNetwork;
            var url         = URL.Parse($"{operating.WebInterfaceURL.ToString().TrimEnd('/')}/{RoamingHub.POIPathSegment}/RNs/QA");
            var trustAnchor = network.CreateTrustAnchor(network.Operator!.KeyStatement!, url).ToQRCode();

            return (await RoamingHub.FollowRoamingNetwork(trustAnchor, url, TimeSpan.FromSeconds(10)), root!);

        }

        #endregion

        #region (private) Judgement() / Error() / IsConnected() / Peer()

        /// <summary>
        /// How the hub judged the other hub last.
        /// </summary>
        private ServerJudgement? Judgement()

            => RoamingHub.LastJudgementOf(RoamingHub.POICertificateUsage, "127.0.0.1") ??
               RoamingHub.LastJudgementOf(RoamingHub.POICertificateUsage, "localhost");

        /// <summary>
        /// What went wrong last with the roaming network followed.
        /// </summary>
        private String? Error()

            => RoamingHub.FollowedRoamingNetworks.SingleOrDefault()?.Error;

        /// <summary>
        /// Whether the WebSocket of the roaming network followed is open.
        /// </summary>
        private Boolean IsConnected()

            => RoamingHub.FollowedRoamingNetworks.SingleOrDefault()?.IsConnected == true;

        /// <summary>
        /// The peer the roaming network is followed with, which is nobody's but the hub's own.
        /// </summary>
        private Object? Peer()

            => typeof(FollowedRoamingNetwork).GetProperty("Peer", BindingFlags.Instance | BindingFlags.NonPublic)!.
                                              GetValue(RoamingHub.FollowedRoamingNetworks.Single());

        #endregion


        #region AHubWhoseRootTheStoreKeepsForPOIIsFollowedAndAsked()

        /// <summary>
        /// The other hub's root kept for "poi", and its certificate on no list: its roaming network is followed, and the
        /// hub asks it what waits there.
        /// </summary>
        [Test]
        public async Task AHubWhoseRootTheStoreKeepsForPOIIsFollowedAndAsked()
        {

            using var root = Root();
            var list       = lists.NewURL();
            using var leaf = Leaf(root, list);

            lists.Put(list, ListOf(root));

            var (following, _)  = await Followed(leaf, root);
            var pending         = await RoamingHub.PendingChangeSetsOf(RoamingNetwork_Id.Parse("QA"));
            var judgement       = Judgement();

            Assert.Multiple(() => {
                Assert.That(following.Status,       Is.EqualTo(RoamingNetworkFollowingStatus.Synchronized), following.Message);
                Assert.That(pending,                Is.Not.Null, "The hub did not ask the other hub what waits there.");
                Assert.That(judgement?.Outcome,     Is.EqualTo("accepted"));
                Assert.That(judgement?.AnchoredBy,  Is.Not.Null, "Not anchored at the root of the store.");
            });

        }

        #endregion

        #region AHubWhoseCertificateIsRevokedIsNotFollowed()

        /// <summary>
        /// The same root, and the other hub's certificate on its list: its WebSocket is not gone ahead with, and the
        /// roaming network followed says why.
        /// </summary>
        [Test]
        public async Task AHubWhoseCertificateIsRevokedIsNotFollowed()
        {

            using var root = Root();
            var list       = lists.NewURL();
            using var leaf = Leaf(root, list);

            lists.Put(list, ListOf(root, leaf));

            var (following, _)  = await Followed(leaf, root);
            var judgement       = Judgement();

            Assert.Multiple(() => {
                Assert.That(following.Status,                           Is.Not.EqualTo(RoamingNetworkFollowingStatus.Synchronized), following.Message);
                Assert.That(RoamingHub.POI.TryGetRoamingNetworkHistory(RoamingNetwork_Id.Parse("QA"), out _), Is.False, "A copy was taken from a hub whose certificate is revoked.");
                Assert.That(judgement?.Outcome,                         Is.EqualTo("untrusted"));
                Assert.That(judgement?.Steps.Select(step => step.Text), Has.Some.Contains("is revoked"));
                Assert.That(Error(),                                    Does.Contain("is revoked"), "What went wrong last does not say why.");
            });

        }

        #endregion

        #region ARootKeptForOCPIOnlyDoesNotVouchForAHub()

        /// <summary>
        /// The roaming network followed, and the other hub's root then kept for "ocpi" alone: it vouches for no hub any
        /// more, and the hub does not ask it what waits there.
        /// </summary>
        [Test]
        public async Task ARootKeptForOCPIOnlyDoesNotVouchForAHub()
        {

            using var root = Root();
            var list       = lists.NewURL();
            using var leaf = Leaf(root, list);

            lists.Put(list, ListOf(root));

            var (following, kept) = await Followed(leaf, root);

            Assert.That(following.Status, Is.EqualTo(RoamingNetworkFollowingStatus.Synchronized), following.Message);

            Assert.That(RoamingHub.Certificates.SetUsages(kept.Id, [ RoamingHub.OCPICertificateUsage ], out _, out var error), Is.True, error);

            var pending    = await RoamingHub.PendingChangeSetsOf(RoamingNetwork_Id.Parse("QA"));
            var judgement  = Judgement();

            Assert.Multiple(() => {
                Assert.That(pending,              Is.Null, "The hub asked a hub nothing it trusts for \"poi\" vouches for.");
                Assert.That(judgement?.Outcome,   Is.EqualTo("untrusted"));
            });

        }

        #endregion

        #region AConnectionKeptIsUsedNoLongerOnceItsRootDoesNotVouch()

        /// <summary>
        /// The hub asked the other hub a moment ago, so its connection there is kept for the next question; the other
        /// hub's root is then kept for "ocpi" alone: the next question does not go over the connection kept.
        /// </summary>
        [Test]
        public async Task AConnectionKeptIsUsedNoLongerOnceItsRootDoesNotVouch()
        {

            using var root = Root();
            var list       = lists.NewURL();
            using var leaf = Leaf(root, list);

            lists.Put(list, ListOf(root));

            var (following, kept) = await Followed(leaf, root);

            Assert.That(following.Status, Is.EqualTo(RoamingNetworkFollowingStatus.Synchronized), following.Message);
            Assert.That(await RoamingHub.PendingChangeSetsOf(RoamingNetwork_Id.Parse("QA")), Is.Not.Null, "The hub did not ask the other hub what waits there.");

            Assert.That(RoamingHub.Certificates.SetUsages(kept.Id, [ RoamingHub.OCPICertificateUsage ], out _, out var error), Is.True, error);

            var pending    = await RoamingHub.PendingChangeSetsOf(RoamingNetwork_Id.Parse("QA"));
            var judgement  = Judgement();

            Assert.Multiple(() => {
                Assert.That(pending,              Is.Null, "The hub asked over the connection kept from when the root vouched for the other hub.");
                Assert.That(judgement?.Outcome,   Is.EqualTo("untrusted"));
            });

        }

        #endregion

        #region AHubIsFollowedNoLongerOnceItsRootDoesNotVouch()

        /// <summary>
        /// The roaming network followed over a WebSocket that is open, and the other hub's root then kept for "ocpi"
        /// alone: the WebSocket is closed, the next one is not gone ahead with, and the roaming network followed says
        /// why. Kept for "poi" again, the hub is followed again.
        /// </summary>
        [Test]
        public async Task AHubIsFollowedNoLongerOnceItsRootDoesNotVouch()
        {

            using var root = Root();
            var list       = lists.NewURL();
            using var leaf = Leaf(root, list);

            lists.Put(list, ListOf(root));

            var (following, kept) = await Followed(leaf, root);

            Assert.That(following.Status,  Is.EqualTo(RoamingNetworkFollowingStatus.Synchronized), following.Message);
            Assert.That(IsConnected(),     Is.True);

            Assert.That(RoamingHub.Certificates.SetUsages(kept.Id, [ RoamingHub.OCPICertificateUsage ], out _, out var error), Is.True, error);

            Assert.That(() => !IsConnected() && Error()?.Contains("no root") == true,
                        Is.True.After(20000, 50),
                        "The WebSocket believed through a root that no longer vouches for it is still open, or nothing says why not.");

            Assert.That(RoamingHub.Certificates.SetUsages(kept.Id, [ RoamingHub.POICertificateUsage ], out _, out error), Is.True, error);

            Assert.That(IsConnected,
                        Is.True.After(40000, 50),
                        "The hub is not followed again, now that its root vouches for it again.");

        }

        #endregion

        #region AHubIsFollowedOnWhereAnotherRootChanges()

        /// <summary>
        /// Another root coming into the store, told what it is for, and leaving it: the WebSocket of a hub whose own
        /// root still vouches for it stays as it is.
        /// </summary>
        [Test]
        public async Task AHubIsFollowedOnWhereAnotherRootChanges()
        {

            using var root   = Root();
            using var other  = Root();
            var list         = lists.NewURL();
            using var leaf   = Leaf(root, list);

            lists.Put(list, ListOf(root));

            var (following, _) = await Followed(leaf, root);

            Assert.That(following.Status, Is.EqualTo(RoamingNetworkFollowingStatus.Synchronized), following.Message);

            var peer = Peer();

            Assert.That(peer, Is.Not.Null);

            Assert.That(RoamingHub.Certificates.Import(Encoding.ASCII.GetBytes(other.ExportCertificatePem()), CertificateKind.TLSRoot, null, null, [ RoamingHub.POICertificateUsage ], out var kept, out var error),
                        Is.True, error);
            Assert.That(RoamingHub.Certificates.SetUsages(kept!.Id, [ RoamingHub.OCPICertificateUsage ], out _, out error), Is.True, error);

            // Long enough for a connection made anew to be another one.
            await Task.Delay(1000);

            Assert.Multiple(() => {
                Assert.That(Peer(),         Is.SameAs(peer), "The connection was made anew, although nothing changed for it.");
                Assert.That(IsConnected(),  Is.True);
            });

        }

        #endregion

    }

}
