using System.IO.Compression;
using System.Text;
using MaintenX.Api.Application.Reports;
using Xunit;

namespace MaintenX.Tests.Unit;

public sealed class ComplianceReportBuildersTests
{
    [Fact]
    public void ExcelXlsxBuilder_ProducesValidZipArchive_WithFormulaInjectionNeutralized()
    {
        var sheets = new[]
        {
            new ExcelXlsxBuilder.WorksheetData(
                "WorkOrders",
                ["Title", "Notes"],
                [
                    ["=CMD|'/C calc'!A0", "+1234"],
                    ["-SUM(A1:A2)", "@evil"],
                    ["Normal Title", "Safe"]
                ])
        };

        var bytes = ExcelXlsxBuilder.Build(sheets);
        Assert.NotEmpty(bytes);

        using var ms = new MemoryStream(bytes);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        var sheetEntry = archive.GetEntry("xl/worksheets/sheet1.xml");
        Assert.NotNull(sheetEntry);

        using var reader = new StreamReader(sheetEntry!.Open(), Encoding.UTF8);
        var xml = reader.ReadToEnd();

        Assert.Contains("&apos;=CMD|&apos;/C calc&apos;!A0", xml);
        Assert.Contains("&apos;+1234", xml);
        Assert.Contains("&apos;-SUM(A1:A2)", xml);
        Assert.Contains("&apos;@evil", xml);
        Assert.Contains("Normal Title", xml);
    }

    [Fact]
    public void CompliancePdfBuilder_ProducesValidPdfHeaderAndFooter()
    {
        var bytes = CompliancePdfBuilder.Build(
            "MaintenX Compliance Report",
            ["Tenant: Acme Corp", "Work Orders: 5 total, 3 completed"]);

        var text = Encoding.ASCII.GetString(bytes);
        Assert.StartsWith("%PDF-1.4\n", text);
        Assert.Contains("MaintenX Compliance Report", text);
        Assert.Contains("Tenant: Acme Corp", text);
        Assert.EndsWith("%%EOF\n", text);
    }
}
