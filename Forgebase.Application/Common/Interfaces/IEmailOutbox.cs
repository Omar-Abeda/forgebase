namespace Forgebase.Application.Common.Interfaces;

/// <summary>
/// Emails that follow a state change (invitations, welcomes, decisions) go through the outbox: they are
/// saved with the caller's unit of work, so they exist exactly when the change commits, and a background
/// job delivers them with retries. Send directly with <see cref="IEmailSender"/> only when the user is
/// waiting on the email, such as a sign-in or recovery code.
/// </summary>
public interface IEmailOutbox
{
    /// <summary>Queues an email whose subject and body are final now.</summary>
    void Enqueue(string recipient, string subject, string body);

    /// <summary>
    /// Queues an invitation email. Its link and token are issued when it is sent, so no usable token is
    /// stored. Does nothing if an email for this invitation is already waiting to be sent.
    /// </summary>
    Task EnqueueOrganizationInvitationAsync(Guid invitationId, CancellationToken cancellationToken = default);
}

public record EmailContent(string Recipient, string Subject, string Body);
