using System.Net;
using System.Net.Mail;
using Forgebase.Application.Common.Interfaces;
using Microsoft.Extensions.Options;

namespace Forgebase.Infrastructure.Email;

public sealed class SmtpEmailSender(IOptions<SmtpOptions> options) : IEmailSender
{
    public async Task SendAsync(string recipient, string subject, string body,
        CancellationToken cancellationToken = default)
    {
        // Resolve and validate configuration during sending so registration can catch failures.
        var smtp = options.Value;
        using var message = new MailMessage
        {
            From = new MailAddress(smtp.FromAddress, smtp.FromName),
            Subject = subject,
            Body = body,
            IsBodyHtml = false
        };
        message.To.Add(new MailAddress(recipient));

        using var client = new SmtpClient(smtp.Host, smtp.Port)
        {
            EnableSsl = smtp.EnableSsl,
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(smtp.Username, smtp.Password)
        };

        await client.SendMailAsync(message, cancellationToken);
    }
}
