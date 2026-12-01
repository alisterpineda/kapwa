# Kapwa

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

## First run

A fresh instance has no users. Create the first user, and get their first token, with one call to the setup endpoint:

```sh
curl -X POST http://localhost:8080/api/setup \
  -H 'Content-Type: application/json' \
  -d '{"userName": "your-name", "clientName": "laptop", "expiresDays": 365}'
```

The response holds `userId`, `userName`, `clientId`, `token` and `expiresAt`. The read-write token is shown once and only a hash of it is stored, so copy it now. It lasts `expiresDays` days (default 365, from 1 to 3650). There is not yet a way to issue another token, so keep this one safe.

Setup is open until its first use, and anyone who can reach a fresh instance can use it, so call it right after the first start. Once a user exists the endpoint answers 409 and creates nothing.

## Documentation

The plan and its phases are in [docs/kapwa-plan.md](docs/kapwa-plan.md).

The fixed term lists (claim types, fact types, participant roles and the rest) are in [docs/vocabulary.md](docs/vocabulary.md).

## Licence

Kapwa is licensed under the GNU Affero General Public License, version 3 (AGPL-3.0). See [LICENSE](LICENSE).
