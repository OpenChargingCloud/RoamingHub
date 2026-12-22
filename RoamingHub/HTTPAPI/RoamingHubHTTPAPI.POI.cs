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

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod.HTTP;

using cloud.charging.open.protocols.WWCP.POI;
using cloud.charging.open.protocols.WWCP.Node.Web;

#endregion

namespace cloud.charging.open.RoamingHub
{

    /// <summary>
    /// The part of the JSON API that is about the points of interest: the roaming network operator this hub is,
    /// its keys replaced and its name changed, a new roaming network, and the parties and manufacturers this hub adds to
    /// the roaming networks it operates.
    /// </summary>
    /// <remarks>
    /// Only that: reading the roaming networks is the POI API's, below "/poi", public as it is; and what is in them
    /// changes by change sets their owners sign, submitted there as well. Its paths are those of the POI API: what
    /// the POI API serves at /poi/RNs/{id}/CSOs is added at /api/v1/poi/RNs/{id}/CSOs. Everything here but reading
    /// the operator signs with the keys of this hub, and is the permission poi:edit.
    /// </remarks>
    public partial class RoamingHubHTTPAPI
    {

        #region (private) RegisterPOIRoutes()

        /// <summary>
        /// Everything under /v1/poi.
        /// </summary>
        private void RegisterPOIRoutes()
        {

            AddHandler(HTTPPath.Root + "v1/poi/roamingNetworkOperator",                     GetRoamingNetworkOperator,  HTTPMethod.GET);
            AddHandler(HTTPPath.Root + "v1/poi/roamingNetworkOperator/signingKey/rotate",   request => PostRotateKey(request, POIKeyKind.Signing),   HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/roamingNetworkOperator/identityKey/rotate",  request => PostRotateKey(request, POIKeyKind.Identity),  HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/roamingNetworkOperator/name",                PutNetworkOperatorName,     HTTPMethod.PUT);
            AddHandler(HTTPPath.Root + "v1/poi/roamingNetworkOperator/holder",              PutNetworkOperatorHolder,   HTTPMethod.PUT);
            AddHandler(HTTPPath.Root + "v1/poi/RNs",                                        PostRoamingNetwork,         HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/waiting",                                    GetWaiting,                 HTTPMethod.GET);
            AddHandler(HTTPPath.Root + "v1/poi/compaction",                                 GetCompaction,              HTTPMethod.GET);
            AddHandler(HTTPPath.Root + "v1/poi/pushes",                                     GetPushes,                  HTTPMethod.GET);
            AddHandler(HTTPPath.Root + "v1/poi/pushes/tokens",                              PostPushToken,              HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/followed",                                   GetFollowed,                HTTPMethod.GET);
            AddHandler(HTTPPath.Root + "v1/poi/followed",                                   PostFollowed,               HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/followed/{roamingNetworkId}",                DeleteFollowed,             HTTPMethod.DELETE);
            AddHandler(HTTPPath.Root + "v1/poi/followed/{roamingNetworkId}/signatures",     PostFollowedSignature,      HTTPMethod.POST);

            // Who holds the keys of the operator of a roaming network, and the changes of that: see RoamingHub.Shareholders.cs.
            AddHandler(HTTPPath.Root + "v1/poi/shareholders/{roamingNetworkId}",                               GetShareholders,         HTTPMethod.GET);
            AddHandler(HTTPPath.Root + "v1/poi/shareholders/{roamingNetworkId}/requests",                      PostShareholderRequest,  HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/shareholders/{roamingNetworkId}/changes",                       PostChange,              HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/shareholders/{roamingNetworkId}/changes/{holder}/keyStatement", PostKeyStatement,        HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/shareholders/{roamingNetworkId}/join",                          PostJoin,                HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/shareholders/{roamingNetworkId}/admit/{holder}",                request => PostShareholderChange(request, ShareholderChangeKind.Admit),    HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/shareholders/{roamingNetworkId}/dismiss/{holder}",              request => PostShareholderChange(request, ShareholderChangeKind.Dismiss),  HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/shareholders/{roamingNetworkId}/rekey/{holder}",                request => PostShareholderChange(request, ShareholderChangeKind.AddKey),   HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/shareholders/{roamingNetworkId}/restate",                       request => PostShareholderChange(request, ShareholderChangeKind.Restate),  HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/shareholders/{roamingNetworkId}/pending",                       GetPending,              HTTPMethod.GET);
            AddHandler(HTTPPath.Root + "v1/poi/shareholders/{roamingNetworkId}/withdrawals",                   GetWithdrawals,          HTTPMethod.GET);
            AddHandler(HTTPPath.Root + "v1/poi/shareholders/{roamingNetworkId}/pending/{changeSetId}/approve", request => PostPendingDecision(request, true),   HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/shareholders/{roamingNetworkId}/pending/{changeSetId}/refuse",  request => PostPendingDecision(request, false),  HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/RNs/{roamingNetworkId}/{parties}",           PostParty,                  HTTPMethod.POST);
            // Variable as the path of a party, which a literal segment would hide.
            AddHandler(HTTPPath.Root + "v1/poi/RNs/{roamingNetworkId}/{parties}/{partyId}/{children}", PostCertificate, HTTPMethod.POST);
            AddHandler(HTTPPath.Root + "v1/poi/RNs/{roamingNetworkId}/{parties}/{partyId}/{children}", PutAccreditations, HTTPMethod.PUT);

        }

        #endregion


        #region (private) GetRoamingNetworkOperator(Request)

        /// <summary>
        /// GET /api/v1/poi/roamingNetworkOperator: the roaming network operator this hub is, as every roaming network
        /// it operates embeds it, with the public halves of its keys - public, as they are in every one of them.
        /// </summary>
        private Task<HTTPResponse> GetRoamingNetworkOperator(HTTPRequest Request)

            => Task.FromResult(
                   JSONResponse(Request,
                                HTTPStatusCode.OK,
                                RoamingHub.NetworkOperator.Operator.ToJSON(Embedded: true))
               );

        #endregion

        #region (private) PostRotateKey(Request, Kind)

        /// <summary>
        /// POST /api/v1/poi/roamingNetworkOperator/signingKey/rotate or …/identityKey/rotate: replace the current key
        /// of that kind of the roaming network operator this hub is by a new one, in every roaming network it makes
        /// and in every one it follows whose operator it holds keys of.
        /// </summary>
        /// <remarks>
        /// 200 with what became of it and the operator as it is now; 207 where a roaming network refused it, which
        /// keeps the key it names. An identity key is replaced in two changes of each roaming network, which wait for
        /// the other holders of the keys of its operator where several decide: "waiting" says where and for what,
        /// and asked again it goes on.
        /// </remarks>
        private async Task<HTTPResponse> PostRotateKey(HTTPRequest  Request,
                                                       POIKeyKind   Kind)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return refused;

            // In the roaming networks it makes, and in those it follows whose operator it holds keys of.
            var result = await RoamingHub.RotateNetworkOperatorKeyEverywhere(Kind);

            Log.Notice($"'{user.Id}' replaced the {(Kind == POIKeyKind.Signing ? "signing" : "identity")} key of the roaming network operator '{RoamingHub.NetworkOperator.Id}'.",
                       "poi", "web", "security");

            return NetworkOperatorUpdated(Request, result);

        }

        #endregion

        #region (private) PutNetworkOperatorName(Request)

        /// <summary>
        /// PUT /api/v1/poi/roamingNetworkOperator/name with {"name": "…"} or {"name": {"en": "…", …}}: give the roaming
        /// network operator this hub is a new name, in every roaming network it operates.
        /// </summary>
        /// <remarks>
        /// 200 with what became of it and the operator as it is now; 207 where a roaming network refused it; 400
        /// where there is no name.
        /// </remarks>
        private Task<HTTPResponse> PutNetworkOperatorName(HTTPRequest Request)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return Task.FromResult(refused);

            if (!TryParseJSONObject(Request, out var json, out var errorResponse))
                return Task.FromResult(errorResponse);

            var name = json["name"] switch {
                           JValue  { Type: JTokenType.String } text  => I18NString.Create(Languages.en, text.Value<String>()!.Trim()),
                           JObject                             texts => I18NString.Parse(texts),
                           _                                         => null
                       };

            if (name is null || name.IsNullOrEmpty() || name.FirstText().Trim().Length == 0)
                return Task.FromResult(ErrorJSON(Request, HTTPStatusCode.BadRequest, "A roaming network operator is renamed with {\"name\": \"…\"} or {\"name\": {\"en\": \"…\"}}."));

            var result = RoamingHub.RenameNetworkOperator(name);

            Log.Notice($"'{user.Id}' renamed the roaming network operator '{RoamingHub.NetworkOperator.Id}' to '{name.FirstText()}'.",
                       "poi", "web");

            return Task.FromResult(NetworkOperatorUpdated(Request, result));

        }

        #endregion

        #region (private) PutNetworkOperatorHolder(Request)

        /// <summary>
        /// PUT /api/v1/poi/roamingNetworkOperator/holder with {"holder": "…"}: name the organization this hub is as the
        /// holder of the keys of its roaming network operator, by a new identity key and a new signing key, in every
        /// roaming network it operates.
        /// </summary>
        /// <remarks>
        /// 200 with what became of it and the operator as it is now; 207 where a roaming network refused it, which
        /// keeps the keys it names; 400 where there is no name.
        /// </remarks>
        private Task<HTTPResponse> PutNetworkOperatorHolder(HTTPRequest Request)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return Task.FromResult(refused);

            if (!TryParseJSONObject(Request, out var json, out var errorResponse))
                return Task.FromResult(errorResponse);

            if (json["holder"] is not JValue { Type: JTokenType.String } text ||
                !HubRoamingNetworkOperator.IsHolderName(text.Value<String>()))
            {
                return Task.FromResult(ErrorJSON(Request, HTTPStatusCode.BadRequest, "The holder of the keys of a roaming network operator is named with {\"holder\": \"…\"}: a nonempty text without white space around it."));
            }

            var holder = text.Value<String>()!;
            var result = RoamingHub.NameNetworkOperatorHolder(holder);

            Log.Notice($"'{user.Id}' named '{holder}' as the holder of the keys of the roaming network operator '{RoamingHub.NetworkOperator.Id}'.",
                       "poi", "web", "security");

            return Task.FromResult(NetworkOperatorUpdated(Request, result));

        }

