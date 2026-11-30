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

using org.GraphDefined.Vanaheimr.Hermod.HTTP;

using cloud.charging.open.protocols.WWCP.Node.Web;

#endregion

namespace cloud.charging.open.RoamingHub
{

    /// <summary>
    /// The part of the JSON API about the roaming partners that connect over a
    /// WebSocket or SSH: their connections, their logins and what they sign in
    /// with, the chains a client certificate may lead to, and the server they
    /// connect to.
    /// </summary>
    /// <remarks>
    /// The routes are every node's - see <see cref="NodeHTTPAPI.RegisterConnectionRoutes"/>
    /// and <see cref="NodeHTTPAPI.RegisterMessageServerRoutes"/> in WWCP_Node -,
    /// so the hub's pages and an EMSP's are the same pages. All of them at the
    /// resource <see cref="HubAccess.Partners"/>.
    /// </remarks>
    public partial class RoamingHubHTTPAPI
    {

        #region Data

        /// <summary>
        /// Where the routes of the WebSocket server of OCPI and its logins are.
        /// </summary>
        public static readonly HTTPPath OCPIServerPath = HTTPPath.Root + "v1/configuration/ocpi-server";

        #endregion

        #region (private) RegisterPartnerRoutes()

        private void RegisterPartnerRoutes()
        {

            RegisterConnectionRoutes(HubAccess.Partners);

            // The server is asked for whenever a request comes: the hub makes it
            // after its JSON API, once it knows the versions of OCPI it speaks.
            RegisterMessageServerRoutes(
                () => RoamingHub.OCPIServer,
                OCPIServerPath,
                HubAccess.Partners,
                RoamingHub.PartnerNoun,
                [ "ocpi", "partner" ]
            );

        }

        #endregion

    }

}
