using Forgebase.Domain.Entities;
using Forgebase.Application.Common.Queries;
using System.Security.Claims;
using Forgebase.API.Controllers;
using Forgebase.Application.Common.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Forgebase.Test.Controllers;

public class OrganizationInvitationControllerTests
{
    [Fact]
    public async Task Accept_UsesOrganizationInvitationServiceWithoutAuthenticatedUser()
    {
        var service = new InvitationServiceStub();
        var controller = Controller(service);
        var request = new AcceptOrganizationInvitationDto { Email = "invitee@example.com", Token = "secret-token" };
        var result = Assert.IsType<OkObjectResult>(await controller.Accept(request));
        Assert.True(Assert.IsType<AcceptOrganizationInvitationResult>(result.Value).Completed);
        Assert.Same(request, service.AcceptRequest);
        Assert.Equal("no-store", controller.Response.Headers["Cache-Control"].ToString());
    }

    [Fact]
    public async Task Accept_ReturnsOrganizationInvitationServiceError()
    {
        var service = new InvitationServiceStub
        {
            Error = new BadRequestException(InvitationsErrorCodes.InvalidToken, "Invalid invitation token or email")
        };
        var result = Assert.IsType<BadRequestObjectResult>(await Controller(service).Accept(
            new AcceptOrganizationInvitationDto { Email = "invitee@example.com", Token = "invalid" }));
        var body = System.Text.Json.JsonSerializer.SerializeToElement(result.Value);
        Assert.Equal(service.Error.Code, body.GetProperty("Code").GetString());
    }

    [Theory]
    [InlineData(ClaimTypes.NameIdentifier)]
    [InlineData("sub")]
    public async Task CreateInvite_UsesTokenUserId(string claimType)
    {
        var userId = Guid.NewGuid();
        var service = new InvitationServiceStub();
        var controller = Controller(service, new Claim(claimType, userId.ToString()));
        var request = Request();

        Assert.IsType<NoContentResult>(await controller.CreateInvite(request));
        Assert.Equal(userId, service.UserId);
        Assert.Same(request, service.Request);
    }

    [Fact]
    public async Task CreateInvite_PrefersNameIdentifierOverSub()
    {
        var userId = Guid.NewGuid();
        var service = new InvitationServiceStub();
        var controller = Controller(service,
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim("sub", Guid.NewGuid().ToString()));

        await controller.CreateInvite(Request());

        Assert.Equal(userId, service.UserId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    public async Task CreateInvite_RejectsMissingOrMalformedUserId(string? userId)
    {
        var service = new InvitationServiceStub();
        var controller = Controller(service, userId is null ? [] : [new Claim("sub", userId)]);

        Assert.IsType<UnauthorizedResult>(await controller.CreateInvite(Request()));
        Assert.Null(service.Request);
    }

    [Fact]
    public async Task CreateInvite_ReturnsServiceError()
    {
        var service = new InvitationServiceStub
        {
            Error = new BadRequestException("NotPermittedToSendInvites", "Not permitted")
        };
        var controller = Controller(service, new Claim("sub", Guid.NewGuid().ToString()));

        var result = Assert.IsType<BadRequestObjectResult>(await controller.CreateInvite(Request()));
        var body = System.Text.Json.JsonSerializer.SerializeToElement(result.Value);
        Assert.Equal(service.Error.Code, body.GetProperty("Code").GetString());
        Assert.Equal(service.Error.Message, body.GetProperty("Message").GetString());
    }

    [Theory]
    [InlineData(ClaimTypes.NameIdentifier)]
    [InlineData("sub")]
    public async Task Reinvite_UsesTokenUserId(string claimType)
    {
        var service = new InvitationServiceStub();
        var userId = Guid.NewGuid();
        var invitationId = Guid.NewGuid();
        var controller = Controller(service, new Claim(claimType, userId.ToString()));

        Assert.IsType<NoContentResult>(await controller.Reinvite(invitationId));
        Assert.Equal(userId, service.UserId);
        Assert.Equal(invitationId, service.InvitationId);
    }

    [Fact]
    public async Task Reinvite_RejectsMissingUser()
    {
        var service = new InvitationServiceStub();
        Assert.IsType<UnauthorizedResult>(await Controller(service).Reinvite(Guid.NewGuid()));
        Assert.Null(service.InvitationId);
    }

    [Theory]
    [InlineData(ClaimTypes.NameIdentifier)]
    [InlineData("sub")]
    public async Task Cancel_UsesTokenUserId(string claimType)
    {
        var service = new InvitationServiceStub();
        var userId = Guid.NewGuid();
        var invitationId = Guid.NewGuid();
        var controller = Controller(service, new Claim(claimType, userId.ToString()));
        Assert.IsType<NoContentResult>(await controller.Cancel(invitationId));
        Assert.Equal(userId, service.UserId);
        Assert.Equal(invitationId, service.InvitationId);
    }

    [Fact]
    public async Task Cancel_RejectsMissingUser()
    {
        var service = new InvitationServiceStub();
        Assert.IsType<UnauthorizedResult>(await Controller(service).Cancel(Guid.NewGuid()));
        Assert.Null(service.InvitationId);
    }

    private static InviteToOrgDto Request() => new()
    {
        Email = "invitee@example.com",
        OrganizationId = Guid.NewGuid()
    };

    private static OrganizationInvitationController Controller(
        InvitationServiceStub service, params Claim[] claims) => new(service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"))
                }
            }
        };

