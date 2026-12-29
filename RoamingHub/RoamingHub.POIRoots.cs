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

using System.Runtime.CompilerServices;

using cloud.charging.open.protocols.WWCP.POI;
using cloud.charging.open.protocols.WWCP.Node.Certificates;

#endregion

namespace cloud.charging.open.RoamingHub
{

    /// <summary>
    /// What this hub does about its connections with other hubs once the certificate store changed.
    /// </summary>
    /// <remarks>
    /// The certificate of another hub is only looked at when a connection is made, and a connection is kept: the
    /// WebSocket of a roaming network followed for as long as it lasts, those of the HTTP client for the next question.
    /// A hub believed through a root that was deleted, switched off, or told it is for something else than "poi" went
    /// on being followed and asked on the strength of it. A hub believed through a root the machine trusts owes nothing
    /// to the store, and keeps its connection.
    /// </remarks>
    public partial class RoamingHub
    {

        #region (class) PeerAnchor

        /// <summary>
        /// What the last connection of a peer was believed through.
        /// </summary>
        private sealed class PeerAnchor
        {

            private volatile String? root;

            /// <summary>
            /// The fingerprint of the root of the certificate store, or null where the machine's own roots vouch for the
            /// other hub, or none was asked yet.
            /// </summary>
            public String? Root
            {
                get => root;
                set => root = value;
            }

        }

        #endregion

        #region Data

        private readonly ConditionalWeakTable<RoamingNetworkPeer, PeerAnchor>  peerAnchors    = [];

        private readonly Lock  poiRootsLock         = new ();

        /// <summary>
        /// The connections made anew, one change of the certificate store after the other.
        /// </summary>
        private Task           renewingPeers        = Task.CompletedTask;

        private Boolean        poiRootsWatched;

        #endregion


        #region (private) WatchPOIRoots() / StopWatchingPOIRoots()

        /// <summary>
        /// Look after the connections with other hubs whenever the certificate store changes.
        /// </summary>
        private void WatchPOIRoots()
        {

            lock (poiRootsLock)
                poiRootsWatched = true;

            Certificates.OnChanged += POIRootsChanged;

        }

        /// <summary>
        /// No longer look after them, and wait for what is being connected anew.
        /// </summary>
        private async Task StopWatchingPOIRoots()
        {

            Certificates.OnChanged -= POIRootsChanged;

            Task renewing;

            lock (poiRootsLock)
            {
                poiRootsWatched  = false;
                renewing         = renewingPeers;
            }

            await renewing;

        }

        #endregion

        #region (private) VouchesForPOI(Root)

        /// <summary>
        /// Whether the given root vouches for other hubs: null, for the machine's own roots, does.
        /// </summary>
        /// <param name="Root">The fingerprint of a root of the certificate store, or null.</param>
        private Boolean VouchesForPOI(String? Root)

            => Root is null ||
               Certificates.UsableFor(CertificateKind.TLSRoot, POICertificateUsage).
                            Any(root => String.Equals(root.Thumbprint, Root, StringComparison.OrdinalIgnoreCase));

        #endregion

        #region (private) POIRootsChanged()

        /// <summary>
        /// The certificate store changed: other hubs are asked over connections made from now on, and the WebSocket of
        /// every hub believed through a root that no longer vouches for it is closed and opened anew - judged against
        /// the store as it is then.
        /// </summary>
        private void POIRootsChanged()
        {

            // Whatever is asked from here on is asked over a connection judged anew. What is under way is not cut off,
            // as most changes of the store are none of the other hub's; the client is let go of once that had its time.
            if (Interlocked.Exchange(ref shareholderHTTPClient, null) is HttpClient client)
                _ = Task.Delay(client.Timeout + TimeSpan.FromSeconds(1)).
                         ContinueWith(_ => client.Dispose(), TaskScheduler.Default);

            var gone = FollowedRoamingNetworks.
                           SelectMany(network => network.Peers.Select(peer => (Network: network, At: peer.URL, peer.Peer))).
                           Where     (peer    => peerAnchors.TryGetValue(peer.Peer, out var anchor) && !VouchesForPOI(anchor.Root)).
                           ToArray();

            if (gone.Length == 0)
                return;

            foreach (var (network, at, _) in gone)
                Log.Notice($"The roaming network '{network.Id}': the connection to '{at}' is let go of and made anew, because the root it was believed through no longer vouches for it.",
                           "poi", "follow", "certificates", "security");

            lock (poiRootsLock)
                if (poiRootsWatched)
                    renewingPeers = RenewAfter(renewingPeers, [ .. gone.Select(peer => peer.Peer) ]);

        }

        /// <summary>
        /// Close the connections of the given peers, and make them anew.
        /// </summary>
        private Task RenewAfter(Task                         Before,
                                HashSet<RoamingNetworkPeer>  Peers)

            => Task.Run(async () => {

                   // Closed at once, whatever else is being done with the peers of their roaming networks.
                   await Task.WhenAll(Peers.Select(async peer => {
                       try
                       {
                           await peer.StopAsync();
                       }
                       catch (ObjectDisposedException)
                       {
                           // Replaced by another one in the meantime.
                       }
                   }));

                   await Before;

                   try
                   {
                       await RenewPeers((_, peer) => Peers.Contains(peer));
                   }
                   catch (Exception e)
                   {
                       Log.Exception(e, "The connections with other hubs could not be made anew, now that the certificate store changed.", "poi", "follow");
                   }

               });

        #endregion

    }

}
