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
using System.Net.Sockets;
using System.Numerics;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;

using cloud.charging.open.protocols.OCPI;
using cloud.charging.open.protocols.WWCP.Node.Certificates;

#endregion

namespace cloud.charging.open.RoamingHub.Tests
{

    /// <summary>
    /// How this hub judges the TLS certificate of an OCPI peer it calls: as the
    /// node judges a server, for "ocpi" - issued for the peer's name, its chain
    /// ending at a root the machine trusts or a TLS root of the store kept for
    /// "ocpi", and asked whether it is revoked (POI3-ISSUES.md, S30).
    /// </summary>
    /// <remarks>
    /// The peer is the stub, over HTTPS, with a certificate of a CA of the
    /// test's own, which names a revocation list served here on the loopback.
    /// The registration is what calls the peer: its versions, their details
    /// and its credentials endpoint.
    /// </remarks>
    public class OCPIPeerCertificateTests : APeeringTests
    {

        #region Data

        private const String  CertificatePassword  = "ocpi-peer-test";

        private Lists  lists  = default!;

        #endregion

        #region Configuration

        protected override JObject Configuration
            => TestRoamingHubs.OfflineWithLoopbackPeers;

        #endregion

        #region SetUp / TearDown

        [SetUp]
        public void StartTheLists()
        {
            lists = new Lists();
        }

        [TearDown]
        public void StopTheLists()
        {
            lists?.Dispose();
        }

        #endregion


        #region (class) Lists

        /// <summary>
        /// Revocation lists over HTTP on the loopback, each at a URL of its own,
        /// so that no cache of the machine answers for another test.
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
                Port      = ((IPEndPoint) listener.LocalEndpoint).Port;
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

        #region (static) Root() / Leaf(Root, List) / ListOf(Root, Revoked)

        /// <summary>
        /// A root CA of the test's own, with its key.
        /// </summary>
        private static X509Certificate2 Root()
        {

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var request = new CertificateRequest("CN=OCPI Peer Test CA", key, HashAlgorithmName.SHA256);

            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

            return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

        }

        /// <summary>
        /// The peer's certificate for 127.0.0.1, with its key, naming the root's
        /// list at the given URL.
        /// </summary>
        private static X509Certificate2 Leaf(X509Certificate2  Root,
                                            String            List)
        {

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256);
            var names   = new SubjectAlternativeNameBuilder();

