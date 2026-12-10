import 'dart:convert';
import 'dart:io';
import 'dart:math' as math;
import 'package:flutter/foundation.dart';
import '../../core/network/api_client.dart';
import '../auth/auth_models.dart';
import '../evidence/attachment_models.dart';
import '../evidence/attachment_repository.dart';
import '../workorders/work_order_repository.dart';
import 'outbox_models.dart';
import 'outbox_store.dart';
import 'sync_models.dart';

class SyncEngine extends ChangeNotifier {
  SyncEngine({
    required MaintenXApiClient apiClient,
    required OutboxStore outboxStore,
    required WorkOrderRepository workOrderRepository,
    AttachmentRepository? attachmentRepository,
    DateTime Function()? clockUtc,
    int baseBackoffSeconds = 5,
    int maxBatchSize = 20,
  })  : _apiClient = apiClient,
        _outboxStore = outboxStore,
        _workOrderRepository = workOrderRepository,
        _attachmentRepository = attachmentRepository,
        _clockUtc = clockUtc ?? (() => DateTime.now().toUtc()),
        _baseBackoffSeconds = baseBackoffSeconds,
        _maxBatchSize = maxBatchSize;

  final MaintenXApiClient _apiClient;
  final OutboxStore _outboxStore;
  final WorkOrderRepository _workOrderRepository;
  final AttachmentRepository? _attachmentRepository;
  final DateTime Function() _clockUtc;
  final int _baseBackoffSeconds;
  final int _maxBatchSize;

  bool _isSyncing = false;
  int _pendingCount = 0;
  int _conflictCount = 0;
  DateTime? _lastSyncedAtUtc;
  String? _lastError;
  List<OutboxOperation> _operations = const <OutboxOperation>[];

  bool get isSyncing => _isSyncing;
  int get pendingCount => _pendingCount;
  int get conflictCount => _conflictCount;
  DateTime? get lastSyncedAtUtc => _lastSyncedAtUtc;
  String? get lastError => _lastError;
  List<OutboxOperation> get operations => _operations;

  Future<void> refreshState({
    required String userId,
    required String tenantId,
  }) async {
    final ops = await _outboxStore.listForScope(userId: userId, tenantId: tenantId);
    _operations = ops;
    _pendingCount = ops.where((o) => o.isPendingForSync).length;
    _conflictCount = ops.where((o) => o.state == OutboxOperationState.conflict).length;
    notifyListeners();
  }

