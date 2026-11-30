# Kapwa

The name Kapwa is provisional and may change before the first release.

Kapwa is a self-hosted genealogy web app built around evidence. It keeps what records say (evidence) separate from what you believe (conclusions), so the app can be deep without being hard to start with. AI tools connect over MCP and can write directly.

## Status

Kapwa is pre-release. There are no tagged releases until V1.0, and until then the database schema may change by reset, with no migration path from one state to the next. Do not keep data in it that you cannot reload.

## Running locally

With Docker running, start Postgres and the API from the repository root:

```sh
docker compose up --build
```

The API applies its database migrations at startup and then answers a health check at <http://localhost:8080/healthz> with `{"status":"ok"}`.

The database credentials in `compose.yaml` (`kapwa` / `kapwa`) are for development only. Do not use them on an instance anyone else can reach.

## Documentation

The plan and its phases are in [docs/kapwa-plan.md](docs/kapwa-plan.md).

## Licence

Kapwa is licensed under the GNU Affero General Public License, version 3 (AGPL-3.0). See [LICENSE](LICENSE).
