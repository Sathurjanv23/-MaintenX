using System.Text;

namespace MaintenX.Api.Application.Reports;

/// <summary>
/// Pure-.NET PDF 1.4 document builder for compliance reports without external native or NuGet dependencies.
/// </summary>
public static class CompliancePdfBuilder
{
    private const int LinesPerPage = 44;

    public static byte[] Build(string title, IReadOnlyList<string> lines)
    {
        var pages = PaginateLines(title, lines);
        var objects = new List<string>();

        // 1: Catalog, 2: Pages, 3: Font (Helvetica)
        var pageObjectIds = new List<int>();
        int nextId = 4;
        foreach (var _ in pages)
        {
            pageObjectIds.Add(nextId);
            nextId += 2; // Page + Content stream
        }

        objects.Add("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        var kids = string.Join(" ", pageObjectIds.Select(id => $"{id} 0 R"));
        objects.Add($"2 0 obj\n<< /Type /Pages /Kids [ {kids} ] /Count {pageObjectIds.Count} >>\nendobj\n");
        objects.Add("3 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n");

        for (int i = 0; i < pages.Count; i++)
        {
            int pageId = pageObjectIds[i];
            int contentId = pageId + 1;
            string stream = BuildPageStream(pages[i]);
            int streamLength = Encoding.ASCII.GetByteCount(stream);

            objects.Add($"{pageId} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents {contentId} 0 R >>\nendobj\n");
            objects.Add($"{contentId} 0 obj\n<< /Length {streamLength} >>\nstream\n{stream}endstream\nendobj\n");
        }

        using var ms = new MemoryStream();
        WriteAscii(ms, "%PDF-1.4\n");

        var offsets = new List<long> { 0 };
        foreach (var obj in objects)
        {
            offsets.Add(ms.Position);
            WriteAscii(ms, obj);
        }

        long xrefOffset = ms.Position;
        WriteAscii(ms, $"xref\n0 {objects.Count + 1}\n");
        WriteAscii(ms, "0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++)
        {
            WriteAscii(ms, $"{offsets[i]:D10} 00000 n \n");
        }

        WriteAscii(ms, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");
        return ms.ToArray();
    }

    private static List<List<string>> PaginateLines(string title, IReadOnlyList<string> lines)
    {
        var allLines = new List<string> { title, new string('-', Math.Min(80, Math.Max(10, title.Length))) };
        allLines.AddRange(lines);

        var pages = new List<List<string>>();
        for (int i = 0; i < allLines.Count; i += LinesPerPage)
        {
            pages.Add(allLines.Skip(i).Take(LinesPerPage).ToList());
        }

        if (pages.Count == 0)
        {
            pages.Add([title]);
        }

        return pages;
    }

    private static string BuildPageStream(IReadOnlyList<string> pageLines)
    {
        var sb = new StringBuilder();
        sb.Append("BT\n/F1 10 Tf\n40 750 Td\n14 TL\n");
        foreach (var line in pageLines)
        {
            var safe = EscapePdfText(line);
            sb.Append($"({safe}) Tj T*\n");
        }
        sb.Append("ET\n");
        return sb.ToString();
    }

    private static string EscapePdfText(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (char c in input)
        {
            if (c is '(' or ')' or '\\')
            {
                sb.Append('\\').Append(c);
            }
            else if (c >= 32 && c <= 126)
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('?');
            }
        }
        return sb.ToString();
    }

    private static void WriteAscii(Stream stream, string text)
    {
        var bytes = Encoding.ASCII.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}
