# Working on RoamingHub

These instructions apply to this repository: the roaming hub as a library,
its web interface and its tests. The program that starts it is
[RoamingHubCLI](https://github.com/OpenChargingCloud/RoamingHubCLI), which has
an `AGENTS.md` of its own. Use English for code, comments, documentation and
commit messages.

## Find the right file

| What | Where |
| --- | --- |
| The hub: how it is built, started and stopped | `RoamingHub/RoamingHub.cs` |
| Its sections of the configuration file | `RoamingHub/Configuration/` |
| Roles and permissions of a hub | `RoamingHub/HubAccess.cs` |
| JSON API | `RoamingHub/HTTPAPI/` |
| OCPI: what all versions share / each version | `RoamingHub/RoamingHub.OCPI.cs` / `RoamingHub/OCPI/` |
| HubClientInfo, traffic, partners over a WebSocket or SSH | `RoamingHub/RoamingHub.HubClientInfo.cs`, `.Traffic.cs`, `.Partners.cs` |
| Points of interest: storage, status, trust lists, configured networks | `RoamingHub/RoamingHub.POI*.cs` |
| Following the roaming networks of other hubs | `RoamingHub/RoamingHub.Follow.cs` |
| Several hubs operating one roaming network | `RoamingHub/RoamingHub.Shareholders*.cs`, `.Pending.cs`, `.Attestations.cs` |
| The hub as a roaming network operator, its keys | `RoamingHub/RoamingHub.RoamingNetworkOperator*.cs` |
| DATEX II and the Mobilithek | `RoamingHub/RoamingHub.DatexII.cs` |
| Commands typed at the prompt | `RoamingHub/CommandLine/` |
| Web interface (TypeScript, SCSS) | `RoamingHub/Frontend/` |
| Tests | `RoamingHubTests/` |

Read first: [README.md](README.md), which says what the hub does and why, and
[SHAREHOLDERS.md](SHAREHOLDERS.md) before you touch anything about several
hubs operating one roaming network. Known findings are in `OCPI-ISSUES.md` and
`POI3-ISSUES.md` of RoamingHubCLI.

## Put a change where it belongs

- `RoamingHub` derives from `WWCPNode`, and `RoamingHubHTTPAPI` from
  `NodeHTTPAPI`. What every kind of node does alike - accounts, log, DNS, time,
  certificates, configuration file, their routes and pages - goes into
  WWCP_Node, not in here.
- A page or a helper every node could use goes into `WWCP_Node/Frontend/src`,
  imported here as `@node/...`.
- The protocol and its data model belong into WWCP_OCPI, WWCP_POI or
  WWCP_DatexII. Fix a bug in the library that has it.
- This library has no `Main`. Whatever is only about starting the program
  belongs into RoamingHubCLI.

## Build and test

The projects reference their siblings by path (`..\..\WWCP_Node\...`), so a
clone of this repository alone does not build. Work in `libs/RoamingHub` of a
RoamingHubCLI checkout with all submodules. You need the .NET 11 SDK and
Node.js 22.15 or newer. From this directory:

```sh
dotnet build RoamingHubTests/RoamingHubTests.csproj --configuration Release
dotnet test RoamingHubTests/RoamingHubTests.csproj --configuration Release --no-build
```

- `--no-build` tests whatever was built last. Check for 0 errors first.
- Run one test class with `--filter FullyQualifiedName~FollowTests`.
- The build runs `npm ci` and webpack and embeds `Frontend/dist`.
  `-p:SkipFrontendBuild=true` leaves both out and uses the existing `dist`.
- In `RoamingHub/Frontend`: `npm run typecheck`, `npm run typecheck:test` and
  `npm test`. Run `npm ci` in `WWCP_Node/Frontend` first, the build does not.
- This repository has no CI of its own. RoamingHubCLI builds and tests it, at
  the commit pinned there, on Windows and Debian 13.

## Rules to keep

- Every route of the JSON API asks for a permission of `HubAccess` or of the
  node. Only what is public by design, such as the POI API, answers without a
  sign-in.
- Tokens, passwords and private keys never go into the log, an error message or
  an answer of the API. A call that fails tells its caller its ids and nothing
  else; the log says the rest.
- If a file cannot be written, a change is refused with 500 and nothing is
  changed. The README names the one exception, a registration the peer already
  accepted.
- Another server is judged by `WWCPNode.JudgeServer`, for the usage `ocpi` or
  `poi`. Do not write a certificate check of your own.
- What this hub follows is changed here by nobody, unless the hub holds a key
  of its operator. Take from another hub only what its trust anchor leads to.
- No OCPI 2.1.1: that version has no hub role.
- A wrong configuration stops the start and names the field. Do not guess or
  fall back silently.
- `Directory.Build.props` only stamps the git commit into the assemblies and is
  the same in every repository that has it. Do not add anything to it.
- TypeScript stays at 6 and `@types/node` at 24. Versions of NUnit, its adapter
  and `Microsoft.NET.Test.Sdk` move together in all libraries.

## Tests

- Derive from `ARoamingHubTests`: a hub on a free port, with its files in a
  temporary directory. Start further hubs with `TestPorts.StartedOnFreshPorts`.
- No test reaches the network. The time client is off, no name is resolved, and
  another server is a stub or a second hub on this machine.
- `RoamingHubConformance` runs the suite of WWCP_Node against this hub. If one
  of its tests fails, the cause may be in WWCP_Node.
- `SourceRulesTests` reads the source: no text puts "a" or "an" in front of a
  name it is handed.
- Wait for a condition, not for a time. A timing test that fails while the
  machine is busy: run it again alone, and say so. Do not raise a timeout to
  make it pass.

## Style

Follow the code around you: framework type names (`String`, `Int32`,
`Boolean`), aligned columns, `#region` blocks, block-scoped namespaces, XML
documentation on members and parameters in PascalCase. New files start with the
AGPL licence header of their neighbours. A comment says why, not what. Tests
use NUnit with `Assert.That`. Keep the line endings of a file as they are.

## Prepare the change

- Add a test that fails without the change.
- Update the README section that describes the behaviour, and SHAREHOLDERS.md
  where it says how far something is built.
- Commit and push only when you are asked to. Stage files by name: a working
  copy may hold changes that are not yours. Leave those alone.
- After the push, RoamingHubCLI moves its pin. A pin must be on `master`.
- State which checks you ran and which you left out.
