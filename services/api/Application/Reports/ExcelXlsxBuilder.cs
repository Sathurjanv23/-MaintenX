using System.IO.Compression;
using System.Security;
using System.Text;

namespace MaintenX.Api.Application.Reports;

/// <summary>
/// Pure-.NET OpenXML (.xlsx) workbook builder using System.IO.Compression.ZipArchive.
/// Neutralizes spreadsheet formula injection by prefixing leading '=', '+', '-', '@', '\t', or '\r' with '\''.
/// </summary>
public static class ExcelXlsxBuilder
{
    public sealed record WorksheetData(string Name, IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string>> Rows);

    public static byte[] Build(IReadOnlyList<WorksheetData> sheets)
    {
        if (sheets.Count == 0)
        {
            throw new ArgumentException("At least one worksheet is required.", nameof(sheets));
        }

        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "[Content_Types].xml", BuildContentTypes(sheets.Count));
            WriteEntry(archive, "_rels/.rels", BuildRootRels());
            WriteEntry(archive, "xl/workbook.xml", BuildWorkbookXml(sheets));
            WriteEntry(archive, "xl/_rels/workbook.xml.rels", BuildWorkbookRels(sheets.Count));
            WriteEntry(archive, "xl/styles.xml", BuildStylesXml());

            for (int i = 0; i < sheets.Count; i++)
            {
                WriteEntry(archive, $"xl/worksheets/sheet{i + 1}.xml", BuildWorksheetXml(sheets[i]));
            }
        }

        return ms.ToArray();
    }

    public static string SanitizeCellValue(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        char first = value[0];
        if (first is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            return "'" + value;
        }

        return value;
    }

    private static string SanitizeSheetName(string name, int index)
    {
        var invalid = new[] { '\\', '/', '?', '*', '[', ']', ':' };
        var sb = new StringBuilder();
        foreach (char c in name)
        {
            if (!invalid.Contains(c))
            {
                sb.Append(c);
            }
        }

        var cleaned = sb.ToString().Trim();
        if (string.IsNullOrEmpty(cleaned))
        {
            cleaned = $"Sheet{index}";
        }

        return cleaned.Length > 31 ? cleaned[..31] : cleaned;
    }

    private static string BuildContentTypes(int sheetCount)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">""");
        sb.Append("""<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>""");
        sb.Append("""<Default Extension="xml" ContentType="application/xml"/>""");
        sb.Append("""<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>""");
        sb.Append("""<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>""");
        for (int i = 1; i <= sheetCount; i++)
        {
            sb.Append($"""<Override PartName="/xl/worksheets/sheet{i}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>""");
        }
        sb.Append("</Types>");
        return sb.ToString();
    }

    private static string BuildRootRels() =>
        """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" +
        """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""" +
        """<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>""" +
        """</Relationships>""";

    private static string BuildWorkbookXml(IReadOnlyList<WorksheetData> sheets)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""");
        sb.Append("<sheets>");
        for (int i = 0; i < sheets.Count; i++)
        {
            var safeName = SecurityElement.Escape(SanitizeSheetName(sheets[i].Name, i + 1));
            sb.Append($"""<sheet name="{safeName}" sheetId="{i + 1}" r:id="rId{i + 1}"/>""");
        }
        sb.Append("</sheets></workbook>");
        return sb.ToString();
    }

    private static string BuildWorkbookRels(int sheetCount)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");
        for (int i = 1; i <= sheetCount; i++)
        {
            sb.Append($"""<Relationship Id="rId{i}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i}.xml"/>""");
        }
        sb.Append($"""<Relationship Id="rId{sheetCount + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>""");
        sb.Append("</Relationships>");
        return sb.ToString();
    }

    private static string BuildStylesXml() =>
        """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" +
        """<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""" +
        """<fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts>""" +
        """<fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills>""" +
        """<borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>""" +
        """<cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>""" +
        """<cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/></cellXfs>""" +
        """</styleSheet>""";

    private static string BuildWorksheetXml(WorksheetData sheet)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");

        int rowIndex = 1;
        sb.Append($"""<row r="{rowIndex}">""");
        for (int c = 0; c < sheet.Headers.Count; c++)
        {
            AppendInlineCell(sb, GetColumnReference(c) + rowIndex, SanitizeCellValue(sheet.Headers[c]), styleIndex: 1);
        }
        sb.Append("</row>");

        foreach (var row in sheet.Rows)
        {
            rowIndex++;
            sb.Append($"""<row r="{rowIndex}">""");
            for (int c = 0; c < row.Count; c++)
            {
                AppendInlineCell(sb, GetColumnReference(c) + rowIndex, SanitizeCellValue(row[c]), styleIndex: 0);
            }
            sb.Append("</row>");
        }

        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }

    private static void AppendInlineCell(StringBuilder sb, string cellRef, string value, int styleIndex)
    {
        var escaped = SecurityElement.Escape(value) ?? string.Empty;
        sb.Append($"""<c r="{cellRef}" s="{styleIndex}" t="inlineStr"><is><t>{escaped}</t></is></c>""");
    }

    private static string GetColumnReference(int zeroBasedIndex)
    {
        var sb = new StringBuilder();
        int dividend = zeroBasedIndex + 1;
        while (dividend > 0)
        {
            int modulo = (dividend - 1) % 26;
            sb.Insert(0, (char)('A' + modulo));
            dividend = (dividend - modulo) / 26;
        }
        return sb.ToString();
    }

    private static void WriteEntry(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }
}