        #endregion

        #region (private) NetworkOperatorUpdated(Request, Update)

        private HTTPResponse NetworkOperatorUpdated(HTTPRequest                   Request,
                                                    RoamingNetworkOperatorUpdate  Update)
        {

            var json = Update.ToJSON();

            json[RoamingNetwork.PropertyKeys.Operator] = RoamingHub.NetworkOperator.Operator.ToJSON(Embedded: true);

            return JSONResponse(Request,
                                Update.Success ? HTTPStatusCode.OK : HTTPStatusCode.MultiStatus,
                                json);

        }

        #endregion

        #region (private) GetWaiting(Request)

        /// <summary>
        /// GET /api/v1/poi/waiting: what waits for somebody at this hub as a holder of the keys of an operator, per
        /// roaming network it makes or follows, {"waiting": {"{roamingNetworkId}": [ "…" ]}} - as the hub found it
        /// when it looked last; a roaming network nothing waits in is not named. Public, as what waits is where the
        /// roaming network is made.
        /// </summary>
        private Task<HTTPResponse> GetWaiting(HTTPRequest Request)

            => Task.FromResult(
                   JSONResponse(Request,
                                HTTPStatusCode.OK,
                                new JObject(new JProperty("waiting", new JObject(RoamingHub.WaitingHere.
                                                                                     OrderBy(network => network.Key.ToString(), StringComparer.OrdinalIgnoreCase).
                                                                                     Select (network => new JProperty(network.Key.ToString(), new JArray(network.Value)))))))
               );

        #endregion

        #region (private) GetCompaction(Request)

        /// <summary>
        /// GET /api/v1/poi/compaction: the roaming networks, made here or followed, whose stores keep growing as their
        /// compaction waits for the witnesses the "poi" section names, {"compaction": {"{roamingNetworkId}": {"witnessed",
        /// "requiredWitnesses", "text"}}} - as the last compaction found it; a roaming network that waits for none is not
        /// named. Public, as the commits kept are served by the POI API anyway. Where the section takes witnesses from the
        /// lists of curators as well, "trustLists": [ {"issuerId", "sequence", ..., "witnesses": [ {"id", "status", ...} ]} ]
        /// says how each stands - public too, as the lists are.
        /// </summary>
        private Task<HTTPResponse> GetCompaction(HTTPRequest Request)
        {

            var json = new JObject(new JProperty("compaction", new JObject(RoamingHub.WaitingForWitnesses.
                                                                               OrderBy(network => network.Key.ToString(), StringComparer.OrdinalIgnoreCase).
                                                                               Select (network => new JProperty(network.Key.ToString(), network.Value.ToJSON())))));

            var trustLists = RoamingHub.CompactionTrustLists;

            if (trustLists.Count > 0)
                json.Add("trustLists", new JArray(trustLists.Select(trustList => trustList.ToJSON())));

            return Task.FromResult(JSONResponse(Request, HTTPStatusCode.OK, json));

        }