            names.AddIpAddress(System.Net.IPAddress.Loopback);

            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([ new Oid("1.3.6.1.5.5.7.3.1") ], false));
            request.CertificateExtensions.Add(names.Build());
            request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(Root, true, false));
            request.CertificateExtensions.Add(CertificateRevocationListBuilder.BuildCrlDistributionPointExtension([ List ]));

            using var issued   = request.Create(Root, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(10), Guid.NewGuid().ToByteArray());
            using var withKey  = issued.CopyWithPrivateKey(key);

            // Through PKCS #12, as the TLS of Windows wants a key it signs with.
            return X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pkcs12, CertificatePassword), CertificatePassword);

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

        #region (private) Register(Peer)

        /// <summary>
        /// Add the peer with the token it handed out, and have this hub register
        /// with it: whether that went through, and what was said.
        /// </summary>
        private async Task<(Boolean OK, String Message)> Register(StubPeer Peer)
        {

            using var admin = await SignedIn();

            var (id, _, _)  = await AddPeer(admin, TheirToken: StubPeer.TokenA, VersionsURL: Peer.VersionsURL);

            var register    = await admin.PostAsync($"/api/v1/ocpi/partners/2.2.1/{id}/register", JSONBody());
            var text        = await register.Content.ReadAsStringAsync();

            if (register.StatusCode != HttpStatusCode.OK)
                return (false, $"{(Int32) register.StatusCode}: {text}");

            var answer      = JObject.Parse(text);

            return (answer.Value<Boolean>("ok"), answer.Value<String>("message") ?? text);

        }

        #endregion


        #region APeerWhoseRootTheStoreKeepsForOCPIIsRegisteredWith()

        /// <summary>
        /// A root the machine does not know, kept in the store for "ocpi": the
        /// peer's certificate chains to it and is not revoked, so the hub goes
        /// ahead - and remembers what the peer was believed with.
        /// </summary>
        [Test]
        public async Task APeerWhoseRootTheStoreKeepsForOCPIIsRegisteredWith()
        {

            using var root = Root();
            var list       = lists.NewURL();
            using var leaf = Leaf(root, list);

            lists.Put(list, ListOf(root));

            Assert.That(RoamingHub.Certificates.Import(Encoding.ASCII.GetBytes(root.ExportCertificatePem()), CertificateKind.TLSRoot, null, null, [ RoamingHub.OCPICertificateUsage ], out _, out var error),
                        Is.True, error);

            await using var peer = await StubPeer.Start(ServerCertificate: leaf);

            var (ok, message) = await Register(peer);

            var judgement = RoamingHub.LastJudgementOf(RoamingHub.OCPICertificateUsage, "127.0.0.1");

            Assert.Multiple(() => {
                Assert.That(ok,                         Is.True, message);
                Assert.That(peer.ReceivedCredentials,   Is.Not.Null, "The peer never received this hub's credentials.");
                Assert.That(judgement?.Outcome,         Is.EqualTo("accepted"));
                Assert.That(judgement?.AnchoredBy,      Is.Not.Null, "Not anchored at the root of the store.");
            });

        }

        #endregion

        #region APeerWhoseCertificateIsRevokedIsRefused()

        /// <summary>
        /// The same root, and the peer's certificate on its list: the hub does
        /// not go ahead, whoever vouches for the chain, and says why.
        /// </summary>
        [Test]
        public async Task APeerWhoseCertificateIsRevokedIsRefused()
        {

            using var root = Root();
            var list       = lists.NewURL();
            using var leaf = Leaf(root, list);

            lists.Put(list, ListOf(root, leaf));

            Assert.That(RoamingHub.Certificates.Import(Encoding.ASCII.GetBytes(root.ExportCertificatePem()), CertificateKind.TLSRoot, null, null, [ RoamingHub.OCPICertificateUsage ], out _, out var error),
                        Is.True, error);

            await using var peer = await StubPeer.Start(ServerCertificate: leaf);

            var (ok, message) = await Register(peer);

            var judgement = RoamingHub.LastJudgementOf(RoamingHub.OCPICertificateUsage, "127.0.0.1");

            Assert.Multiple(() => {
                Assert.That(ok,                                       Is.False, message);
                Assert.That(peer.ReceivedCredentials,                 Is.Null, "This hub sent its credentials to a peer whose certificate is revoked.");
                Assert.That(judgement?.Outcome,                       Is.EqualTo("untrusted"));
                Assert.That(judgement?.Steps.Select(step => step.Text), Has.Some.Contains("is revoked"));
            });

        }

        #endregion

        #region ARootKeptForSomethingElseDoesNotVouchForAPeer()

        /// <summary>
        /// The root kept in the store for the name servers alone: it vouches for
        /// no OCPI peer, and the hub does not go ahead.
        /// </summary>
        [Test]
        public async Task ARootKeptForSomethingElseDoesNotVouchForAPeer()
        {

            using var root = Root();
            var list       = lists.NewURL();
            using var leaf = Leaf(root, list);

            lists.Put(list, ListOf(root));

            Assert.That(RoamingHub.Certificates.Import(Encoding.ASCII.GetBytes(root.ExportCertificatePem()), CertificateKind.TLSRoot, null, null, [ CertificateUsages.DNS ], out _, out var error),
                        Is.True, error);

            await using var peer = await StubPeer.Start(ServerCertificate: leaf);

            var (ok, message) = await Register(peer);

            var judgement = RoamingHub.LastJudgementOf(RoamingHub.OCPICertificateUsage, "127.0.0.1");

            Assert.Multiple(() => {
                Assert.That(ok,                         Is.False, message);
                Assert.That(peer.ReceivedCredentials,   Is.Null, "This hub sent its credentials to a peer nothing it trusts vouches for.");
                Assert.That(judgement?.Outcome,         Is.EqualTo("untrusted"));
            });

        }

        #endregion

        #region APeerGivenNoValidatorIsJudgedByTheHub()

        /// <summary>
        /// The OCPI library refuses every certificate of a peer given no
        /// validator of its own; this hub's judgement takes its place, and a
        /// validator of the peer's own would still be the one asked.
        /// </summary>
        [Test]
        public void APeerGivenNoValidatorIsJudgedByTheHub()
        {

            var api = RoamingHub.OCPIAPI;

            RemoteTLSServerCertificateValidationHandler<IHTTPClient> own = (sender, certificate, chain, client, errors) => TLSValidationResult.Success();

            Assert.Multiple(() => {
                Assert.That(api.RemoteCertificateValidator,                                                                     Is.Not.Null);
                Assert.That(api.RemoteCertificateValidatorFor(RemoteAccessInfo.RefuseAllRemoteCertificates),                    Is.SameAs(api.RemoteCertificateValidator));
                Assert.That(api.RemoteCertificateValidatorFor(null),                                                            Is.SameAs(api.RemoteCertificateValidator));
                Assert.That(api.RemoteCertificateValidatorFor(own),                                                             Is.SameAs(own));
            });

        }

        #endregion

    }

}
