# Service conventions

- Do not declare application services `sealed`.
- Follow the existing service format: a regular class implementing its interface, private readonly dependency fields, and an explicit constructor assigning those fields. Do not use primary constructors for services.
- Keep authentication behavior in `AuthService` and organization invitation behavior in `OrganizationInvitationService`; prefer extending the responsible service over adding a separate service for a narrow workflow.