  Future<SyncRunSummary> syncNow({
    required String userId,
    required String tenantId,
  }) async {
    if (_isSyncing) {
      return SyncRunSummary(
        processedCount: 0,
        acknowledgedCount: 0,
        conflictCount: _conflictCount,
        rejectedCount: 0,
        retryScheduledCount: 0,
        stoppedForAuth: false,
        syncedAtUtc: _clockUtc(),
      );
    }

    _isSyncing = true;
    _lastError = null;
    notifyListeners();

    int processed = 0;
    int acknowledged = 0;
    int conflicts = 0;
    int rejected = 0;
    int retryScheduled = 0;
    bool stoppedForAuth = false;

    try {
      await _outboxStore.recoverInterruptedSending(userId: userId, tenantId: tenantId);

      while (true) {
        final now = _clockUtc();
        final dispatchable = await _outboxStore.listDispatchable(
          userId: userId,
          tenantId: tenantId,
          nowUtc: now,
        );

        final attachmentRepo = _attachmentRepository;
        final attachmentOps = dispatchable
            .where((op) => op.operationType == OutboxOperationType.uploadAttachment)
            .toList(growable: false);
        if (attachmentOps.isNotEmpty && attachmentRepo != null) {
          for (final attOp in attachmentOps) {
            processed++;
            await _outboxStore.updateOperation(attOp.copyWith(state: OutboxOperationState.sending));
            try {
              final payload = jsonDecode(attOp.payloadJson) as Map<String, dynamic>;
              final localPath = (payload['localFilePath'] as String?) ?? '';
              final file = File(localPath);
              if (!await file.exists()) {
                rejected++;
                await _outboxStore.updateOperation(
                  attOp.copyWith(
                    state: OutboxOperationState.rejected,
                    lastError: 'Local attachment file is missing.',
                  ),
                );
                continue;
              }
              final bytes = await file.readAsBytes();
              final kindName = (payload['kind'] as String?) ?? 'BeforePhoto';
              final kind = AttachmentKind.values.firstWhere(
                (k) => k.apiValue == kindName,
                orElse: () => AttachmentKind.beforePhoto,
              );
              await attachmentRepo.uploadAttachmentBytes(
                tenantId: tenantId,
                workOrderId: attOp.workOrderId,
                kind: kind,
                fileName: (payload['fileName'] as String?) ?? 'photo.jpg',
                contentType: (payload['contentType'] as String?) ?? 'image/jpeg',
                rawBytes: bytes,
              );
              acknowledged++;
              await _outboxStore.updateOperation(
                attOp.copyWith(state: OutboxOperationState.acknowledged, lastError: null),
              );
              try {
                await file.delete();
              } catch (_) {}
            } on ApiException catch (e) {
              if (e.statusCode == 401 || e.statusCode == 403) {
                stoppedForAuth = true;
                _lastError = e.message;
                await _outboxStore.updateOperation(
                  attOp.copyWith(state: OutboxOperationState.pending, lastError: e.message),
                );
                break;
              }
              retryScheduled++;
              await _scheduleRetry(attOp, e.message, now);
            } catch (e) {
              retryScheduled++;
              await _scheduleRetry(attOp, 'Attachment sync failed: $e', now);
            }
          }
          if (stoppedForAuth || retryScheduled > 0) {
            break;
          }
          continue;
        }

        final batchable = dispatchable
            .where((op) => _backendOperationName(op.operationType) != null)
            .take(_maxBatchSize)
            .toList(growable: false);

        if (batchable.isEmpty) {
          break;
        }

        for (final op in batchable) {
          await _outboxStore.updateOperation(op.copyWith(state: OutboxOperationState.sending));
        }

        try {
          final requestBody = <String, dynamic>{
            'operations': batchable.map((op) {
              return <String, dynamic>{
                'idempotencyKey': op.idempotencyKey,
                'workOrderId': op.workOrderId,
                'operationType': _backendOperationName(op.operationType),
                'expectedVersion': op.expectedResourceVersion,
                'payload': jsonDecode(op.payloadJson),
              };
            }).toList(growable: false),
          };

          final response = await _apiClient.authorizedRequest(
            'POST',
            '/api/v1/mobile/sync',
            tenantId: tenantId,
            body: requestBody,
          );

          final decoded = jsonDecode(response.body) as Map<String, dynamic>;
          final rawOutcomes = (decoded['outcomes'] as List<dynamic>?) ?? const <dynamic>[];
          final outcomesByKey = <String, SyncOperationOutcome>{};
          for (final item in rawOutcomes.whereType<Map<String, dynamic>>()) {
            final outcome = SyncOperationOutcome.fromJson(item);
            outcomesByKey[outcome.idempotencyKey] = outcome;
          }

          for (final op in batchable) {
            processed++;
            final outcome = outcomesByKey[op.idempotencyKey];
            if (outcome == null) {
              retryScheduled++;
              await _scheduleRetry(op, 'Missing server outcome for operation.', now);
              continue;
            }

            if (outcome.isAcknowledged) {
              acknowledged++;
              await _outboxStore.updateOperation(
                op.copyWith(
                  state: OutboxOperationState.acknowledged,
                  lastError: null,
                ),
              );
              if (outcome.resultingVersion != null) {
                await _propagateResultingVersion(
                  userId: userId,
                  tenantId: tenantId,
                  completedOpId: op.id,
                  workOrderId: op.workOrderId,
                  resultingVersion: outcome.resultingVersion!,
                );
              }
            } else if (outcome.isConflict) {
              conflicts++;
              final serverHint = outcome.currentServerVersion != null
                  ? 'Server v${outcome.currentServerVersion} (${outcome.currentServerStatus ?? 'Unknown'}): '
                  : '';
              await _outboxStore.updateOperation(
                op.copyWith(
                  state: OutboxOperationState.conflict,
                  lastError: '$serverHint${outcome.errorMessage ?? 'Version conflict detected.'}',
                ),
              );
            } else {
              if (outcome.httpStatusCode == 401 || outcome.httpStatusCode == 403) {
                stoppedForAuth = true;
                _lastError = outcome.errorMessage ?? 'Authorization required to synchronize.';
                await _outboxStore.updateOperation(
                  op.copyWith(
                    state: OutboxOperationState.pending,
                    lastError: _lastError,
                  ),
                );
              } else {
                rejected++;
                await _outboxStore.updateOperation(
                  op.copyWith(
                    state: OutboxOperationState.rejected,
                    lastError: outcome.errorMessage ?? 'Operation rejected by server.',
                  ),
                );
              }
            }
          }

          if (stoppedForAuth) {
            break;
          }
        } on ApiException catch (e) {
          if (e.statusCode == 401 || e.statusCode == 403) {
            stoppedForAuth = true;
            _lastError = e.message;
            for (final op in batchable) {
              await _outboxStore.updateOperation(
                op.copyWith(state: OutboxOperationState.pending, lastError: e.message),
              );
            }
            break;
          }
          _lastError = e.message;
          for (final op in batchable) {
            retryScheduled++;
            await _scheduleRetry(op, e.message, now);
          }
          break;
        } catch (e) {
          _lastError = 'Sync failed: $e';
          for (final op in batchable) {
            retryScheduled++;
            await _scheduleRetry(op, _lastError!, now);
          }
          break;
        }
      }

      if (!stoppedForAuth && retryScheduled == 0) {
        _lastSyncedAtUtc = _clockUtc();
      }
      await refreshState(userId: userId, tenantId: tenantId);
      return SyncRunSummary(
        processedCount: processed,
        acknowledgedCount: acknowledged,
        conflictCount: conflicts,
        rejectedCount: rejected,
        retryScheduledCount: retryScheduled,
        stoppedForAuth: stoppedForAuth,
        syncedAtUtc: _clockUtc(),
      );
    } finally {
      _isSyncing = false;
      notifyListeners();
    }
  }

