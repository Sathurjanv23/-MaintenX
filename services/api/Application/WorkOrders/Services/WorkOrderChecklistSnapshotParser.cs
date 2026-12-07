namespace MaintenX.Api.Application.WorkOrders.Services;

using System.Text.Json;

public sealed record ParsedChecklistSnapshot(
    Guid? ChecklistId,
    string? ChecklistName,
    long SnapshotVersion,
    string? SafetyGuidelines,
    IReadOnlyList<ParsedChecklistSnapshotItem> Items);

public sealed record ParsedChecklistSnapshotItem(
    string ItemKey,
    int SortOrder,
    string Title,
    string? Instructions,
    bool IsRequired);

public static class WorkOrderChecklistSnapshotParser
{
    public static ParsedChecklistSnapshot? Parse(string? snapshotJson)
    {
        if (string.IsNullOrWhiteSpace(snapshotJson))
            return null;

        using var doc = JsonDocument.Parse(snapshotJson);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return null;

        Guid? checklistId = root.TryGetProperty("checklistId", out var clIdEl) && clIdEl.ValueKind == JsonValueKind.String && Guid.TryParse(clIdEl.GetString(), out var parsedId)
            ? parsedId
            : null;
        var checklistName = root.TryGetProperty("checklistName", out var clNameEl) && clNameEl.ValueKind == JsonValueKind.String
            ? clNameEl.GetString()
            : null;
        var snapshotVersion = root.TryGetProperty("checklistVersion", out var verEl) && verEl.TryGetInt64(out var parsedVer)
            ? parsedVer
            : 1L;
        var safety = root.TryGetProperty("safetyGuidelines", out var safEl) && safEl.ValueKind == JsonValueKind.String
            ? safEl.GetString()
            : null;

        var items = new List<ParsedChecklistSnapshotItem>();
        if (root.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var itemEl in itemsEl.EnumerateArray())
            {
                if (itemEl.ValueKind != JsonValueKind.Object) continue;
                index++;

                var sortOrder = itemEl.TryGetProperty("sortOrder", out var soEl) && soEl.TryGetInt32(out var so)
                    ? so
                    : index;
                var title = itemEl.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String
                    ? titleEl.GetString() ?? $"Item {sortOrder}"
                    : $"Item {sortOrder}";
                var instructions = itemEl.TryGetProperty("instructions", out var instEl) && instEl.ValueKind == JsonValueKind.String
                    ? instEl.GetString()
                    : null;
                var isRequired = itemEl.TryGetProperty("isRequired", out var reqEl) && reqEl.ValueKind == JsonValueKind.True;

                var itemKey = itemEl.TryGetProperty("itemId", out var idEl) && idEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(idEl.GetString())
                    ? idEl.GetString()!.Trim()
                    : $"sort:{sortOrder}";

                items.Add(new ParsedChecklistSnapshotItem(itemKey, sortOrder, title, instructions, isRequired));
            }
        }

        return new ParsedChecklistSnapshot(checklistId, checklistName, snapshotVersion, safety, items);
    }
}
