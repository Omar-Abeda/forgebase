# Forgebase

Forgebase is the ASP.NET Core API behind a multi-organization workspace. It covers:

- accounts with email-code sign-in
- organizations and invitations
- roles and permissions
- teams
- a first slice of projects and issues

It runs on .NET 10 and PostgreSQL. The Next.js frontend is a separate repository, [forgebase-frontend](https://github.com/TheMaskedGoat/forgebase-frontend).

| Project | Contents |
| --- | --- |
| `Forgebase.Domain` | Entities |
| `Forgebase.Application` | Services, DTOs and authorization rules |
| `Forgebase.Infrastructure` | EF Core and PostgreSQL: migrations, repositories, email (SMTP and outbox), background jobs |
| `Forgebase.API` | Controllers, JWT authentication, error responses, rate limiting |
| `Forgebase.Test` | xUnit tests: unit, integration and PostgreSQL |
| `tools/SeedDemo` | Seeds demo data into a local database |

## Run locally

You need the .NET 10 SDK, a PostgreSQL server and the EF Core CLI. To install the CLI, run `dotnet tool install --global dotnet-ef`.

1. Create your settings file from the example. Git ignores `appsettings.json`.

   ```sh
   cp Forgebase.API/appsettings.example.json Forgebase.API/appsettings.json
   ```

   Set `ConnectionStrings:DefaultConnection`. If you want the API to send email, also fill in `Smtp`; [docs/gmail-smtp.md](docs/gmail-smtp.md) explains how.

2. Store the JWT signing key outside the repository:

   ```sh
   dotnet user-secrets set "Jwt:SigningKeyBase64" "$(openssl rand -base64 32)" --project Forgebase.API
   ```

   User secrets load only in the Development environment, which both launch profiles use. Elsewhere, use environment variables such as `Jwt__SigningKeyBase64` and `ConnectionStrings__DefaultConnection`.

3. Create the database schema. The API does not apply migrations when it starts.

   ```sh
   dotnet ef database update --project Forgebase.Infrastructure --startup-project Forgebase.API
   ```

4. Start the API. It listens on http://localhost:5234, and in Development it serves the OpenAPI document at `/openapi/v1.json`.

   ```sh
   dotnet run --project Forgebase.API --launch-profile http
   ```

At startup the API seeds the built-in Admin role and the permission catalog. Seeding again is safe.

## Configuration

| Setting | Required | Default | Notes |
| --- | --- | --- | --- |
| `ConnectionStrings:DefaultConnection` | Yes | — | Npgsql connection string |
| `Jwt:Issuer`, `Jwt:Audience` | Yes | — | |
| `Jwt:SigningKeyBase64` | Yes | — | At least 32 random bytes, base64-encoded. Never commit it. |
| `Jwt:AccessTokenMinutes` | No | 15 | Access-token lifetime |
| `Invitation:LifetimeDays` | Yes | — | 1 to 36500 |
| `Session:LifetimeDays` | No | 30 | Sign-in session lifetime |
| `Site:Url` | No | `http://localhost:3000` | Frontend URL used in email links |
| `Otp:RequireForLogin` | No | `true` | `false` skips the sign-in code. Use it only for local development. Password recovery always requires the emailed code. |
| `Smtp:*` | To send email | — | `Host`, `Port`, `EnableSsl` (STARTTLS, default `true`), `Username`, `Password`, `FromAddress`, `FromName` |

The API refuses to start without the required JWT and invitation settings.

Settings are read from these sources in order, and a later source overrides an earlier one:

1. `appsettings.json`
2. `appsettings.{Environment}.json`
3. User secrets (Development only)
4. `appsettings.Smtp.Local.json`
5. Environment variables

## Email

The API writes each email to the `emailOutbox` table in the same transaction as the change that sends it: a registration, an invitation or an invitation decision. A background job then delivers it and retries failures with exponential backoff, up to 10 attempts. Invitation links are created when the email is sent, so raw invitation tokens are never stored.

- **Stuck emails:** look for rows where `DeliveredAtUtc` is null. `LastError` holds a safe summary of the failure.
- **Retrying after the 10th failure:** set the row's `Attempts` to 0 and `NextAttemptAtUtc` to the current UTC time.
- **Metrics:** the `Forgebase.EmailOutbox` meter reports `email_outbox.delivered`, `email_outbox.failed` and `email_outbox.delivery_lag`.

## Errors

Every error response has the same JSON shape:

```json
{ "code": "ProjectNotFound", "message": "Project not found.", "traceId": "00-…" }
```

Validation failures also include an `errors` object. Unexpected failures return 500 `InternalError`, with no internal details. To find the cause, search the logs for the `traceId`.

Password changes are limited to 5 attempts per 15 minutes per user.

## Tests

```sh
dotnet test
```

The unit and integration tests run on SQLite and in-memory databases and need no setup.

The PostgreSQL tests cover migrations, real concurrency and outbox delivery. They are skipped unless `FORGEBASE_TEST_POSTGRES` is set. Point it at a server where the user can create databases. Each test creates its own `forgebase_test_<id>` database and drops it afterwards. Never point it at a server whose data matters.

```sh
FORGEBASE_TEST_POSTGRES="Host=localhost;Port=5432;Username=postgres;Password=postgres" dotnet test
```

CI ([.github/workflows/ci.yml](.github/workflows/ci.yml)) builds the solution and runs all tests, including the PostgreSQL tests. It runs on every push to `main` and on every pull request.

Contributor conventions are in [AGENTS.md](AGENTS.md).
