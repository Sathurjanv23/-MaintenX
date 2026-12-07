namespace MaintenX.UnitTests;

using MaintenX.Api.Application.MaintenanceSchedules.Services;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.MaintenanceSchedules;
using MaintenX.Api.Domain.WorkOrders;
using Xunit;

public sealed class WorkOrderChecklistEnforcementUnitTests
{
    [Fact]
    public void SnapshotParser_ExtractsItemIdsAndLegacySortFallback()
    {
        var tenantId = Guid.NewGuid();
        var checklist = MaintenanceChecklist.Create(tenantId, "HVAC PM", "Desc", "LOTO", DateTime.UtcNow);
        checklist.ReplaceItems(
            [("Check belt", "Inspect tension", true), ("Wipe cabinet", null, false)],
            DateTime.UtcNow);

        var json = MaintenanceChecklistService.BuildChecklistSnapshotJson(checklist);
        var parsed = WorkOrderChecklistSnapshotParser.Parse(json);

        Assert.NotNull(parsed);
        Assert.Equal(checklist.Id, parsed!.ChecklistId);
        Assert.Equal(2, parsed.Items.Count);
        Assert.True(Guid.TryParse(parsed.Items[0].ItemKey, out _));
        Assert.True(parsed.Items[0].IsRequired);
        Assert.False(parsed.Items[1].IsRequired);

        // Legacy snapshot without itemId falls back deterministically to sort:{sortOrder}
        var legacyJson = """{"checklistVersion":3,"items":[{"sortOrder":1,"title":"Legacy Step","isRequired":true}]}""";
        var legacy = WorkOrderChecklistSnapshotParser.Parse(legacyJson);
        Assert.NotNull(legacy);
        Assert.Equal("sort:1", legacy!.Items[0].ItemKey);
        Assert.True(legacy.Items[0].IsRequired);
    }

    [Fact]
    public void WorkOrderChecklistExecution_TracksCompletionAndIncrementsVersion()
    {
        var now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        var actor = Guid.NewGuid();
        var exec = WorkOrderChecklistExecution.Create(
            Guid.NewGuid(), Guid.NewGuid(), "item-1", 1, true, true, "OK", actor, now);

        Assert.Equal(1, exec.Version);
        Assert.True(exec.IsCompleted);
        Assert.Equal(actor, exec.CompletedByUserId);

        exec.UpdateExecution(false, "Needs recheck", actor, now.AddMinutes(5));
        Assert.Equal(2, exec.Version);
        Assert.False(exec.IsCompleted);
        Assert.Null(exec.CompletedByUserId);
        Assert.Equal("Needs recheck", exec.ResponseValue);
    }
}
