# Service conventions

- Use the existing `Repository<T>.PaginateDataAsync` with `QueryParameters` and `PageResult<T>` for paginated lists. Do not duplicate page clamping, counting, sorting, or `Skip`/`Take` in feature repositories or services; map the returned page to DTOs while preserving its metadata.

- Do not declare application services `sealed`.
- Follow the existing service format: a regular class implementing its interface, private readonly dependency fields, and an explicit constructor assigning those fields. Do not use primary constructors for services.
- Keep authentication behavior in `AuthService` and organization invitation behavior in `OrganizationInvitationService`; prefer extending the responsible service over adding a separate service for a narrow workflow.

# Organization membership and authorization

- Give each member action its own permission: `members.read`, `members.role.change`, `members.deactivate`, `members.reactivate`, and `members.remove`. Use `[Guard("Admin", PermissionNames.<Action>)]` on each endpoint and enforce the same Admin-or-permission rule in the service. Admins can perform all these actions. Preserve owner-only admin promotion/demotion.
- Every organization request must validate the current active membership and current roles/permissions using the session organization; a JWT is not proof of current access. Reject route/query organization IDs that differ from the session organization. Account-level organization selection and invitation acceptance are not organization resource access.
- Keep membership identities and existing authorship/assignments when deactivated or removed. Protect the owner. Removal uses the retained `Removed` status, never a hard delete; a fresh invitation may restore the same identity.
- Deactivation/removal must revoke scoped team, project, private-channel and group-chat grants and write a membership-revoked outbox event in the same database transaction. Reactivation restores membership only, never old grants, roles, or direct permissions.
- Resource features must use `MembershipScopedGrant` (or add transactional revocation for their own grant tables), require an active membership when granting access or assigning new work, and preserve historical assignments. Do not treat a historical assignment as access authorization.
- FG-003 membership events are durable and delivered at least once. Register `IMembershipRevokedConsumer` for realtime disconnects when realtime exists; consumers must deduplicate/idempotently handle event IDs, including a crash after side effect but before acknowledgement. Never log event bodies or tokens.

- Membership outbox operations: inspect `membershipRevokedOutbox` for undelivered events and safe `LastError`; delivery pauses after 10 failed attempts. After fixing a consumer, an operator can retry a failed row by resetting `Attempts` to 0 and `NextAttemptAtUtc` to the current UTC time. Keep its event ID. Monitor the `Forgebase.MembershipOutbox` delivered/failed counters and delivery-lag histogram. With no consumer registered, events stay pending. A realtime consumer must check current membership before acting on delayed revocations.
