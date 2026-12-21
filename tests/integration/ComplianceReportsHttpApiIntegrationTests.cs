namespace MaintenX.IntegrationTests;

using System.IO.Compression;
using System.Text;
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

        var tenant = Tenant.Create(
            $"Reports Tenant {Guid.NewGuid():N}"[..30],
            $"reports-{Guid.NewGuid():N}"[..30],
            DateTime.UtcNow);
        _dbContext!.Tenants.Add(tenant);
        await _dbContext.SaveChangesAsync();

        var tenantContext = new TenantContext
        {
            TenantId = tenant.Id,
            UserId = Guid.NewGuid(),
            MembershipId = Guid.NewGuid(),
            Role = TenantRole.Owner
        };

        var siteEvaluator = new SiteAccessEvaluator(_dbContext);
        var service = new ComplianceReportsService(_dbContext, tenantContext, siteEvaluator);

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
}
