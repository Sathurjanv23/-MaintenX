namespace MaintenX.UnitTests.Application.Tenancy;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Contracts;
using MaintenX.Api.Application.Tenancy.Services;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using System.Security.Claims;
using Xunit;

public class TenantInvitationServiceTests
{
    private sealed class StubAuthService : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }
    private static MaintenXDbContext CreateUnusedContext()
    {
        var options = new DbContextOptionsBuilder<MaintenXDbContext>()
            .UseNpgsql("Host=localhost;Database=unused;Username=unused;Password=unused")
            .Options;

        return new MaintenXDbContext(options);
    }

    private sealed class StubTenantPermissionEvaluator(PermissionEvaluationResult result) : ITenantPermissionEvaluator
    {
        public PermissionKey? LastRequestedPermission { get; private set; }

        public Task<PermissionEvaluationResult> EvaluateAsync(
            PermissionKey? permission,
            Guid? expectedTenantId = null,
            CancellationToken cancellationToken = default)
        {
            LastRequestedPermission = permission;
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task CreateInvitationAsync_UnauthorizedCaller_Returns403AndRequestsMembersInvite()
    {
        var evaluator = new StubTenantPermissionEvaluator(PermissionEvaluationResult.DenyTenant("InsufficientTenantRolePermissions"));
        var service = new TenantInvitationService(
            CreateUnusedContext(),
            evaluator,
            new HttpContextAccessor(),
            new StubAuthService(),
            TimeProvider.System,
            NullLogger<TenantInvitationService>.Instance);

        var result = await service.CreateInvitationAsync(new CreateTenantInvitationRequest("invitee@example.com", TenantMembershipRole.Member));

        Assert.False(result.IsSuccess);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(PermissionCatalog.Tenant.MembersInvite, evaluator.LastRequestedPermission);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-email")]
    public async Task CreateInvitationAsync_InvalidEmail_Returns400BadRequest(string email)
    {
        var evaluator = new StubTenantPermissionEvaluator(PermissionEvaluationResult.AllowTenant(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), TenantMembershipRole.Owner, PermissionCatalog.Tenant.MembersInvite));
        var service = new TenantInvitationService(
            CreateUnusedContext(),
            evaluator,
            new HttpContextAccessor(),
            new StubAuthService(),
            TimeProvider.System,
            NullLogger<TenantInvitationService>.Instance);

        var result = await service.CreateInvitationAsync(new CreateTenantInvitationRequest(email, TenantMembershipRole.Member));

        Assert.False(result.IsSuccess);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(721)]
    public async Task CreateInvitationAsync_InvalidExpiryHours_Returns400BadRequest(int expiryHours)
    {
        var evaluator = new StubTenantPermissionEvaluator(PermissionEvaluationResult.AllowTenant(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), TenantMembershipRole.Owner, PermissionCatalog.Tenant.MembersInvite));
        var service = new TenantInvitationService(
            CreateUnusedContext(),
            evaluator,
            new HttpContextAccessor(),
            new StubAuthService(),
            TimeProvider.System,
            NullLogger<TenantInvitationService>.Instance);

        var result = await service.CreateInvitationAsync(new CreateTenantInvitationRequest("invitee@example.com", TenantMembershipRole.Member, expiryHours));

        Assert.False(result.IsSuccess);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
    }
}
