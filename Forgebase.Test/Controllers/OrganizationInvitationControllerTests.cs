using System.Security.Claims;
using Forgebase.API.Controllers;
using Forgebase.Application.Common.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Forgebase.Test.Controllers;

public class OrganizationInvitationControllerTests
{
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
        public Guid? UserId { get; private set; }
        public InviteToOrgDto? Request { get; private set; }
        public BadRequestException? Error { get; init; }

        public Task CreateAndSendInvitationAsync(InviteToOrgDto request, Guid userId)
        {
            Request = request;
            UserId = userId;
            return Error is null ? Task.CompletedTask : Task.FromException(Error);
        }
    }
}