  Future<void> discardOperation({
    required String operationId,
    required String userId,
    required String tenantId,
  }) async {
    await _outboxStore.removeOperation(operationId);
    await refreshState(userId: userId, tenantId: tenantId);
  }

  Future<void> rebaseConflictToServerVersion({
    required String operationId,
    required String userId,
    required String tenantId,
  }) async {
    final ops = await _outboxStore.listForScope(userId: userId, tenantId: tenantId);
    final idx = ops.indexWhere((o) => o.id == operationId);
    if (idx < 0) return;
    final op = ops[idx];
    final serverWo = await _workOrderRepository.getWorkOrder(
      tenantId: tenantId,
      workOrderId: op.workOrderId,
    );
    await _outboxStore.updateOperation(
      OutboxOperation(
        id: op.id,
        idempotencyKey: op.idempotencyKey,
        userId: op.userId,
        tenantId: op.tenantId,
        workOrderId: op.workOrderId,
        operationType: op.operationType,
        payloadSchemaVersion: op.payloadSchemaVersion,
        expectedResourceVersion: serverWo.version,
        dependsOnOperationIds: op.dependsOnOperationIds,
        payloadJson: op.payloadJson,
        createdAtUtc: op.createdAtUtc,
        retryCount: 0,
        nextRetryAtUtc: null,
        state: OutboxOperationState.pending,
        lastError: null,
      ),
    );
    await refreshState(userId: userId, tenantId: tenantId);
  }

  Future<void> _scheduleRetry(OutboxOperation op, String error, DateTime nowUtc) async {
    final exponent = math.min(op.retryCount, 5);
    final delaySeconds = _baseBackoffSeconds * (1 << exponent);
    await _outboxStore.updateOperation(
      op.copyWith(
        state: OutboxOperationState.retryScheduled,
        retryCount: op.retryCount + 1,
        nextRetryAtUtc: nowUtc.add(Duration(seconds: delaySeconds)),
        lastError: error,
      ),
    );
  }

  Future<void> _propagateResultingVersion({
    required String userId,
    required String tenantId,
    required String completedOpId,
    required String workOrderId,
    required int resultingVersion,
  }) async {
    final all = await _outboxStore.listForScope(userId: userId, tenantId: tenantId);
    for (final candidate in all) {
      if (candidate.workOrderId == workOrderId &&
          candidate.dependsOnOperationIds.contains(completedOpId) &&
          (candidate.state == OutboxOperationState.pending ||
              candidate.state == OutboxOperationState.retryScheduled)) {
        await _outboxStore.updateOperation(
          OutboxOperation(
            id: candidate.id,
            idempotencyKey: candidate.idempotencyKey,
            userId: candidate.userId,
            tenantId: candidate.tenantId,
            workOrderId: candidate.workOrderId,
            operationType: candidate.operationType,
            payloadSchemaVersion: candidate.payloadSchemaVersion,
            expectedResourceVersion: resultingVersion,
            dependsOnOperationIds: candidate.dependsOnOperationIds,
            payloadJson: candidate.payloadJson,
            createdAtUtc: candidate.createdAtUtc,
            retryCount: candidate.retryCount,
            nextRetryAtUtc: candidate.nextRetryAtUtc,
            state: candidate.state,
            lastError: candidate.lastError,
          ),
        );
      }
    }
  }

  String? _backendOperationName(OutboxOperationType type) {
    switch (type) {
      case OutboxOperationType.acknowledgeSafety:
        return 'AcknowledgeSafety';
      case OutboxOperationType.startWork:
        return 'StartWork';
      case OutboxOperationType.putOnHold:
        return 'PutOnHold';
      case OutboxOperationType.resumeWork:
        return 'ResumeWork';
      case OutboxOperationType.upsertChecklistItem:
        return 'UpsertChecklistItem';
      case OutboxOperationType.submitResolution:
        return 'SubmitResolution';
      case OutboxOperationType.submitSignOff:
        return 'SubmitSignOff';
      case OutboxOperationType.uploadAttachment:
        return null;
    }
  }
}
