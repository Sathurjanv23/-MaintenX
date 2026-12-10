import 'dart:convert';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:maintenx_mobile/core/di/app_dependencies.dart';
import 'package:maintenx_mobile/core/storage/offline_store.dart';
import 'package:maintenx_mobile/core/storage/secure_token_storage.dart';
import 'package:maintenx_mobile/features/sync/outbox_models.dart';
import 'package:maintenx_mobile/features/sync/outbox_store.dart';

void main() {
  test('OutboxStore and SyncEngine isolate queued operations strictly by (userId, tenantId)', () async {
    final now = DateTime.utc(2026, 12, 10, 16, 35);
    final storage = MemorySecureTokenStorage();
    await storage.writeSession(
      StoredAuthSession(
        accessToken: 'jwt-1',
        refreshToken: 'ref-1',
        expiresAtUtc: now.add(const Duration(minutes: 10)),
        sessionId: 'sess-1',
        email: 'tech-a@acme.com',
      ),
    );
    final outbox = MemoryOutboxStore();

    await outbox.enqueue(
      OutboxOperation(
        id: 'op-user-a-t1',
        idempotencyKey: 'idem-a1',
        userId: 'tech-a@acme.com',
        tenantId: 'ten-1',
        workOrderId: 'wo-1',
        operationType: OutboxOperationType.acknowledgeSafety,
        payloadSchemaVersion: 1,
        expectedResourceVersion: 1,
        dependsOnOperationIds: const <String>[],
        payloadJson: '{"isConfirmed":true}',
        createdAtUtc: now,
      ),
    );
    await outbox.enqueue(
      OutboxOperation(
        id: 'op-user-b-t1',
        idempotencyKey: 'idem-b1',
        userId: 'tech-b@acme.com',
        tenantId: 'ten-1',
        workOrderId: 'wo-2',
        operationType: OutboxOperationType.startWork,
        payloadSchemaVersion: 1,
        expectedResourceVersion: 1,
        dependsOnOperationIds: const <String>[],
        payloadJson: '{}',
        createdAtUtc: now,
      ),
    );
    await outbox.enqueue(
      OutboxOperation(
        id: 'op-user-a-t2',
        idempotencyKey: 'idem-a2',
        userId: 'tech-a@acme.com',
        tenantId: 'ten-2',
        workOrderId: 'wo-3',
        operationType: OutboxOperationType.startWork,
        payloadSchemaVersion: 1,
        expectedResourceVersion: 1,
        dependsOnOperationIds: const <String>[],
        payloadJson: '{}',
        createdAtUtc: now,
      ),
    );

    final dispatchedKeys = <String>[];
    final client = MockClient((http.Request req) async {
      if (req.url.path == '/api/v1/mobile/sync') {
        final body = jsonDecode(req.body) as Map<String, dynamic>;
        final ops = body['operations'] as List<dynamic>;
        for (final op in ops) {
          dispatchedKeys.add((op as Map<String, dynamic>)['idempotencyKey'] as String);
        }
        return http.Response(
          jsonEncode(<String, dynamic>{
            'serverTimestampUtc': now.toIso8601String(),
            'outcomes': <Map<String, dynamic>>[
              <String, dynamic>{
                'idempotencyKey': 'idem-a1',
                'workOrderId': 'wo-1',
                'operationType': 'AcknowledgeSafety',
                'status': 'Acknowledged',
                'replayed': false,
                'httpStatusCode': 200,
                'resultingVersion': 1,
              },
            ],
          }),
          200,
        );
      }
      return http.Response('{}', 404);
    });

    final deps = AppDependencies(
      clockUtc: () => now,
      tokenStorage: storage,
      offlineStore: MemoryOfflineStore(),
      outboxStore: outbox,
      httpClient: client,
    );

    final summary = await deps.syncEngine.syncNow(userId: 'tech-a@acme.com', tenantId: 'ten-1');
    expect(summary.acknowledgedCount, 1);
    expect(dispatchedKeys, <String>['idem-a1']);

    // Other user and other tenant operations remain untouched
    final bOps = await outbox.listForScope(userId: 'tech-b@acme.com', tenantId: 'ten-1');
    expect(bOps.single.state, OutboxOperationState.pending);
    final aT2Ops = await outbox.listForScope(userId: 'tech-a@acme.com', tenantId: 'ten-2');
    expect(aT2Ops.single.state, OutboxOperationState.pending);
  });
}
