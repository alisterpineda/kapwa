# Kapwa

Self-hosted genealogy web app built around evidence: every conclusion (a fact or a parent-child relationship) cites the citations it rests on, and each citation lists the people it names. AI tools connect over MCP and write directly. Pre-release; one tree per instance. README.md covers running, setup, sign-in and the MCP tools.

## Layout

- `src/Kapwa.Core`: domain model, EF Core `KapwaDbContext` and migrations (Postgres), batches, reads and services
- `src/Kapwa.Api`: ASP.NET Core host with the REST API (`Rest`), MCP tools (`Mcp`), auth and first-run setup
- `src/Kapwa.Web`: Angular 22 app on SpartanNG and Tailwind v4; features live in `src/app/<feature>`
- `src/Kapwa.AppHost`: Aspire host that starts Postgres, Keycloak, the API and the web app
- `src/Kapwa.ServiceDefaults`: shared Aspire service defaults
- `tests/Kapwa.Tests`: .NET tests against a real Postgres via Testcontainers (needs Docker)
- `docs/`: the plan and phases (`kapwa-plan.md`), fixed term lists (`vocabulary.md`, checked against `Vocabulary.cs` by a test) and the modelling-errors log

## Commands

- Run everything: `aspire run` in `src/Kapwa.AppHost`; the web app is at http://localhost:4200
- .NET tests: `dotnet test` from the repository root
- Web tests: `npm test -- --watch=false` in `src/Kapwa.Web` (plain `ng test` watches)

## SpartanNG components

`src/Kapwa.Web/libs/spartan` holds SpartanNG's generated code (`npx ng g @spartan-ng/cli:ui <name>` in `src/Kapwa.Web`). Never edit it. Change things on top instead:

- classes on the element in our templates, which win over Spartan's
- theme variables in `src/Kapwa.Web/src/styles.css`
- a component of our own that wraps Spartan's
