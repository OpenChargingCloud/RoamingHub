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

using cloud.charging.open.protocols.WWCP.Node.CommandLine;

#endregion

namespace cloud.charging.open.RoamingHub.CommandLine
{

    /// <summary>
    /// 'partners': where the WebSocket server of OCPI is, and every roaming
    /// partner that connects to it - its connection, what it signs in with, and
    /// whether it is connected - and the partners this hub connects to.
    /// </summary>
    public class PartnersCommand(HubCLI CLI) : MessageServerCommand(CLI, CommandName, () => CLI.Hub.OCPIServer, HubAccess.Partners)
    {

        /// <summary>
        /// What the command is typed as.
        /// </summary>
        public const String CommandName = "partners";

    }


    /// <summary>
    /// 'partnerKeys': the SSH keys the roaming partners sign in to OCPI over SSH with.
    /// </summary>
    public class PartnerKeysCommand(HubCLI CLI) : MessageServerKeysCommand(CLI, CommandName, () => CLI.Hub.OCPIServer, HubAccess.Partners)
    {

        /// <summary>
        /// What the command is typed as.
        /// </summary>
        public const String CommandName = "partnerKeys";

    }


    /// <summary>
    /// 'partnerPins': the key pins the roaming partners sign in to the WebSocket port of OCPI with.
    /// </summary>
    public class PartnerPinsCommand(HubCLI CLI) : MessageServerPinsCommand(CLI, CommandName, () => CLI.Hub.OCPIServer, HubAccess.Partners)
    {

        /// <summary>
        /// What the command is typed as.
        /// </summary>
        public const String CommandName = "partnerPins";

    }

}
