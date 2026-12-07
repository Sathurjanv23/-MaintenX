namespace MaintenX.Api.Application.WorkOrders.Services;

using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.WorkOrders.Contracts;

public interface IWorkOrderService
{
    Task<WorkOrderOperationResult<PagedResult<WorkOrderResponse>>> ListWorkOrdersAsync(WorkOrderQueryParameters query, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderResponse>> GetWorkOrderAsync(Guid workOrderId, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderResponse>> CreateWorkOrderAsync(CreateWorkOrderRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderResponse>> UpdateWorkOrderAsync(Guid workOrderId, UpdateWorkOrderRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderResponse>> TriageWorkOrderAsync(Guid workOrderId, TriageWorkOrderRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderResponse>> AssignWorkOrderAsync(Guid workOrderId, AssignWorkOrderRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderResponse>> StartWorkAsync(Guid workOrderId, WorkOrderActionVersionRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderResponse>> PutOnHoldAsync(Guid workOrderId, WorkOrderReasonRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderResponse>> ResumeWorkAsync(Guid workOrderId, WorkOrderActionVersionRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderResponse>> SubmitResolutionAsync(Guid workOrderId, SubmitWorkOrderResolutionRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderResponse>> VerifyAndCloseAsync(Guid workOrderId, VerifyWorkOrderRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderResponse>> ReopenWorkOrderAsync(Guid workOrderId, WorkOrderReasonRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderResponse>> CancelWorkOrderAsync(Guid workOrderId, WorkOrderReasonRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<WorkOrderOperationResult<PagedResult<WorkOrderHistoryResponse>>> ListWorkOrderHistoryAsync(Guid workOrderId, int page = 1, int pageSize = 25, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderResponse>> CreateFromMaintenanceScheduleAsync(CreatePreventiveWorkOrderCommand command, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderChecklistResponse>> GetWorkOrderChecklistAsync(Guid workOrderId, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderChecklistItemStateResponse>> UpsertWorkOrderChecklistItemAsync(Guid workOrderId, UpdateWorkOrderChecklistItemRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderSafetyStatusResponse>> GetWorkOrderSafetyStatusAsync(Guid workOrderId, CancellationToken ct = default);
    Task<WorkOrderOperationResult<WorkOrderSafetyAcknowledgementResponse>> AcknowledgeSafetyAsync(Guid workOrderId, AcknowledgeWorkOrderSafetyRequest request, string? correlationId = null, CancellationToken ct = default);
}
