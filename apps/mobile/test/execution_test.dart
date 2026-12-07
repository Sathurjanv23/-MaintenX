import 'dart:convert';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:maintenx_mobile/core/di/app_dependencies.dart';
import 'package:maintenx_mobile/core/storage/secure_token_storage.dart';
import 'package:maintenx_mobile/features/workorders/work_order_detail_screen.dart';

void main() {
  testWidgets('WorkOrderDetailScreen executes safety ack, start work, checklist, and submit resolution', (
    WidgetTester tester,
  ) async {
    final storage = MemorySecureTokenStorage();
    final now = DateTime.utc(2026, 12, 7, 12, 0);
    await storage.writeSession(
      StoredAuthSession(
        accessToken: 'jwt-1',
        refreshToken: 'ref-1',
        expiresAtUtc: now.add(const Duration(minutes: 10)),
        sessionId: 'sess-1',
        email: 'tech@acme.com',
      ),
    );

    String status = 'Assigned';
    int version = 1;
    bool safetyAcked = false;
    bool itemCompleted = false;

    final client = MockClient((http.Request req) async {
      if (req.url.path == '/api/v1/work-orders/wo-1') {
        return http.Response(
          jsonEncode(<String, dynamic>{
            'id': 'wo-1',
            'tenantId': 'ten-1',
            'referenceNumber': 'WO-000101',
            'title': 'Inspect Chiller',
            'description': 'Perform monthly safety and filter check',
            'category': 'Hvac',
            'priority': 'High',
            'status': status,
            'siteId': 'site-1',
            'siteCode': 'S1',
            'siteName': 'Main Plant',
            'version': version,
          }),
          200,
        );
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/checklist') {
        return http.Response(
          jsonEncode(<String, dynamic>{
            'workOrderId': 'wo-1',
            'checklistName': 'Chiller PM',
            'hasChecklist': true,
            'allRequiredCompleted': itemCompleted,
            'items': <Map<String, dynamic>>[
              <String, dynamic>{
                'checklistItemKey': 'item-1',
                'sortOrder': 1,
                'title': 'Verify lockout tagout',
                'isRequired': true,
                'isCompleted': itemCompleted,
                'version': itemCompleted ? 1 : 0,
              },
            ],
          }),
          200,
        );
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/safety-acknowledgements') {
        if (req.method == 'POST') {
          safetyAcked = true;
          return http.Response('{"id":"ack-1","isConfirmed":true}', 200);
        }
        return http.Response(
          jsonEncode(<String, dynamic>{
            'workOrderId': 'wo-1',
            'requiresAcknowledgement': true,
            'safetyGuidelines': 'LOTO required',
            'safetySnapshotHash': 'HASH1',
            'currentUserAcknowledged': safetyAcked,
          }),
          200,
        );
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/start') {
        status = 'InProgress';
        version = 2;
        return http.Response(
          jsonEncode(<String, dynamic>{
            'id': 'wo-1',
            'tenantId': 'ten-1',
            'referenceNumber': 'WO-000101',
            'title': 'Inspect Chiller',
            'description': 'Perform monthly safety and filter check',
            'category': 'Hvac',
            'priority': 'High',
            'status': status,
            'siteId': 'site-1',
            'siteCode': 'S1',
            'siteName': 'Main Plant',
            'version': version,
          }),
          200,
        );
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/checklist/items') {
        itemCompleted = true;
        return http.Response(
          jsonEncode(<String, dynamic>{
            'checklistItemKey': 'item-1',
            'sortOrder': 1,
            'title': 'Verify lockout tagout',
            'isRequired': true,
            'isCompleted': true,
            'version': 1,
          }),
          200,
        );
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/complete') {
        status = 'PendingVerification';
        version = 3;
        return http.Response(
          jsonEncode(<String, dynamic>{
            'id': 'wo-1',
            'tenantId': 'ten-1',
            'referenceNumber': 'WO-000101',
            'title': 'Inspect Chiller',
            'description': 'Perform monthly safety and filter check',
            'category': 'Hvac',
            'priority': 'High',
            'status': status,
            'siteId': 'site-1',
            'siteCode': 'S1',
            'siteName': 'Main Plant',
            'version': version,
          }),
          200,
        );
      }
      return http.Response('{}', 404);
    });

    final deps = AppDependencies(
      apiBaseUrl: 'https://api.maintenx.test',
      clockUtc: () => now,
      tokenStorage: storage,
      httpClient: client,
    );

    await tester.pumpWidget(
      MaterialApp(
        home: WorkOrderDetailScreen(
          tenantId: 'ten-1',
          workOrderId: 'wo-1',
          workOrderRepository: deps.workOrderRepository,
        ),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.text('Acknowledge Safety Guidelines'));
    await tester.pumpAndSettle();
    expect(find.text('Safety Acknowledged'), findsOneWidget);

    await tester.tap(find.text('Start Work'));
    await tester.pumpAndSettle();
    expect(find.text('InProgress'), findsOneWidget);

    await tester.tap(find.text('Verify lockout tagout (Required)'));
    await tester.pumpAndSettle();
    expect(find.text('Ready'), findsOneWidget);

    await tester.enterText(find.byType(TextField).first, 'Completed inspection');
    await tester.ensureVisible(find.text('Submit Resolution'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Submit Resolution'));
    await tester.pumpAndSettle();
    expect(find.text('PendingVerification'), findsOneWidget);
  });
}
