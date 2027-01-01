# Kapwa

Self-hosted genealogy web app built around evidence: every fact and parent-child relationship cites the citations it rests on, and each citation lists the people it names. AI tools connect over MCP and write directly. Pre-release; one tree per instance. README.md covers running, setup, sign-in and the MCP tools.

## Layout

- `src/Kapwa.Core`: domain model, EF Core `KapwaDbContext` and migrations (Postgres), writes (the write run and the typed writes), reads and services
- `src/Kapwa.Api`: ASP.NET Core host with the REST API (`Rest`), MCP tools (`Mcp`), the SignalR hub open tabs connect to (`Live`), and auth
- `src/Kapwa.Web`: Angular 22 app on SpartanNG and Tailwind v4; features live in `src/app/<feature>`
- `src/Kapwa.AppHost`: Aspire host that starts Postgres, Keycloak, the API, the web app and the MCP Inspector (`McpInspector.cs`)
- `src/Kapwa.ServiceDefaults`: shared Aspire service defaults
- `.github`: the CI workflow, which tests every push and publishes the container image from main, and its scripts
- `tests/Kapwa.Tests.Unit`: .NET tests that need no Docker
- `tests/Kapwa.Tests.Integration`: .NET tests against a real Postgres via Testcontainers (needs Docker), grouped into `Mcp`, `Rest`, `Host`, `Core` and `Support`
- `tests/Kapwa.Tests.Core`: helpers both test projects use
- `docs/`: the plan and phases (`kapwa-plan.md`), the words, optional rules and worked examples for loading a citation, which the server does not send to agents (`loading.md`), running behind a reverse proxy, rate limits, crawlers and bots and signing in through Authentik (`reverse-proxy.md`), the image's tags and upgrading (`upgrading.md`), how CI publishes the image and how a release is made (`releasing.md`), the deferred design for search indexing of a public tree (`search-indexing.md`), and the modelling-errors log

## Commands

- Run everything: `aspire run` in `src/Kapwa.AppHost`; the web app is at http://localhost:4200
- .NET tests: `dotnet test` from the repository root, which runs both test projects and needs Docker
- .NET unit tests alone: `dotnet test --project tests/Kapwa.Tests.Unit` from the repository root, which needs no Docker
- Web tests: `npm test -- --watch=false` in `src/Kapwa.Web` (plain `ng test` watches)

## Running the app

- Run and inspect the stack through the Aspire skill, or the same CLI from the repository root: `aspire start --apphost src/Kapwa.AppHost` starts it in the background, `aspire describe` lists each resource's state and endpoints, `aspire logs <resource>` shows its output, and `aspire stop` ends it. Leave it running when done, whoever started it: stop it only when asked to. If `aspire` is not found, it is a .NET tool in `~/.dotnet/tools`, which the shell's PATH may lack.
- The web app reloads on its own; the API does not. When the running API is older than the code in the tree, rebuild it (`dotnet build src/Kapwa.Api`) and restart it (`aspire resource api restart --apphost src/Kapwa.AppHost`) without asking, even in a stack someone else started.
- Sign in at http://localhost:4200 as `owner` (password `owner123`, admin), `editor` (`editor123`, editor), `viewer` (`viewer123`, viewer) or `guest` (`guest123`, guest), dev-only users in the Keycloak realm export `src/Kapwa.AppHost/KeycloakRealms/kapwa-realm.json`. Keycloak imports it only into an empty volume: if `editor`, `viewer` or `guest` cannot sign in, stop the stack and remove the volumes ending in `keycloak-data` and `postgres-data`, as README.md describes.
- The local dev database is disposable: create, change or delete data to reach the state you need, without asking and without undoing it.

## SpartanNG components

`src/Kapwa.Web/libs/spartan` holds SpartanNG's generated code (`npx ng g @spartan-ng/cli:ui <name>` in `src/Kapwa.Web`). Never edit it. Change things on top instead:

- classes on the element in our templates, which win over Spartan's
- theme variables in `src/Kapwa.Web/src/styles.css`
- a component of our own that wraps Spartan's
