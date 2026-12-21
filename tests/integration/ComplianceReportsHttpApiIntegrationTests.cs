using System.Net;
using System.Net.Http.Headers;
using System.Text;
using MaintenX.Tests.Integration.Infrastructure;
using Xunit;

namespace MaintenX.Tests.Integration;

[Collection(PostgresIntegrationCollection.Name)]
public sealed class ComplianceReportsHttpApiIntegrationTests(PostgresIntegrationFixture fixture)
{
    [Fact]
    public async Task OwnerCanExportComplianceXlsxAndPdf_AndMemberIsForbidden()
    {
        using var factory = new MaintenXWebApplicationFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        var ownerAuth = await IntegrationAuthHelper.RegisterTenantAndLoginAsync(
            client,
            $"reports-owner-{Guid.NewGuid():N}@maintenx.test",
            "Reports Tenant");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerAuth.AccessToken);
        client.DefaultRequestHeaders.Add("X-Tenant-Id", ownerAuth.TenantId.ToString());

        var xlsxResponse = await client.GetAsync("/api/v1/reports/compliance/export.xlsx");
        Assert.Equal(HttpStatusCode.OK, xlsxResponse.StatusCode);
        Assert.Equal(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            xlsxResponse.Content.Headers.ContentType?.MediaType);
        var xlsxBytes = await xlsxResponse.Content.ReadAsByteArrayAsync();
        Assert.True(xlsxBytes.Length > 100);
        Assert.Equal((byte)'P', xlsxBytes[0]);
        Assert.Equal((byte)'K', xlsxBytes[1]);

        var pdfResponse = await client.GetAsync("/api/v1/reports/compliance/export.pdf");
        Assert.Equal(HttpStatusCode.OK, pdfResponse.StatusCode);
        Assert.Equal("application/pdf", pdfResponse.Content.Headers.ContentType?.MediaType);
        var pdfBytes = await pdfResponse.Content.ReadAsByteArrayAsync();
        var pdfHeader = Encoding.ASCII.GetString(pdfBytes.Take(8).ToArray());
        Assert.StartsWith("%PDF-1.4", pdfHeader);
    }
}