    private sealed class InvitationServiceStub : IOrrganizationInvitationService
    {
        public Task<Forgebase.Application.Common.Queries.PageResult<MyOrganizationInvitation>> ListMineAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task RespondAsync(Guid invitationId, Guid userId, string decision) => throw new NotImplementedException();

        public AcceptOrganizationInvitationDto? AcceptRequest { get; private set; }
        public Task<AcceptOrganizationInvitationResult> AcceptAsync(AcceptOrganizationInvitationDto request)
        {
            AcceptRequest = request;
            return Error is null ? Task.FromResult(new AcceptOrganizationInvitationResult(true, null))
                : Task.FromException<AcceptOrganizationInvitationResult>(Error);
        }
        public Task<OrganizationInvitation> ValidateInvitationAsync(string email, string token) => throw new NotSupportedException();
        public Task JoinOrganizationAsync(OrganizationInvitation invitation, User user) => throw new NotSupportedException();
        public Task SendWelcomeAsync(User user, OrganizationInvitation invitation) => throw new NotSupportedException();
        public Task<PageResult<OrganizationInvitationListItem>> ListAsync(Guid organizationId, Guid userId,
            int page, int pageSize, CancellationToken cancellationToken = default)
        {
            UserId = userId;
            return Error is not null ? Task.FromException<PageResult<OrganizationInvitationListItem>>(Error)
                : Task.FromResult(new PageResult<OrganizationInvitationListItem>
                    { Data = [], Page = page, PageSize = pageSize, TotalCount = 0 });
        }
        public Guid? UserId { get; private set; }
        public InviteToOrgDto? Request { get; private set; }
        public BadRequestException? Error { get; init; }

        public Guid? InvitationId { get; private set; }

        public Task CancelAsync(Guid invitationId, Guid userId) => ReinviteAsync(invitationId, userId);

        public Task ReinviteAsync(Guid invitationId, Guid userId)
        {
            InvitationId = invitationId;
            UserId = userId;
            return Error is null ? Task.CompletedTask : Task.FromException(Error);
        }

        public Task CreateAndSendInvitationAsync(InviteToOrgDto request, Guid userId)
        {
            Request = request;
            UserId = userId;
            return Error is null ? Task.CompletedTask : Task.FromException(Error);
        }
    }
}
