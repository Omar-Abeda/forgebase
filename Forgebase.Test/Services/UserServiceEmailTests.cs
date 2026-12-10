using System.Linq.Expressions;
using System.Data;
using Forgebase.Application.Common.Configuration;
using Forgebase.Application.Common.Interfaces;
using Forgebase.Application.Common.Queries;
using Forgebase.Domain.Entities;
using Xunit;

namespace Forgebase.Test.Services;

public class UserServiceEmailTests
{
    [Fact]
    public async Task CreateUser_SendsEmailAfterCommit_WithoutPassword()
    {
        var dependencies = new Dependencies();
        var request = Request();

        await Service(dependencies).RegisterUserAsync(request);

        Assert.Equal(new[] { "begin", "user", "invitation", "commit", "email" }, dependencies.Events);
        Assert.Equal(request.Email, dependencies.Recipient);
        Assert.Contains($"http://localhost:3000/?invitationId={dependencies.Invitation!.Id:D}", dependencies.Body!);
        Assert.DoesNotContain(request.Password, dependencies.Body!);
    }

    [Fact]
    public async Task CreateUser_UsesConfiguredSiteUrl_PreservingQueryAndFragment()
    {
        var dependencies = new Dependencies();
        var service = new AuthService(dependencies, dependencies, dependencies, dependencies,
            new SiteOptions { Url = "https://example.com/accept?source=email#invite" }, null!, null!, null!, null!, null!, new Forgebase.Application.Common.Options.SessionOptions(),
            new UserService(dependencies, dependencies, dependencies, dependencies, new SiteOptions()), null!, null!);

        await service.RegisterUserAsync(Request());

        Assert.Contains($"https://example.com/accept?source=email&invitationId={dependencies.Invitation!.Id:D}#invite",
            dependencies.Body!);
    }

    [Fact]
    public async Task CreateUser_WhenCommitFails_DoesNotSendEmail()
    {
        var dependencies = new Dependencies { FailCommit = true };

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(dependencies).RegisterUserAsync(Request()));

        Assert.DoesNotContain("email", dependencies.Events);
        Assert.Contains("rollback", dependencies.Events);
    }

    [Fact]
    public async Task CreateUser_WhenEmailFails_DoesNotRollBackCommittedTransaction()
    {
        var dependencies = new Dependencies { FailEmail = true };

        await Service(dependencies).RegisterUserAsync(Request());


        Assert.Contains("commit", dependencies.Events);
        Assert.DoesNotContain("rollback", dependencies.Events);
    }

    private static AuthService Service(Dependencies dependencies) =>
        new(dependencies, dependencies, dependencies, dependencies, new SiteOptions(), null!, null!, null!, null!, null!, new Forgebase.Application.Common.Options.SessionOptions(),
            new UserService(dependencies, dependencies, dependencies, dependencies, new SiteOptions()), null!, null!);

    private static RegisterUserDto Request() => new()
    {
        FirstName = "Test", LastName = "User", Email = "recipient@example.com",
        Password = "secret-password1!", ConfirmPassword = "secret-password1!"
    };

    private sealed class Dependencies : IUserRepository, IInvitationRepository, IUnitOfWork, IEmailSender
    {
        public List<string> Events { get; } = [];
        public Invitation? Invitation { get; private set; }
        public string? Recipient { get; private set; }
        public string? Body { get; private set; }
        public bool FailCommit { get; init; }
        public bool FailEmail { get; init; }

        public Task<User?> GetUserByEmailAsync(string email, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<bool> ExistByEmailAsync(string email, Guid? excludedUserId = null,
            CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<User> AddAsync(User user)
        {
            Events.Add("user");
            return Task.FromResult(user);
        }

        public Task<Invitation> AddAsync(Invitation invitation)
        {
            Events.Add("invitation");
            Invitation = invitation;
            return Task.FromResult(invitation);
        }

        public Task BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
            CancellationToken cancellationToken = default)
        {
            Events.Add("begin");
            return Task.CompletedTask;
        }

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            Events.Add("commit");
            return FailCommit ? Task.FromException(new InvalidOperationException("Commit failed")) : Task.CompletedTask;
        }

        public Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            Events.Add("rollback");
            return Task.CompletedTask;
        }

        public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
        {
            Events.Add("email");
            Recipient = recipient;
            Body = body;
            return FailEmail ? Task.FromException(new InvalidOperationException("SMTP failed")) : Task.CompletedTask;
        }

        Task<User?> Forgebase.Application.Interfaces.Repositories.IRepository<User>.GetByIdAsync(Guid id) => throw new NotSupportedException();
        Task<Invitation?> Forgebase.Application.Interfaces.Repositories.IRepository<Invitation>.GetByIdAsync(Guid id) => throw new NotSupportedException();
        public Task UpdateAsync(User entity) => throw new NotSupportedException();
        public Task UpdateAsync(Invitation entity) => throw new NotSupportedException();
        Task<PageResult<User>> Forgebase.Application.Interfaces.Repositories.IRepository<User>.PaginateDataAsync(QueryParameters parameters, CancellationToken cancellationToken, Expression<Func<User, bool>>? predicate, params Expression<Func<User, object>>[] includes) => throw new NotSupportedException();
        Task<PageResult<Invitation>> Forgebase.Application.Interfaces.Repositories.IRepository<Invitation>.PaginateDataAsync(QueryParameters parameters, CancellationToken cancellationToken, Expression<Func<Invitation, bool>>? predicate, params Expression<Func<Invitation, object>>[] includes) => throw new NotSupportedException();
        public void ClearTrackedChanges() => throw new NotSupportedException();
        public bool HasChanges() => throw new NotSupportedException();
    }
}