        #endregion

        #region (private) GetPushes(Request) / PostPushToken(Request)

        /// <summary>
        /// GET /api/v1/poi/pushes: whose pushed commits the roaming networks here take - every one several make, this hub
        /// among them, and every one the "poi" section names peers for - {"pushes": {"{roamingNetworkId}": {"takes",
        /// "from"?, "anybody", "unknown"?, "text"}}, "tokens": [ "https://hub-a.example/poi" ], "refused"?: {"{server}":
        /// "{since}"}}: "tokens" the servers this hub shows a token at, never the tokens, "refused" those whose hub refused
        /// it, connected to without it until it is shown again. peers:read, as it names peers.
        /// </summary>
        private Task<HTTPResponse> GetPushes(HTTPRequest Request)
        {

            if (!TryAuthorize(Request, Permission.Read(HubAccess.Peers), false, out _, out var refused))
                return Task.FromResult(refused);

            var json = new JObject(new JProperty("pushes", new JObject(RoamingHub.CommitPushes.
                                                                           OrderBy(network => network.Key.ToString(), StringComparer.OrdinalIgnoreCase).
                                                                           Select (network => new JProperty(network.Key.ToString(), network.Value.ToJSON())))),
                                   new JProperty("tokens", new JArray(RoamingHub.PushTokenServers)));

            var tokensRefused = RoamingHub.RefusedPushTokens;

            if (tokensRefused.Count > 0)
                json.Add("refused", new JObject(tokensRefused.OrderBy(token => token.Key, StringComparer.OrdinalIgnoreCase).
                                                              Select (token => new JProperty(token.Key, token.Value.ToString("o")))));

            return Task.FromResult(JSONResponse(Request, HTTPStatusCode.OK, json));

        }

        /// <summary>
        /// POST /api/v1/poi/pushes/tokens with {"url": "…", "token": "…"}: show the given token at the given server from now
        /// on, its POI API, ~/poi, or a roaming network there - the token of the peer the other hub made for this one - and
        /// none, with "token": null. Kept beside the copies, never read back. poi:edit.
        /// </summary>
        /// <remarks>
        /// 200 with what became of it, 400 where the URL or the token is none.
        /// </remarks>
        private async Task<HTTPResponse> PostPushToken(HTTPRequest Request)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return refused;

            if (!TryParseJSONObject(Request, out var json, out var errorResponse))
                return errorResponse;

            if (json["url"] is not JValue { Type: JTokenType.String } url ||
                !json.TryGetValue("token", out var tokenJSON)              ||
                tokenJSON.Type is not (JTokenType.String or JTokenType.Null))
            {
                return ErrorJSON(Request, HTTPStatusCode.BadRequest, "A token is set with {\"url\": \"https://hub-a.example/poi\", \"token\": \"…\"}, and taken back with \"token\": null.");
            }

            var result = await RoamingHub.SetPushToken(url.Value<String>()!, tokenJSON.Type == JTokenType.Null ? null : tokenJSON.Value<String>());

            if (!result.Success)
                return ErrorJSON(Request, HTTPStatusCode.BadRequest, result.Message);

            Log.Notice($"'{user.Id}': {result.Message}", "poi", "web", "push", "security");

            return JSONResponse(Request,
                                HTTPStatusCode.OK,
                                new JObject(new JProperty("tokens",  new JArray(RoamingHub.PushTokenServers)),
                                            new JProperty("message", result.Message)));

        }

        #endregion

        #region (private) GetFollowed(Request) / PostFollowed(Request) / DeleteFollowed(Request)

        /// <summary>
        /// GET /api/v1/poi/followed: the roaming networks of other servers this hub follows, {"followed": [ {"@id",
        /// "url", "connected", "revision"?, "commit"?, "trustAnchor", "error"?} ]} - public, as their copies are.
        /// </summary>
        private Task<HTTPResponse> GetFollowed(HTTPRequest Request)

            => Task.FromResult(
                   JSONResponse(Request,
                                HTTPStatusCode.OK,
                                new JObject(new JProperty("followed", new JArray(RoamingHub.FollowedRoamingNetworks.Select(network => network.ToJSON())))))
               );

        /// <summary>
        /// POST /api/v1/poi/followed with {"trustAnchor": "…", "url"?: "…"}: follow a roaming network of another server
        /// by its trust anchor, the text of its QR code or its URL; at the given URL, ~/RNs/{RN_Id} there, or at the
        /// first one its trust anchor names.
        /// </summary>
        /// <remarks>
        /// 201 with what is followed once its copy is here, 202 where the other server did not give one in time and this
        /// hub keeps trying, 400 where it is nothing to follow, 409 where a roaming network of that identification is
        /// served here already.
        /// </remarks>
        private async Task<HTTPResponse> PostFollowed(HTTPRequest Request)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return refused;

            if (!TryParseJSONObject(Request, out var json, out var errorResponse))
                return errorResponse;

            if (json["trustAnchor"] is not JValue { Type: JTokenType.String } trustAnchor)
                return ErrorJSON(Request, HTTPStatusCode.BadRequest, "A roaming network is followed with {\"trustAnchor\": \"…\", \"url\"?: \"…\"}.");

            URL? url = null;

            if (json["url"] is JToken urlJSON)
            {

                if (urlJSON is not JValue { Type: JTokenType.String } urlText || !URL.TryParse(urlText.Value<String>()!, out var parsed))
                    return ErrorJSON(Request, HTTPStatusCode.BadRequest, "The \"url\" of a roaming network to follow is a URL, ~/RNs/{RN_Id} at the other server.");

                url = parsed;

            }

            var result = await RoamingHub.FollowRoamingNetwork(trustAnchor.Value<String>()!, url);

