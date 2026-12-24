# Authentication organization integration tests

Run from the solution directory:

```sh
dotnet test Forgebase.Test/Forgebase.Test.csproj --no-restore --filter FullyQualifiedName~Forgebase.Test.Integration --logger 'trx;LogFileName=auth-integration.trx'
dotnet test Forgebase.Test/Forgebase.Test.csproj --no-restore --logger 'trx;LogFileName=all-tests.trx'
```

On a fresh checkout, omit `--no-restore` or run `dotnet restore` first. TRX reports are written to the git-ignored `Forgebase.Test/TestResults/` directory.

## Setup

The existing xUnit project is already in the solution. Its private fixtures use EF InMemory, which cannot run the production session validator's `ExecuteUpdateAsync`. The integration fixture uses a fresh temporary SQLite database per test, the production EF model, repositories and unit of work, and `WebApplicationFactory` with the actual API entry point. SQLite isolation is adapted from ReadCommitted to Serializable; commits and rollbacks still use `EfUnitOfWork`. These tests do not validate PostgreSQL migrations or PostgreSQL-specific concurrency. The tests in `Forgebase.Test/Postgres` do; see the main README.

An email double captures the real generated OTP. Login requests first request an OTP and then submit it with credentials and optional organization selection. JWT signature, lifetime, session validation and OTP consumption remain enabled. Only the session ownership attack tests create tokens directly, using the real token service with the main user's ID and the second user's persisted session ID.

Each test seeds two verified users and four organizations: main-user ownership in A, active non-owner membership in B (when testing multiple memberships), a suspended membership, and an organization owned only by the second user. Tests never share users, databases or sessions. The current login implementation does not enforce a single-device rule; per-test isolation avoids interference if that rule is restored.

## API contract

- POST `/api/auth/login`: OTP challenges and successful tokens/organization choices use HTTP 200. A sole active membership is automatically selected; multiple active memberships return choices without creating a session; zero active memberships return HTTP 400 with `UserIsNotPartOfAnOrganization` (`1014`).
- Explicit unavailable login selections and unavailable switch selections return HTTP 400 with `MembershipNotFound` (`1016`) and the generic message `Organization is not available.` Suspended, unrelated, deleted and nonexistent selections share this response, without disclosing organization data. Rejected switches preserve the current selection.
- GET `/api/auth/me`: uses only the bearer token, returning user profile fields and `activeOrganization`. The organization is null for an unselected session or inactive/deleted membership/organization. No tokens, session identifiers or password hashes are returned.
- GET `/api/auth/organizations`: uses only the bearer token and returns active memberships excluding the session's current selection as `{ id, name, isOwner }`. No alternatives returns `[]`. It accepts no caller-supplied user/session identifiers. After a switch, the same token returns updated choices.
- GET `/api/auth/switch?organizationId=...`: updates the existing session, preserves user identity and token, and returns the profile. Selecting the current organization is repeatable.
- Session authentication failures return HTTP 401. Cross-user session tokens, revocation and expiry are exercised through the real HTTP pipeline.

OTP creation and verification use transactions; unsuccessful attempts are committed before the error response so lockout counts survive. Consumed OTPs cannot be replayed. Multiple-membership discovery consumes its OTP; choosing from that list follows the existing flow by requesting a fresh OTP and logging in with the chosen ID. This change does not introduce a reusable login challenge or change that response shape.

## Nullable session selection

`Session.OrganizationId` is now nullable. Migration `20261206082317_AddOptionalSessionOrganization` adds the nullable UUID column because the previous migration snapshot had no session organization column. Existing sessions retain their identity and start with no selection after migration. `/me` and the picker support this state, and the user can select an organization through the switch endpoint. The formerly skipped test clears a real authenticated session's selection and verifies profile retrieval and subsequent switching using the same token.

Apply migrations through the normal deployment process before running this API against PostgreSQL. No database migration is applied by this test suite.

## Fixed regressions

The previous eight integration failures (invalid login scopes, sole-membership login, suspended `/me`/switch behavior and unmapped switch errors) are fixed. The six previous service-test failures are resolved by restoring OTP transactions, completing sole-membership login and seeding active memberships in the two fixtures that require successful login. Assertions were retained and invalid-selection tests now assert the exact HTTP status and custom code.

Final full-project run: **93 passed, 0 failed, 0 skipped**, including the added HTTP OTP lockout/replay regression. `git diff --check` passes.
