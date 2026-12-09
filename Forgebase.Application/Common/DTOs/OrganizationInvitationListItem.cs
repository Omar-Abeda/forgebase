public sealed record OrganizationInvitationListItem(
    Guid Id, Guid OrganizationId, string Email, string Status,
    DateTime CreatedAtUtc, DateTime ExpiresAtUtc, DateTime LastSentAtUtc, DateTime? RespondedAtUtc);
