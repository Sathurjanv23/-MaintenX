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
import 'package:maintenx_mobile/features/workorders/work_order_detail_screen.dart';
import 'package:maintenx_mobile/features/workorders/work_order_models.dart';

void main() {
  testWidgets('Offline Submit Resolution depends on queued evidence and shows pending sync banner', (
    WidgetTester tester,
  ) async {
    final now = DateTime.utc(2026, 12, 10, 16, 20);
    final storage = MemorySecureTokenStorage();
    await storage.writeSession(
      StoredAuthSession(
        accessToken: 'jwt-1',
        refreshToken: 'ref-1',
        expiresAtUtc: now.add(const Duration(minutes: 10)),
        sessionId: 'sess-1',
        email: 'tech@acme.com',
      ),
    );
    final outbox = MemoryOutboxStore();
    await outbox.enqueue(
      OutboxOperation(
        id: 'att-prior',
        idempotencyKey: 'idem-att-prior',
        userId: 'tech@acme.com',
        tenantId: 'ten-1',
        workOrderId: 'wo-1',
        operationType: OutboxOperationType.uploadAttachment,
        payloadSchemaVersion: 1,
        expectedResourceVersion: 2,
        dependsOnOperationIds: const <String>[],
        payloadJson: '{}',
        createdAtUtc: now,
      ),
    );
    await outbox.enqueue(
      OutboxOperation(
        id: 'so-prior',
        idempotencyKey: 'idem-so-prior',
        userId: 'tech@acme.com',
        tenantId: 'ten-1',
        workOrderId: 'wo-1',
        operationType: OutboxOperationType.submitSignOff,
        payloadSchemaVersion: 1,
        expectedResourceVersion: 2,
        dependsOnOperationIds: const <String>['att-prior'],
        payloadJson: '{}',
        createdAtUtc: now.add(const Duration(seconds: 1)),
      ),
    );

    final client = MockClient((http.Request req) async {
      // Simulate network exception when submitting resolution
      throw http.ClientException('Offline');
    });

    final deps = AppDependencies(
      clockUtc: () => now,
      tokenStorage: storage,
      offlineStore: MemoryOfflineStore(),
      outboxStore: outbox,
      httpClient: client,
    );

    const initialWo = MobileWorkOrder(
      id: 'wo-1',
      tenantId: 'ten-1',
      referenceNumber: 'WO-000101',
      title: 'Compressor Inspection',
      description: 'Inspect compressor',
      category: 'Mechanical',
      priority: 'High',
      status: 'InProgress',
      siteId: 'site-1',
      siteCode: 'S1',
      siteName: 'Main Plant',
      version: 2,
    );

    await tester.pumpWidget(
      MaterialApp(
        home: WorkOrderDetailScreen(
          tenantId: 'ten-1',
          workOrderId: 'wo-1',
          initialWorkOrder: initialWo,
          workOrderRepository: deps.workOrderRepository,
          outboxStore: outbox,
          userId: 'tech@acme.com',
        ),
      ),
    );
    await tester.pumpAndSettle();

    await tester.enterText(find.widgetWithText(TextField, 'Resolution Summary'), 'Replaced belt and tested');
    final submitBtn = find.widgetWithText(ElevatedButton, 'Submit Resolution');
    await tester.ensureVisible(submitBtn);
    await tester.pumpAndSettle();
    await tester.tap(submitBtn);
    await tester.pumpAndSettle();

    await tester.drag(find.byType(ListView), const Offset(0, 600));
    await tester.pumpAndSettle();
    expect(find.text('Completion pending synchronization'), findsOneWidget);

    final ops = await outbox.listForScope(userId: 'tech@acme.com', tenantId: 'ten-1');
    final resOp = ops.firstWhere((o) => o.operationType == OutboxOperationType.submitResolution);
    expect(resOp.dependsOnOperationIds, containsAll(<String>['att-prior', 'so-prior']));
    final payload = jsonDecode(resOp.payloadJson) as Map<String, dynamic>;
    expect(payload['resolutionSummary'], 'Replaced belt and tested');
  });
}
