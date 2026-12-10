import 'dart:convert';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:maintenx_mobile/core/di/app_dependencies.dart';
import 'package:maintenx_mobile/core/storage/offline_store.dart';
import 'package:maintenx_mobile/core/storage/secure_token_storage.dart';
import 'package:maintenx_mobile/features/sync/outbox_models.dart';
import 'package:maintenx_mobile/features/sync/outbox_store.dart';
import 'package:maintenx_mobile/features/sync/sync_center_screen.dart';

Future<void> _seedAuth(
  AppDependencies deps,
  DateTime now,
) async {
  await deps.tokenStorage.writeSession(
    StoredAuthSession(
      accessToken: 'jwt-1',
      refreshToken: 'ref-1',
      expiresAtUtc: now.add(const Duration(minutes: 10)),
      sessionId: 'sess-1',
      email: 'tech@acme.com',
    ),
  );
}

void main() {
  test('SyncEngine dispatches batch, acknowledges, and propagates resultingVersion to dependents', () async {
    final now = DateTime.utc(2026, 12, 10, 14, 30);
    final outbox = MemoryOutboxStore();
    final client = MockClient((http.Request req) async {
      if (req.url.path == '/api/v1/auth/me') {
        return http.Response(
          jsonEncode(<String, dynamic>{
            'userId': 'user-1',
            'email': 'tech@acme.com',
            'tenants': <Map<String, dynamic>>[
              <String, dynamic>{'tenantId': 'ten-1', 'tenantSlug': 'acme', 'tenantName': 'Acme', 'role': 'Member'},
            ],
          }),
          200,
        );
      }
      if (req.url.path == '/api/v1/mobile/sync' && req.method == 'POST') {
        final body = jsonDecode(req.body) as Map<String, dynamic>;
        final ops = body['operations'] as List<dynamic>;
        expect(ops.length, 1);
        final first = ops[0] as Map<String, dynamic>;
        if (first['operationType'] == 'AcknowledgeSafety') {
          return http.Response(
            jsonEncode(<String, dynamic>{
              'serverTimestampUtc': now.toIso8601String(),
              'outcomes': <Map<String, dynamic>>[
                <String, dynamic>{
                  'idempotencyKey': 'idem-1',
                  'workOrderId': 'wo-1',
                  'operationType': 'AcknowledgeSafety',
                  'status': 'Acknowledged',
                  'replayed': false,
                  'httpStatusCode': 200,
                  'resultingVersion': 5,
                  'currentServerVersion': 5,
                },
              ],
            }),
            200,
          );
        }
        return http.Response(jsonEncode(<String, dynamic>{'detail': 'Temporary outage'}), 503);
      }
      return http.Response('{}', 404);
    });

    final deps = AppDependencies(
      clockUtc: () => now,
      tokenStorage: MemorySecureTokenStorage(),
      offlineStore: MemoryOfflineStore(),
      outboxStore: outbox,
      httpClient: client,
    );
    await _seedAuth(deps, now);

    await outbox.enqueue(
      OutboxOperation(
        id: 'op-1',
        idempotencyKey: 'idem-1',
        userId: 'user-1',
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
        id: 'op-2',
        idempotencyKey: 'idem-2',
        userId: 'user-1',
        tenantId: 'ten-1',
        workOrderId: 'wo-1',
        operationType: OutboxOperationType.startWork,
        payloadSchemaVersion: 1,
        expectedResourceVersion: 1,
        dependsOnOperationIds: const <String>['op-1'],
        payloadJson: '{}',
        createdAtUtc: now.add(const Duration(seconds: 1)),
      ),
    );

    final summary = await deps.syncEngine.syncNow(userId: 'user-1', tenantId: 'ten-1');
    expect(summary.acknowledgedCount, 1);
    expect(summary.conflictCount, 0);

    final opsAfter = await outbox.listForScope(userId: 'user-1', tenantId: 'ten-1');
    expect(opsAfter.firstWhere((o) => o.id == 'op-1').state, OutboxOperationState.acknowledged);
    // Once op-1 is acknowledged, op-2 becomes dispatchable on the next loop iteration and gets version 5!
    // Because MockClient didn't return an outcome for op-2, op-2 was dispatched with version 5 and scheduled for retry.
    final op2 = opsAfter.firstWhere((o) => o.id == 'op-2');
    expect(op2.expectedResourceVersion, 5);
    expect(op2.state, OutboxOperationState.retryScheduled);
    expect(op2.nextRetryAtUtc, now.add(const Duration(seconds: 5)));
  });

  test('SyncEngine surfaces 409 conflicts without overwrite and supports rebase & discard', () async {
    final now = DateTime.utc(2026, 12, 10, 14, 30);
    final outbox = MemoryOutboxStore();
    final client = MockClient((http.Request req) async {
      if (req.url.path == '/api/v1/mobile/sync' && req.method == 'POST') {
        return http.Response(
          jsonEncode(<String, dynamic>{
            'serverTimestampUtc': now.toIso8601String(),
            'outcomes': <Map<String, dynamic>>[
              <String, dynamic>{
                'idempotencyKey': 'idem-c1',
                'workOrderId': 'wo-c1',
                'operationType': 'StartWork',
                'status': 'Conflict',
                'replayed': false,
                'httpStatusCode': 409,
                'currentServerVersion': 9,
                'currentServerStatus': 'InProgress',
                'errorCode': 'VERSION_CONFLICT',
                'errorMessage': 'Work order version mismatch.',
              },
            ],
          }),
          200,
        );
      }
      if (req.url.path == '/api/v1/work-orders/wo-c1' && req.method == 'GET') {
        return http.Response(
          jsonEncode(<String, dynamic>{
            'id': 'wo-c1',
            'tenantId': 'ten-1',
            'referenceNumber': 'WO-000099',
            'title': 'Pump Seal Leak',
            'description': 'Replace seal',
            'category': 'Mechanical',
            'priority': 'High',
            'status': 'InProgress',
            'siteId': 'site-1',
            'siteCode': 'S1',
            'siteName': 'Plant',
            'version': 9,
          }),
          200,
        );
      }
      return http.Response('{}', 404);
    });

    final deps = AppDependencies(
      clockUtc: () => now,
      tokenStorage: MemorySecureTokenStorage(),
      offlineStore: MemoryOfflineStore(),
      outboxStore: outbox,
      httpClient: client,
    );
    await _seedAuth(deps, now);

    await outbox.enqueue(
      OutboxOperation(
        id: 'op-c1',
        idempotencyKey: 'idem-c1',
        userId: 'user-1',
        tenantId: 'ten-1',
        workOrderId: 'wo-c1',
        operationType: OutboxOperationType.startWork,
        payloadSchemaVersion: 1,
        expectedResourceVersion: 2,
        dependsOnOperationIds: const <String>[],
        payloadJson: '{}',
        createdAtUtc: now,
      ),
    );

    final summary = await deps.syncEngine.syncNow(userId: 'user-1', tenantId: 'ten-1');
    expect(summary.conflictCount, 1);
    expect(deps.syncEngine.conflictCount, 1);

    await deps.syncEngine.rebaseConflictToServerVersion(
      operationId: 'op-c1',
      userId: 'user-1',
      tenantId: 'ten-1',
    );
    final rebased = (await outbox.listForScope(userId: 'user-1', tenantId: 'ten-1')).single;
    expect(rebased.expectedResourceVersion, 9);
    expect(rebased.state, OutboxOperationState.pending);

    await deps.syncEngine.discardOperation(
      operationId: 'op-c1',
      userId: 'user-1',
      tenantId: 'ten-1',
    );
    expect(await outbox.listForScope(userId: 'user-1', tenantId: 'ten-1'), isEmpty);
  });

  test('SyncEngine stops queue cleanly on 403 authorization error without dropping operations', () async {
    final now = DateTime.utc(2026, 12, 10, 14, 30);
    final outbox = MemoryOutboxStore();
    final client = MockClient((http.Request req) async {
      if (req.url.path == '/api/v1/mobile/sync') {
        return http.Response(jsonEncode(<String, dynamic>{'detail': 'Site access revoked'}), 403);
      }
      return http.Response('{}', 404);
    });

    final deps = AppDependencies(
      clockUtc: () => now,
      tokenStorage: MemorySecureTokenStorage(),
      offlineStore: MemoryOfflineStore(),
      outboxStore: outbox,
      httpClient: client,
    );
    await _seedAuth(deps, now);

    await outbox.enqueue(
      OutboxOperation(
        id: 'op-auth',
        idempotencyKey: 'idem-auth',
        userId: 'user-1',
        tenantId: 'ten-1',
        workOrderId: 'wo-1',
        operationType: OutboxOperationType.startWork,
        payloadSchemaVersion: 1,
        expectedResourceVersion: 1,
        dependsOnOperationIds: const <String>[],
        payloadJson: '{}',
        createdAtUtc: now,
      ),
    );

    final summary = await deps.syncEngine.syncNow(userId: 'user-1', tenantId: 'ten-1');
    expect(summary.stoppedForAuth, isTrue);
    final ops = await outbox.listForScope(userId: 'user-1', tenantId: 'ten-1');
    expect(ops.single.state, OutboxOperationState.pending);
  });

  testWidgets('SyncCenterScreen displays conflict actions and allows discarding', (WidgetTester tester) async {
    final now = DateTime.utc(2026, 12, 10, 14, 30);
    final outbox = MemoryOutboxStore();
    final client = MockClient((http.Request req) async {
      if (req.url.path == '/api/v1/tenants/me') {
        return http.Response(
          jsonEncode(<Map<String, dynamic>>[
            <String, dynamic>{
              'membershipId': 'mem-1',
              'tenantId': 'ten-1',
              'tenantSlug': 'acme',
              'tenantDisplayName': 'Acme',
              'role': 'Member',
              'status': 'Active',
            },
          ]),
          200,
        );
      }
      return http.Response('{}', 404);
    });

    final deps = AppDependencies(
      clockUtc: () => now,
      tokenStorage: MemorySecureTokenStorage(),
      offlineStore: MemoryOfflineStore(),
      outboxStore: outbox,
      httpClient: client,
    );
    await _seedAuth(deps, now);
    await deps.authController.restoreSession();

    await outbox.enqueue(
      OutboxOperation(
        id: 'op-ui',
        idempotencyKey: 'idem-ui',
        userId: 'tech@acme.com',
        tenantId: 'ten-1',
        workOrderId: 'wo-ui',
        operationType: OutboxOperationType.startWork,
        payloadSchemaVersion: 1,
        expectedResourceVersion: 1,
        dependsOnOperationIds: const <String>[],
        payloadJson: '{}',
        createdAtUtc: now,
        state: OutboxOperationState.conflict,
        lastError: 'Server v4 (InProgress): Version conflict',
      ),
    );

    await tester.pumpWidget(
      MaterialApp(
        home: SyncCenterScreen(
          authController: deps.authController,
          syncEngine: deps.syncEngine,
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Sync Center'), findsOneWidget);
    expect(find.text('Refresh & Rebase'), findsOneWidget);
    expect(find.text('Discard Local Change'), findsOneWidget);

    await tester.tap(find.text('Discard Local Change'));
    await tester.pumpAndSettle();

    expect(find.text('All Caught Up'), findsOneWidget);
  });
}
