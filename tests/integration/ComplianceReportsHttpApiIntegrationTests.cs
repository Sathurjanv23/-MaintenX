namespace MaintenX.IntegrationTests;

using System.IO.Compression;
using System.Text;
using MaintenX.Api.Application.Assets.Contracts;
using MaintenX.Api.Application.Reports;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class ComplianceReportsHttpApiIntegrationTests : IAsyncLifetime
{
    private readonly IConfiguration _configuration = new ConfigurationBuilder()
        .AddEnvironmentVariables()
        .Build();

    private MaintenXDbContext? _dbContext;

    public async Task InitializeAsync()
    {
        var connectionString = _configuration.GetConnectionString("DefaultConnection")
            ?? Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? "Host=localhost;Port=5432;Database=maintenx_test;Username=postgres;Password=postgres";

        var options = new DbContextOptionsBuilder<MaintenXDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        _dbContext = new MaintenXDbContext(options);
        await _dbContext.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (_dbContext is not null)
        {
            await _dbContext.DisposeAsync();
        }
    }

    [Fact]
    public async Task OwnerCanExportComplianceXlsxAndPdf_AndAuditEventIsRecorded()
    {
        Assert.NotNull(_dbContext);

        var slug = $"reports-{Guid.NewGuid():N}"[..28];
        var tenant = Tenant.Create(
            $"Reports Tenant {Guid.NewGuid():N}"[..28],
            slug,
            TenantStatus.Active,
            DateTime.UtcNow);
        _dbContext!.Tenants.Add(tenant);
        await _dbContext.SaveChangesAsync();

        var tenantContext = new TenantContext(
            tenant.Id,
            tenant.Slug,
            tenant.DisplayName,
            Guid.NewGuid(),
            Guid.NewGuid(),
            TenantMembershipRole.Owner,
            TenantMembershipStatus.Active,
            DateTime.UtcNow);

        var service = new ComplianceReportsService(_dbContext, tenantContext, new OwnerSiteAccessEvaluator());

        var xlsxBytes = await service.ExportXlsxAsync(CancellationToken.None);
        Assert.NotEmpty(xlsxBytes);
        using (var ms = new MemoryStream(xlsxBytes))
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            Assert.NotNull(archive.GetEntry("xl/worksheets/sheet1.xml"));
            Assert.NotNull(archive.GetEntry("xl/worksheets/sheet2.xml"));
            Assert.NotNull(archive.GetEntry("xl/worksheets/sheet3.xml"));
            Assert.NotNull(archive.GetEntry("xl/worksheets/sheet4.xml"));
        }

        var pdfBytes = await service.ExportPdfAsync(CancellationToken.None);
        var pdfText = Encoding.ASCII.GetString(pdfBytes);
        Assert.StartsWith("%PDF-1.4\n", pdfText);
        Assert.EndsWith("%%EOF\n", pdfText);

        var auditCount = await _dbContext.TenantAuditEvents
            .CountAsync(a => a.TenantId == tenant.Id && a.Action == "ComplianceReportExported");
        Assert.Equal(2, auditCount);
    }

    private sealed class OwnerSiteAccessEvaluator : ISiteAccessEvaluator
    {
        public Task<bool> HasSiteAccessAsync(Guid tenantId, Guid membershipId, TenantMembershipRole role, Guid siteId, CancellationToken cancellationToken = default)
            => Task.FromResult(true);

        public Task<IReadOnlySet<Guid>?> GetAuthorizedSiteIdsAsync(Guid tenantId, Guid membershipId, TenantMembershipRole role, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlySet<Guid>?>(null);

        public Task<AssetOperationResult<IReadOnlyList<SiteAssignmentResponse>>> ListSiteAssignmentsAsync(Guid? membershipId, Guid? siteId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<AssetOperationResult<SiteAssignmentResponse>> GrantSiteAssignmentAsync(GrantSiteAssignmentRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<AssetOperationResult<SiteAssignmentResponse>> RevokeSiteAssignmentAsync(Guid assignmentId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }
}
