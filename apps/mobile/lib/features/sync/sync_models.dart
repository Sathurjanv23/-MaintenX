class SyncOperationOutcome {
  const SyncOperationOutcome({
    required this.idempotencyKey,
    required this.workOrderId,
    required this.operationType,
    required this.status,
    required this.replayed,
    required this.httpStatusCode,
    this.resultingVersion,
    this.currentServerVersion,
    this.currentServerStatus,
    this.errorCode,
    this.errorMessage,
  });

  factory SyncOperationOutcome.fromJson(Map<String, dynamic> json) {
    return SyncOperationOutcome(
      idempotencyKey: (json['idempotencyKey'] as String?) ?? '',
      workOrderId: (json['workOrderId'] as String?) ?? '',
      operationType: (json['operationType'] as String?) ?? '',
      status: (json['status'] as String?) ?? '',
      replayed: (json['replayed'] as bool?) ?? false,
      httpStatusCode: (json['httpStatusCode'] as num?)?.toInt() ?? 0,
      resultingVersion: (json['resultingVersion'] as num?)?.toInt(),
      currentServerVersion: (json['currentServerVersion'] as num?)?.toInt(),
      currentServerStatus: json['currentServerStatus'] as String?,
      errorCode: json['errorCode'] as String?,
      errorMessage: json['errorMessage'] as String?,
    );
  }

  final String idempotencyKey;
  final String workOrderId;
  final String operationType;
  final String status;
  final bool replayed;
  final int httpStatusCode;
  final int? resultingVersion;
  final int? currentServerVersion;
  final String? currentServerStatus;
  final String? errorCode;
  final String? errorMessage;

  bool get isAcknowledged => status == 'Acknowledged';
  bool get isConflict => status == 'Conflict';
  bool get isRejected => status == 'Rejected';
}

class SyncRunSummary {
  const SyncRunSummary({
    required this.processedCount,
    required this.acknowledgedCount,
    required this.conflictCount,
    required this.rejectedCount,
    required this.retryScheduledCount,
    required this.stoppedForAuth,
    required this.syncedAtUtc,
  });

  final int processedCount;
  final int acknowledgedCount;
  final int conflictCount;
  final int rejectedCount;
  final int retryScheduledCount;
  final bool stoppedForAuth;
  final DateTime syncedAtUtc;
}
