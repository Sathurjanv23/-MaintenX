namespace MaintenX.Api.Domain.Vendors;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;

public sealed class VendorWorkOrderAssignment : ITenantEntity
{
    public const int MaxInvoiceRefLength = 80;
    public const int MaxNotesLength = 1000;

    private VendorWorkOrderAssignment()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid VendorOrganizationId { get; private set; }
    public Guid WorkOrderId { get; private set; }
    public Guid AssignedByUserId { get; private set; }
    public VendorAssignmentStatus Status { get; private set; } = VendorAssignmentStatus.Assigned;
    public decimal? QuoteAmount { get; private set; }
    public string? InvoiceReference { get; private set; }
    public decimal? InvoiceAmount { get; private set; }
    public string? VendorNotes { get; private set; }
    public DateTime AssignedAtUtc { get; private set; }
    public DateTime? AcknowledgedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public static VendorWorkOrderAssignment Create(
        Guid tenantId,
        Guid vendorOrganizationId,
        Guid workOrderId,
        Guid assignedByUserId,
        decimal? quoteAmount,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (vendorOrganizationId == Guid.Empty) throw new ArgumentException("VendorOrganizationId is required.", nameof(vendorOrganizationId));
        if (workOrderId == Guid.Empty) throw new ArgumentException("WorkOrderId is required.", nameof(workOrderId));
        if (assignedByUserId == Guid.Empty) throw new ArgumentException("AssignedByUserId is required.", nameof(assignedByUserId));
        if (quoteAmount.HasValue && quoteAmount.Value < 0m) throw new ArgumentOutOfRangeException(nameof(quoteAmount), "QuoteAmount cannot be negative.");

        var now = Asset.EnsureUtc(utcNow);
        return new VendorWorkOrderAssignment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VendorOrganizationId = vendorOrganizationId,
            WorkOrderId = workOrderId,
            AssignedByUserId = assignedByUserId,
            Status = VendorAssignmentStatus.Assigned,
            QuoteAmount = quoteAmount.HasValue ? decimal.Round(quoteAmount.Value, 4, MidpointRounding.AwayFromZero) : null,
            AssignedAtUtc = now,
            UpdatedAtUtc = now,
            Version = 1
        };
    }

    public void Acknowledge(string? notes, DateTime utcNow)
    {
        if (Status != VendorAssignmentStatus.Assigned)
        {
            throw new InvalidOperationException($"Cannot acknowledge assignment in status '{Status}'.");
        }

        var now = Asset.EnsureUtc(utcNow);
        Status = VendorAssignmentStatus.Acknowledged;
        AcknowledgedAtUtc = now;
        if (notes is not null) VendorNotes = Site.ValidateOptionalText(notes, MaxNotesLength, nameof(notes));
        UpdatedAtUtc = now;
        Version++;
    }

    public void StartWork(string? notes, DateTime utcNow)
    {
        if (Status is not (VendorAssignmentStatus.Assigned or VendorAssignmentStatus.Acknowledged))
        {
            throw new InvalidOperationException($"Cannot start work in status '{Status}'.");
        }

        var now = Asset.EnsureUtc(utcNow);
        Status = VendorAssignmentStatus.InProgress;
        AcknowledgedAtUtc ??= now;
        if (notes is not null) VendorNotes = Site.ValidateOptionalText(notes, MaxNotesLength, nameof(notes));
        UpdatedAtUtc = now;
        Version++;
    }

    public void SubmitCompletion(
        string? invoiceReference,
        decimal? invoiceAmount,
        string? notes,
        DateTime utcNow)
    {
        if (Status is not (VendorAssignmentStatus.Acknowledged or VendorAssignmentStatus.InProgress))
        {
            throw new InvalidOperationException($"Cannot complete assignment in status '{Status}'.");
        }
        if (invoiceAmount.HasValue && invoiceAmount.Value < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(invoiceAmount), "InvoiceAmount cannot be negative.");
        }

        var now = Asset.EnsureUtc(utcNow);
        Status = VendorAssignmentStatus.Completed;
        CompletedAtUtc = now;
        InvoiceReference = Site.ValidateOptionalText(invoiceReference, MaxInvoiceRefLength, nameof(invoiceReference));
        InvoiceAmount = invoiceAmount.HasValue ? decimal.Round(invoiceAmount.Value, 4, MidpointRounding.AwayFromZero) : null;
        if (notes is not null) VendorNotes = Site.ValidateOptionalText(notes, MaxNotesLength, nameof(notes));
        UpdatedAtUtc = now;
        Version++;
    }

    public void Revoke(DateTime utcNow)
    {
        if (Status == VendorAssignmentStatus.Revoked) return;
        if (Status == VendorAssignmentStatus.Completed)
        {
            throw new InvalidOperationException("Cannot revoke a completed vendor assignment.");
        }

        var now = Asset.EnsureUtc(utcNow);
        Status = VendorAssignmentStatus.Revoked;
        RevokedAtUtc = now;
        UpdatedAtUtc = now;
        Version++;
    }
}
