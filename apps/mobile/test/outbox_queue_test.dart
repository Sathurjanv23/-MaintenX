import 'package:flutter_test/flutter_test.dart';
import 'package:maintenx_mobile/features/sync/outbox_models.dart';
import 'package:maintenx_mobile/features/sync/outbox_store.dart';

void main() {
  test('OutboxStore preserves dependent operation ordering and recovers interrupted sending on restart', () async {
    final store = MemoryOutboxStore();
    final t0 = DateTime.utc(2026, 12, 7, 14, 0);

    final opSafety = OutboxOperation(
      id: 'op-1',
      idempotencyKey: 'idem-1',
      userId: 'u1',
      tenantId: 't1',
      workOrderId: 'wo-1',
      operationType: OutboxOperationType.acknowledgeSafety,
      payloadSchemaVersion: 1,
      expectedResourceVersion: 1,
      dependsOnOperationIds: const <String>[],
      payloadJson: '{"isConfirmed":true}',
      createdAtUtc: t0,
    );

    final opStart = OutboxOperation(
      id: 'op-2',
      idempotencyKey: 'idem-2',
      userId: 'u1',
      tenantId: 't1',
      workOrderId: 'wo-1',
      operationType: OutboxOperationType.startWork,
      payloadSchemaVersion: 1,
      expectedResourceVersion: 1,
      dependsOnOperationIds: const <String>['op-1'],
      payloadJson: '{}',
      createdAtUtc: t0.add(const Duration(seconds: 1)),
    );

    final opComplete = OutboxOperation(
      id: 'op-3',
      idempotencyKey: 'idem-3',
      userId: 'u1',
      tenantId: 't1',
      workOrderId: 'wo-1',
      operationType: OutboxOperationType.submitResolution,
      payloadSchemaVersion: 1,
      expectedResourceVersion: 2,
      dependsOnOperationIds: const <String>['op-2'],
      payloadJson: '{"resolutionSummary":"Done"}',
      createdAtUtc: t0.add(const Duration(seconds: 2)),
    );

    await store.enqueue(opSafety);
    await store.enqueue(opStart);
    await store.enqueue(opComplete);

    // Only op-1 is dispatchable initially
    var ready = await store.listDispatchable(userId: 'u1', tenantId: 't1', nowUtc: t0);
    expect(ready.map((e) => e.id).toList(), <String>['op-1']);

    // Simulate process crash while op-1 was in `sending` state
    await store.updateOperation(opSafety.copyWith(state: OutboxOperationState.sending));
    ready = await store.listDispatchable(userId: 'u1', tenantId: 't1', nowUtc: t0);
    expect(ready, isEmpty);

    // On restart, recoverInterruptedSending restores op-1 to pending
    await store.recoverInterruptedSending(userId: 'u1', tenantId: 't1');
    ready = await store.listDispatchable(userId: 'u1', tenantId: 't1', nowUtc: t0);
    expect(ready.map((e) => e.id).toList(), <String>['op-1']);

    // Tenant B / User 2 sees 0 pending operations
    expect(await store.countPending(userId: 'u1', tenantId: 't2'), 0);
    expect(await store.countPending(userId: 'u2', tenantId: 't1'), 0);

    // Acknowledge op-1 -> op-2 becomes dispatchable (op-3 still blocked)
    await store.updateOperation(opSafety.copyWith(state: OutboxOperationState.acknowledged));
    ready = await store.listDispatchable(userId: 'u1', tenantId: 't1', nowUtc: t0);
    expect(ready.map((e) => e.id).toList(), <String>['op-2']);
  });
}