            if (!result.Success)
                return ErrorJSON(Request,
                                 result.Status == RoamingNetworkFollowingStatus.Exists
                                     ? HTTPStatusCode.Conflict
                                     : HTTPStatusCode.BadRequest,
                                 result.Message);

            Log.Notice($"'{user.Id}' had the roaming network '{result.RoamingNetworkId}' followed.", "poi", "web", "follow", "security");

            var followed = RoamingHub.FollowedRoamingNetworks.FirstOrDefault(network => network.Id == result.RoamingNetworkId)?.ToJSON() ?? [];

            followed["message"] = result.Message;

            return JSONResponse(Request,
                                result.Status == RoamingNetworkFollowingStatus.Synchronized
                                    ? HTTPStatusCode.Created
                                    : HTTPStatusCode.Accepted,
                                followed);

        }

        /// <summary>
        /// DELETE /api/v1/poi/followed/{roamingNetworkId}: follow it no longer; its copy here is deleted.
        /// </summary>
        /// <remarks>
        /// 200 with what became of it, 404 where this hub follows no such roaming network.
        /// </remarks>
        private async Task<HTTPResponse> DeleteFollowed(HTTPRequest Request)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return refused;

            var parameters = Request.ParsedURLParameters;

            if (parameters.Length < 1 || !RoamingNetwork_Id.TryParse(parameters[0], out var roamingNetworkId))
                return ErrorJSON(Request, HTTPStatusCode.NotFound, "A roaming network is followed no longer at .../followed/{roamingNetworkId}.");

            var result = await RoamingHub.UnfollowRoamingNetwork(roamingNetworkId);

            if (!result.Success)
                return ErrorJSON(Request, HTTPStatusCode.NotFound, result.Message);

            Log.Notice($"'{user.Id}' had the roaming network '{roamingNetworkId}' followed no longer.", "poi", "web", "follow", "security");

            return JSONResponse(Request,
                                HTTPStatusCode.OK,
                                new JObject(new JProperty("@id", roamingNetworkId.ToString()), new JProperty("message", result.Message)));

        }

        #endregion

        #region (private) PostFollowedSignature(Request)

        /// <summary>
        /// POST /api/v1/poi/followed/{roamingNetworkId}/signatures with {"commit"?: "…"}: sign a commit of a roaming
        /// network followed, its head unless one is named, as one of the holders of the keys of its operator, and send
        /// the signature to the server followed.
        /// </summary>
        /// <remarks>
        /// 201 once it is signed and taken there, 200 where the commit has a signature of this hub already, 404 where
        /// the roaming network is not followed or has no such commit here, 409 where this hub holds no key of its
        /// operator, 502 where the server followed did not take it.
        /// </remarks>
        private async Task<HTTPResponse> PostFollowedSignature(HTTPRequest Request)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return refused;

            var parameters = Request.ParsedURLParameters;

            if (parameters.Length < 1 || !RoamingNetwork_Id.TryParse(parameters[0], out var roamingNetworkId))
                return ErrorJSON(Request, HTTPStatusCode.NotFound, "A commit of a roaming network followed is signed at .../followed/{roamingNetworkId}/signatures.");

            RoamingNetworkCommit_Id? commitId = null;

            if (Request.HTTPBody is { Length: > 0 })
            {

                if (!TryParseJSONObject(Request, out var json, out var errorResponse))
                    return errorResponse;

                if (json["commit"] is JToken commitJSON)
                {

                    if (commitJSON is not JValue { Type: JTokenType.String } commitText || !RoamingNetworkCommit_Id.TryParse(commitText.Value<String>()!, out var parsed))
                        return ErrorJSON(Request, HTTPStatusCode.BadRequest, "The \"commit\" to sign is the identification of a commit.");

                    commitId = parsed;

                }

            }

            var result = await RoamingHub.SignCommitAsHolder(roamingNetworkId, commitId);

            if (!result.Success)
                return ErrorJSON(Request,
                                 result.Status switch {
                                     RoamingNetworkCommitSigningStatus.NoShareholder  => HTTPStatusCode.Conflict,
                                     RoamingNetworkCommitSigningStatus.Refused        => HTTPStatusCode.BadGateway,
                                     _                                                => HTTPStatusCode.NotFound
                                 },
                                 result.Message);

            if (result.Status == RoamingNetworkCommitSigningStatus.Signed)
                Log.Notice($"'{user.Id}' had the commit '{result.Commit?.Id}' of the roaming network '{roamingNetworkId}' signed.", "poi", "web", "follow", "security");

            return JSONResponse(Request,
                                result.Status == RoamingNetworkCommitSigningStatus.Signed
                                    ? HTTPStatusCode.Created
                                    : HTTPStatusCode.OK,
                                new JObject(
                                    new JProperty("message",     result.Message),
                                    new JProperty("commit",      result.Commit?.Id.ToString()),
                                    new JProperty("signatures",  new JArray(result.Commit?.Signatures.Select(signature => signature.ToJSON(Embedded: true)) ?? []))
                                ));

        }

        #endregion

        #region (private) Shareholders: GetShareholders / PostShareholderRequest / PostKeyStatement / PostJoin / PostShareholderChange

        private HTTPResponse ShareholderResponse(HTTPRequest              Request,
                                                 ShareholderChangeResult  Result,
                                                 Boolean                  FromAnotherHub)

            => Result.Success
                   ? JSONResponse(Request,
                                  Result.Status switch {
                                      ShareholderChangeStatus.Committed  => HTTPStatusCode.Created,
                                      ShareholderChangeStatus.Waiting    => HTTPStatusCode.Accepted,
                                      _                                  => HTTPStatusCode.OK
                                  },
                                  new JObject(
                                      new JProperty("status",   Result.Status.ToString().ToLowerInvariant()),
                                      new JProperty("message",  Result.Message)
                                  ))
                   : ErrorJSON(Request,
                               Result.Status switch {
                                   ShareholderChangeStatus.NotFound  => HTTPStatusCode.NotFound,
                                   ShareholderChangeStatus.Refused   => FromAnotherHub ? HTTPStatusCode.Conflict : HTTPStatusCode.BadGateway,
                                   _                                 => HTTPStatusCode.BadRequest
                               },
                               Result.Message);

        /// <summary>
        /// GET /api/v1/poi/shareholders/{roamingNetworkId}: who holds the keys of the operator of a roaming network
        /// this hub makes or follows, how many of them decide, and the changes of that waiting - public, as all of it
        /// is signed. "followed" says whether it is a copy here, whose changes waiting are asked where it is followed
        /// and missing where that did not answer; "thisHub" the holder this hub is there, if it is one.
        /// </summary>
        private async Task<HTTPResponse> GetShareholders(HTTPRequest Request)

            => Request.ParsedURLParameters.Length >= 1 &&
               RoamingNetwork_Id.TryParse(Request.ParsedURLParameters[0], out var roamingNetworkId) &&
               await RoamingHub.ShareholdersSeenOf(roamingNetworkId) is JObject shareholders
                   ? JSONResponse(Request, HTTPStatusCode.OK, shareholders)
                   : ErrorJSON   (Request, HTTPStatusCode.NotFound, "This hub serves no such roaming network.");

        /// <summary>
        /// POST /api/v1/poi/shareholders/{roamingNetworkId}/requests: a hub following the roaming network asks to hold
        /// the keys of its operator as well, {"identityKey", "signingKeyCertificate", "keyStatement", "url"?} - from
        /// everybody, as it proves itself: the key statement is signed by the identity key it names.
        /// </summary>
        private Task<HTTPResponse> PostShareholderRequest(HTTPRequest Request)
        {

            if (Request.ParsedURLParameters.Length < 1 || !RoamingNetwork_Id.TryParse(Request.ParsedURLParameters[0], out var roamingNetworkId))
                return Task.FromResult(ErrorJSON(Request, HTTPStatusCode.NotFound, "This hub makes no such roaming network."));

            // As the text it is: a timestamp is signed as it is written.
            if (RoamingHub.ReadJSON(Request.HTTPBody is { Length: > 0 } body ? System.Text.Encoding.UTF8.GetString(body) : "") is not JObject json)
                return Task.FromResult(ErrorJSON(Request, HTTPStatusCode.BadRequest, "The request must be a JSON object."));

            return Task.FromResult(ShareholderResponse(Request, RoamingHub.TakeShareholderRequest(roamingNetworkId, json), true));

        }

        /// <summary>
        /// POST /api/v1/poi/shareholders/{roamingNetworkId}/changes: a change of the holders as another holder's hub
        /// has it waiting, as GET …/shareholders/{roamingNetworkId} tells it there - from everybody, as its key
        /// statement and every signature of it are verified.
        /// </summary>
        private Task<HTTPResponse> PostChange(HTTPRequest Request)
        {

            if (Request.ParsedURLParameters.Length < 1 || !RoamingNetwork_Id.TryParse(Request.ParsedURLParameters[0], out var roamingNetworkId))
                return Task.FromResult(ErrorJSON(Request, HTTPStatusCode.NotFound, "This hub serves no such roaming network."));

            // As the text it is: a timestamp is signed as it is written.
            if (RoamingHub.ReadJSON(Request.HTTPBody is { Length: > 0 } body ? System.Text.Encoding.UTF8.GetString(body) : "") is not JObject json)
                return Task.FromResult(ErrorJSON(Request, HTTPStatusCode.BadRequest, "The request must be a JSON object."));

            return Task.FromResult(ShareholderResponse(Request, RoamingHub.TakeShareholderChange(roamingNetworkId, json), true));

        }

        /// <summary>
        /// POST /api/v1/poi/shareholders/{roamingNetworkId}/changes/{holder}/keyStatement: the key statement of a
        /// change waiting, with the signature of another holder - from everybody, as each signature is verified.
        /// </summary>
        private Task<HTTPResponse> PostKeyStatement(HTTPRequest Request)
        {

            if (Request.ParsedURLParameters.Length < 2 || !RoamingNetwork_Id.TryParse(Request.ParsedURLParameters[0], out var roamingNetworkId))
                return Task.FromResult(ErrorJSON(Request, HTTPStatusCode.NotFound, "This hub makes no such roaming network."));

            if (RoamingHub.ReadJSON(Request.HTTPBody is { Length: > 0 } body ? System.Text.Encoding.UTF8.GetString(body) : "") is not JObject json)
                return Task.FromResult(ErrorJSON(Request, HTTPStatusCode.BadRequest, "The request must be a JSON object."));

            // "-" where the change names no holder: the keys stated anew, by all of them.
            var holder = Uri.UnescapeDataString(Request.ParsedURLParameters[1]);

            return Task.FromResult(ShareholderResponse(Request,
                                                       RoamingHub.TakeKeyStatementSignatures(roamingNetworkId, holder == "-" ? "" : holder, json),
                                                       true));

        }

        /// <summary>
        /// POST /api/v1/poi/shareholders/{roamingNetworkId}/join with {"url"?: "…"}: ask to hold the keys of the
        /// operator of a roaming network this hub follows, or sign the change set admitting it once it waits.
        /// </summary>
        private async Task<HTTPResponse> PostJoin(HTTPRequest Request)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return refused;

            if (Request.ParsedURLParameters.Length < 1 || !RoamingNetwork_Id.TryParse(Request.ParsedURLParameters[0], out var roamingNetworkId))
                return ErrorJSON(Request, HTTPStatusCode.NotFound, "This hub follows no such roaming network.");

            URL? url = null;

            if (Request.HTTPBody is { Length: > 0 })
            {

                if (!TryParseJSONObject(Request, out var json, out var errorResponse))
                    return errorResponse;

                if (json["url"] is JToken urlJSON)
                {

                    if (urlJSON.Type != JTokenType.String || !URL.TryParse(urlJSON.Value<String>()!, out var parsed))
                        return ErrorJSON(Request, HTTPStatusCode.BadRequest, "The \"url\" of the copy of this hub is a URL, ~/RNs/{RN_Id} over https.");

                    url = parsed;

                }

            }

            var result = await RoamingHub.JoinRoamingNetworkOperator(roamingNetworkId, url);

            if (result.Success)
                Log.Notice($"'{user.Id}' had this hub ask to hold, or sign for holding, the keys of the operator of the roaming network '{roamingNetworkId}'.", "poi", "web", "shareholders", "security");

            return ShareholderResponse(Request, result, false);

        }

        /// <summary>
        /// POST /api/v1/poi/shareholders/{roamingNetworkId}/admit/{holder}, …/dismiss/{holder} or …/rekey/{holder}:
        /// admit who asked, dismiss a holder, or agree to a holder replacing its identity key, as far as this hub can
        /// right now; …/restate: state the keys of the operator anew.
        /// </summary>
        private async Task<HTTPResponse> PostShareholderChange(HTTPRequest            Request,
                                                               ShareholderChangeKind  Kind)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return refused;

            var needsHolder = Kind != ShareholderChangeKind.Restate;

            if (Request.ParsedURLParameters.Length < (needsHolder ? 2 : 1) || !RoamingNetwork_Id.TryParse(Request.ParsedURLParameters[0], out var roamingNetworkId))
                return ErrorJSON(Request, HTTPStatusCode.NotFound, "This hub serves no such roaming network.");

            var holder = needsHolder ? Uri.UnescapeDataString(Request.ParsedURLParameters[1]) : "";

            var result = Kind switch {
                             ShareholderChangeKind.Admit    => await RoamingHub.AdmitShareholder   (roamingNetworkId, holder),
                             ShareholderChangeKind.Dismiss  => await RoamingHub.DismissShareholder (roamingNetworkId, holder),
                             ShareholderChangeKind.AddKey   => await RoamingHub.RekeyShareholder   (roamingNetworkId, holder),
                             _                              => await RoamingHub.RestateOperatorKeys(roamingNetworkId)
                         };

            if (result.Success)
                Log.Notice(Kind switch {
                               ShareholderChangeKind.Restate  => $"'{user.Id}' had this hub sign for stating the keys of the operator of the roaming network '{roamingNetworkId}' anew.",
                               ShareholderChangeKind.AddKey   => $"'{user.Id}' had this hub sign for '{holder}' replacing its identity key as a holder of the keys of the operator of the roaming network '{roamingNetworkId}'.",
                               _                              => $"'{user.Id}' had this hub sign for {(Kind == ShareholderChangeKind.Admit ? "admitting" : "dismissing")} '{holder}' as a holder of the keys of the operator of the roaming network '{roamingNetworkId}'."
                           },
                           "poi", "web", "shareholders", "security");

            return ShareholderResponse(Request, result, false);

        }

        /// <summary>
        /// GET /api/v1/poi/shareholders/{roamingNetworkId}/pending: the change sets of a roaming network waiting for
        /// signatures, {"pendingChangeSets": [ {"status", "changeSet", "missing"} ]}; for one followed, as the server
        /// followed tells them. Public, as they are there.
        /// </summary>
        private async Task<HTTPResponse> GetPending(HTTPRequest Request)

            => Request.ParsedURLParameters.Length >= 1 &&
               RoamingNetwork_Id.TryParse(Request.ParsedURLParameters[0], out var roamingNetworkId) &&
               await RoamingHub.PendingChangeSetsOf(roamingNetworkId) is JArray pending
                   ? JSONResponse(Request, HTTPStatusCode.OK, new JObject(new JProperty("pendingChangeSets", pending)))
                   : ErrorJSON   (Request, HTTPStatusCode.NotFound, "This hub serves no such roaming network, or where it is followed could not be asked.");

        /// <summary>
        /// GET /api/v1/poi/shareholders/{roamingNetworkId}/withdrawals: the withdrawals of change sets of the roaming
        /// network this hub knows, {"withdrawals": [ … ]}, for the other holders' hubs to withdraw them as well. Public:
        /// each is signed by an owner of a change of its change set.
        /// </summary>
        private Task<HTTPResponse> GetWithdrawals(HTTPRequest Request)

            => Task.FromResult(
                   Request.ParsedURLParameters.Length >= 1 &&
                   RoamingNetwork_Id.TryParse(Request.ParsedURLParameters[0], out var roamingNetworkId) &&
                   RoamingHub.POI.TryGetRoamingNetworkHistory(roamingNetworkId, out _)
                       ? JSONResponse(Request, HTTPStatusCode.OK, new JObject(new JProperty("withdrawals", new JArray(RoamingHub.WithdrawalsOf(roamingNetworkId).Select(withdrawal => withdrawal.ToJSON())))))
                       : ErrorJSON   (Request, HTTPStatusCode.NotFound, "This hub serves no such roaming network.")
               );

        /// <summary>
        /// POST /api/v1/poi/shareholders/{roamingNetworkId}/pending/{changeSetId}/approve or …/refuse: sign a change set
        /// waiting for signatures as one of the holders of the keys of the operator, or withdraw it.
        /// </summary>
        private async Task<HTTPResponse> PostPendingDecision(HTTPRequest  Request,
                                                             Boolean      Approve)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return refused;

            if (Request.ParsedURLParameters.Length < 2                                                    ||
                !RoamingNetwork_Id.TryParse(Request.ParsedURLParameters[0], out var roamingNetworkId)     ||
                !ChangeSet_Id.     TryParse(Request.ParsedURLParameters[1], out var changeSetId))
            {
                return ErrorJSON(Request, HTTPStatusCode.NotFound, "A change set waiting is approved or refused at .../shareholders/{roamingNetworkId}/pending/{changeSetId}/approve | refuse.");
            }

            var result = Approve
                             ? await RoamingHub.ApprovePendingChangeSet(roamingNetworkId, changeSetId)
                             : await RoamingHub.RefusePendingChangeSet (roamingNetworkId, changeSetId);

            if (result.Success)
                Log.Notice($"'{user.Id}' had this hub {(Approve ? "sign" : "withdraw")} the change set '{changeSetId}' of the roaming network '{roamingNetworkId}'.", "poi", "web", "shareholders", "security");

            return ShareholderResponse(Request, result, false);

        }

        #endregion

        #region (private) PostRoamingNetwork(Request)

        /// <summary>
        /// POST /api/v1/poi/RNs with {"@id", "name"?, "description"?}: make a new roaming network,
        /// operated by this hub.
        /// </summary>
        /// <remarks>
        /// 201 with the network as the POI API lists it and its genesis commit; 400 where it is no roaming network
        /// this hub makes, 409 where there is one of that identification already, 500 where its store could not be
        /// written.
        /// </remarks>
        private Task<HTTPResponse> PostRoamingNetwork(HTTPRequest Request)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return Task.FromResult(refused);

            if (!TryParseJSONObject(Request, out var json, out var errorResponse))
                return Task.FromResult(errorResponse);

            var result = RoamingHub.CreateRoamingNetwork(json);

            if (!result.Success || result.History is null)
                return Task.FromResult(
                           ErrorJSON(Request,
                                     result.Status switch {
                                         RoamingNetworkCreationStatus.Exists    => HTTPStatusCode.Conflict,
                                         RoamingNetworkCreationStatus.NotSaved  => HTTPStatusCode.InternalServerError,
                                         _                                      => HTTPStatusCode.BadRequest
                                     },
                                     result.Message)
                       );

            var network = result.History.Head.RoamingNetwork;

            Log.Notice($"'{user.Id}' made the roaming network '{network.Id}', operated by this hub, '{RoamingHub.NetworkOperator.Id}'.",
                       "poi", "web", "security");

            var summary = new JObject(new JProperty("@id", network.Id.ToString()));

            if (!network.Name.IsNullOrEmpty())
                summary["name"]         = network.Name.ToJSON();

            if (!network.Description.IsNullOrEmpty())
                summary["description"]  = network.Description.ToJSON();

            summary[RoamingNetwork.PropertyKeys.Operator] = new JObject(new JProperty("@id", RoamingHub.NetworkOperator.Id.ToString()));

            return Task.FromResult(
                       JSONResponse(Request,
                                    HTTPStatusCode.Created,
                                    new JObject(
                                        new JProperty("message",         result.Message),
                                        new JProperty("roamingNetwork",  summary),
                                        new JProperty("revision",        result.History.Head.Commit.Revision),
                                        new JProperty("commitId",        result.History.Head.Commit.Id.ToString())
                                    ))
                   );

        }

        #endregion

        #region (private) PostCertificate(Request)

        /// <summary>
        /// POST /api/v1/poi/RNs/{roamingNetworkId}/CABs/{conformityAssessmentBodyId}/TSCs with a transparency software
        /// certificate as POI 3 writes it: add it for a conformity assessment body without keys, signed by this hub in its
        /// place. 201 with the commit; 400 where the certificate is invalid or the body has keys of its own, and so signs
        /// its certificates itself; 404 where there is no such roaming network or body, 403 where another roaming network
        /// operator operates it, 409 where it has the certificate already, 422 where its history refused the commit.
        /// </summary>
        private Task<HTTPResponse> PostCertificate(HTTPRequest Request)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return Task.FromResult(refused);

            var parameters = Request.ParsedURLParameters;

            if (parameters.Length < 4 || parameters[1] != "CABs" || parameters[3] != "TSCs" || !RoamingNetwork_Id.TryParse(parameters[0], out var roamingNetworkId))
                return Task.FromResult(ErrorJSON(Request, HTTPStatusCode.NotFound, "A certificate is added at .../RNs/{roamingNetworkId}/CABs/{conformityAssessmentBodyId}/TSCs."));

            if (!TryParseJSONObject(Request, out var json, out var errorResponse))
                return Task.FromResult(errorResponse);

            var result = RoamingHub.AddTransparencySoftwareCertificate(roamingNetworkId, parameters[2], json);

            if (!result.Success || result.Commit is null)
                return Task.FromResult(
                           ErrorJSON(Request,
                                     result.Status switch {
                                         RoamingNetworkPartyStatus.UnknownRoamingNetwork  => HTTPStatusCode.NotFound,
                                         RoamingNetworkPartyStatus.NotOperatedHere        => HTTPStatusCode.Forbidden,
                                         RoamingNetworkPartyStatus.Exists                 => HTTPStatusCode.Conflict,
                                         RoamingNetworkPartyStatus.Refused                => HTTPStatusCode.UnprocessableEntity,
                                         _                                                => HTTPStatusCode.BadRequest
                                     },
                                     result.Message)
                       );

            Log.Notice($"'{user.Id}' added the transparency software certificate '{json["@id"]}' of the conformity assessment body '{parameters[2]}' to the roaming network '{roamingNetworkId}', " +
                       $"signed by this hub, '{RoamingHub.NetworkOperator.Id}', in the place of the body.",
                       "poi", "web", "security");

            return Task.FromResult(
                       JSONResponse(Request,
                                    HTTPStatusCode.Created,
                                    new JObject(
                                        new JProperty("message",   result.Message),
                                        new JProperty("revision",  result.Commit.Revision),
                                        new JProperty("commitId",  result.Commit.Id.ToString())
                                    ))
                   );

        }

        #endregion

        #region (private) PutAccreditations(Request)

        /// <summary>
        /// PUT /api/v1/poi/RNs/{roamingNetworkId}/CLs/{calibrationLaboratoryId}/accreditations with the accreditations of a
        /// calibration laboratory, all of them, as POI 3 writes them, [{"accreditationBody", "number", "standard",
        /// "itemTypes", "validFrom", "validUntil", "scope"?, "scopeURL"?}, ...], none removing them: in the place of
        /// those it has, stated by this hub as the roaming network operator (SPECIFICATION.md of WWCP POI, 4.1).
        /// </summary>
        /// <remarks>
        /// 201 with the commit; 202 with the change set where it waits for the other holders of the keys of the roaming
        /// network operator, {message, status: "pending", changeSetId, changeSet, missing}; 400 where an accreditation is
        /// invalid or given twice, 404 where there is no such roaming network or laboratory, 403 where another roaming
        /// network operator operates it, 409 where another laboratory holds an accreditation or the laboratory has these
        /// already, 422 where its history refused the commit.
        /// </remarks>
        private Task<HTTPResponse> PutAccreditations(HTTPRequest Request)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return Task.FromResult(refused);

            var parameters = Request.ParsedURLParameters;

            if (parameters.Length < 4 || parameters[1] != "CLs" || parameters[3] != "accreditations" || !RoamingNetwork_Id.TryParse(parameters[0], out var roamingNetworkId))
                return Task.FromResult(ErrorJSON(Request, HTTPStatusCode.NotFound, "Accreditations are put at .../RNs/{roamingNetworkId}/CLs/{calibrationLaboratoryId}/accreditations."));

            JArray json;

            try
            {
                // Its timestamps the text they are written as, which an accreditation reads.
                json = JArray.Load(new Newtonsoft.Json.JsonTextReader(new StringReader(Request.HTTPBodyAsUTF8String ?? "")) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None });
            }
            catch (Exception e)
            {
                return Task.FromResult(ErrorJSON(Request, HTTPStatusCode.BadRequest, $"The request body must be a JSON array of accreditations: {e.Message}"));
            }

            var result = RoamingHub.SetAccreditations(roamingNetworkId, parameters[2], json);

            // Waiting for the other holders of the keys of the roaming network operator.
            if (result.Status == RoamingNetworkPartyStatus.Pending && result.ChangeSet is not null)
            {

                Log.Notice($"'{user.Id}' stated {json.Count} accreditation(s) of the calibration laboratory '{parameters[2]}' of the roaming network '{roamingNetworkId}', signed by this hub, '{RoamingHub.NetworkOperator.Id}': " +
                           $"the change set '{result.ChangeSet.Id}' waits for the other holders of the keys of the roaming network operator.",
                           "poi", "web", "security");

                return Task.FromResult(
                           JSONResponse(Request,
                                        HTTPStatusCode.Accepted,
                                        new JObject(
                                            new JProperty("message",      result.Message),
                                            new JProperty("status",       "pending"),
                                            new JProperty("changeSetId",  result.ChangeSet.Id.ToString()),
                                            new JProperty("changeSet",    result.ChangeSet.ToJSON()),
                                            new JProperty("missing",      new JArray(result.Missing ?? []))
                                        ))
                       );

            }

            if (!result.Success || result.Commit is null)
                return Task.FromResult(
                           ErrorJSON(Request,
                                     result.Status switch {
                                         RoamingNetworkPartyStatus.UnknownRoamingNetwork  => HTTPStatusCode.NotFound,
                                         RoamingNetworkPartyStatus.NotOperatedHere        => HTTPStatusCode.Forbidden,
                                         RoamingNetworkPartyStatus.Exists                 => HTTPStatusCode.Conflict,
                                         RoamingNetworkPartyStatus.Refused                => HTTPStatusCode.UnprocessableEntity,
                                         _                                                => HTTPStatusCode.BadRequest
                                     },
                                     result.Message)
                       );

            Log.Notice($"'{user.Id}' stated {json.Count} accreditation(s) of the calibration laboratory '{parameters[2]}' of the roaming network '{roamingNetworkId}', signed by this hub, '{RoamingHub.NetworkOperator.Id}'.",
                       "poi", "web", "security");

            return Task.FromResult(
                       JSONResponse(Request,
                                    HTTPStatusCode.Created,
                                    new JObject(
                                        new JProperty("message",   result.Message),
                                        new JProperty("revision",  result.Commit.Revision),
                                        new JProperty("commitId",  result.Commit.Id.ToString())
                                    ))
                   );

        }

        #endregion

        #region (private) PostParty(Request)

        /// <summary>
        /// POST /api/v1/poi/RNs/{roamingNetworkId}/{CSOs | EMPs | GOs | POs | CSMs | EMMs | TSMs | CABs | CLs}, the path
        /// the POI API lists them at, with the party as POI 3 writes it, {"@id", "name"?, ..., "signingKeys",
        /// "identityKeys"}, its public keys: add it to a roaming network this hub operates, signed by this hub.
        /// </summary>
        /// <remarks>
        /// 202 with the change set that adds it, waiting for the signatures of its identity keys, as the proof that it
        /// holds them: {message, status: "pending", changeSetId, changeSet, missing}; 201 with the commit that added a
        /// grid operator or a conformity assessment body without keys; 400 where it is no party this hub adds, 404
        /// where there is no such roaming network, 403 where another roaming network operator operates it, 409 where it
        /// has that party already, 422 where its history refused the commit.
        /// </remarks>
        private Task<HTTPResponse> PostParty(HTTPRequest Request)
        {

            if (!TryAuthorize(Request, Permission.Edit(HubAccess.POI), true, out var user, out var refused))
                return Task.FromResult(refused);

            var parameters = Request.ParsedURLParameters;

            if (parameters.Length < 2 ||
                !RoamingNetwork_Id.TryParse(parameters[0], out var roamingNetworkId) ||
                !RoamingHub.PartyTypes.TryGetValue(parameters[1], out var entityType))
            {
                return Task.FromResult(
                           ErrorJSON(Request,
                                     HTTPStatusCode.NotFound,
                                     $"A party is added at .../RNs/{{roamingNetworkId}}/{{{String.Join(" | ", RoamingHub.PartyTypes.Keys)}}}.")
                       );
            }

            if (!TryParseJSONObject(Request, out var json, out var errorResponse))
                return Task.FromResult(errorResponse);

            var result = RoamingHub.AddParty(roamingNetworkId, entityType, json);

            // Waiting for the signatures of its identity keys, as the proof that it holds them.
            if (result.Status == RoamingNetworkPartyStatus.Pending && result.ChangeSet is not null)
            {

                Log.Notice($"'{user.Id}' asked to add the {entityType} '{json["@id"]}' to the roaming network '{roamingNetworkId}', signed by this hub, '{RoamingHub.NetworkOperator.Id}': " +
                           $"the change set '{result.ChangeSet.Id}' waits for the signatures of its identity keys.",
                           "poi", "web", "security");

                return Task.FromResult(
                           JSONResponse(Request,
                                        HTTPStatusCode.Accepted,
                                        new JObject(
                                            new JProperty("message",      result.Message),
                                            new JProperty("status",       "pending"),
                                            new JProperty("changeSetId",  result.ChangeSet.Id.ToString()),
                                            new JProperty("changeSet",    result.ChangeSet.ToJSON()),
                                            new JProperty("missing",      new JArray(result.Missing ?? []))
                                        ))
                       );

            }

            if (!result.Success || result.Commit is null)
                return Task.FromResult(
                           ErrorJSON(Request,
                                     result.Status switch {
                                         RoamingNetworkPartyStatus.UnknownRoamingNetwork  => HTTPStatusCode.NotFound,
                                         RoamingNetworkPartyStatus.NotOperatedHere        => HTTPStatusCode.Forbidden,
                                         RoamingNetworkPartyStatus.Exists                 => HTTPStatusCode.Conflict,
                                         RoamingNetworkPartyStatus.Refused                => HTTPStatusCode.UnprocessableEntity,
                                         _                                                => HTTPStatusCode.BadRequest
                                     },
                                     result.Message)
                       );

            Log.Notice($"'{user.Id}' added the {entityType} '{json["@id"]}' to the roaming network '{roamingNetworkId}', signed by this hub, '{RoamingHub.NetworkOperator.Id}'.",
                       "poi", "web", "security");

            return Task.FromResult(
                       JSONResponse(Request,
                                    HTTPStatusCode.Created,
                                    new JObject(
                                        new JProperty("message",   result.Message),
                                        new JProperty("revision",  result.Commit.Revision),
                                        new JProperty("commitId",  result.Commit.Id.ToString())
                                    ))
                   );

        }

        #endregion

    }

}
