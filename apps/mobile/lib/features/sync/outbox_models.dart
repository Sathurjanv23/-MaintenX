enum OutboxOperationType {
  acknowledgeSafety,
  startWork,
  putOnHold,
  resumeWork,
  upsertChecklistItem,
  submitResolution,
  uploadAttachment,
  submitSignOff,
}

enum OutboxOperationState {
  pending,
  sending,
  retryScheduled,
  conflict,
  rejected,
  acknowledged,
}

class OutboxOperation {
  const OutboxOperation({
    required this.id,
    required this.idempotencyKey,
    required this.userId,
    required this.tenantId,
    required this.workOrderId,
    required this.operationType,
    required this.payloadSchemaVersion,
    required this.expectedResourceVersion,
    required this.dependsOnOperationIds,
    required this.payloadJson,
    required this.createdAtUtc,
    this.retryCount = 0,
    this.nextRetryAtUtc,
    this.state = OutboxOperationState.pending,
    this.lastError,
  });

  final String id;
  final String idempotencyKey;
  final String userId;
  final String tenantId;
  final String workOrderId;
  final OutboxOperationType operationType;
  final int payloadSchemaVersion;
  final int expectedResourceVersion;
  final List<String> dependsOnOperationIds;
  final String payloadJson;
  final DateTime createdAtUtc;
  final int retryCount;
  final DateTime? nextRetryAtUtc;
  final OutboxOperationState state;
  final String? lastError;

  bool get isTerminal => state == OutboxOperationState.acknowledged || state == OutboxOperationState.rejected;

  bool get isPendingForSync =>
      state == OutboxOperationState.pending ||
      state == OutboxOperationState.sending ||
      state == OutboxOperationState.retryScheduled ||
      state == OutboxOperationState.conflict;

  OutboxOperation copyWith({
    int? retryCount,
    DateTime? nextRetryAtUtc,
    OutboxOperationState? state,
    String? lastError,
  }) {
    return OutboxOperation(
      id: id,
      idempotencyKey: idempotencyKey,
      userId: userId,
      tenantId: tenantId,
      workOrderId: workOrderId,
      operationType: operationType,
      payloadSchemaVersion: payloadSchemaVersion,
      expectedResourceVersion: expectedResourceVersion,
      dependsOnOperationIds: dependsOnOperationIds,
      payloadJson: payloadJson,
      createdAtUtc: createdAtUtc,
      retryCount: retryCount ?? this.retryCount,
      nextRetryAtUtc: nextRetryAtUtc ?? this.nextRetryAtUtc,
      state: state ?? this.state,
      lastError: lastError ?? this.lastError,
    );
  }
}
