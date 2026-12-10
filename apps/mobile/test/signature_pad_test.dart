import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:maintenx_mobile/core/network/api_client.dart';
import 'package:maintenx_mobile/core/storage/secure_token_storage.dart';
import 'package:maintenx_mobile/features/evidence/attachment_repository.dart';
import 'package:maintenx_mobile/features/evidence/signature_pad_section.dart';
import 'package:maintenx_mobile/features/sync/outbox_models.dart';
import 'package:maintenx_mobile/features/sync/outbox_store.dart';

Uint8List _validPngBytes() => Uint8List.fromList(<int>[
      0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
      0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
    ]);

void main() {
  testWidgets('SignaturePadSection uploads signature attachment and submits immutable sign-off', (
    WidgetTester tester,
  ) async {
    final now = DateTime.utc(2026, 12, 10, 16, 10);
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

    bool signOffPosted = false;
    final client = MockClient((http.Request req) async {
      if (req.url.path == '/api/v1/work-orders/wo-1/sign-off' && req.method == 'GET') {
        return http.Response('{}', 404);
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/attachments/initiate') {
        return http.Response(
          jsonEncode(<String, dynamic>{'id': 'att-sig-1', 'status': 'Pending', 'createdAtUtc': now.toIso8601String()}),
          201,
        );
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/attachments/att-sig-1/content') {
        return http.Response('{}', 200);
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/attachments/att-sig-1/finalize') {
        return http.Response(
          jsonEncode(<String, dynamic>{'id': 'att-sig-1', 'status': 'Available', 'createdAtUtc': now.toIso8601String()}),
          200,
        );
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/sign-off' && req.method == 'POST') {
        signOffPosted = true;
        final body = jsonDecode(req.body) as Map<String, dynamic>;
        expect(body['signatoryName'], 'Jane Customer');
        expect(body['signatureAttachmentId'], 'att-sig-1');
        return http.Response(
          jsonEncode(<String, dynamic>{'id': 'so-1', 'signatoryName': 'Jane Customer'}),
          200,
        );
      }
      return http.Response('{}', 404);
    });

    final apiClient = MaintenXApiClient(
      baseUrl: 'https://api.maintenx.test',
      tokenStorage: storage,
      httpClient: client,
      clockUtc: () => now,
    );
    final attachmentRepo = AttachmentRepository(apiClient: apiClient, clockUtc: () => now);

    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: SingleChildScrollView(
            child: SignaturePadSection(
              tenantId: 'ten-1',
              workOrderId: 'wo-1',
              expectedVersion: 2,
              apiClient: apiClient,
              attachmentRepository: attachmentRepo,
              onExportSignaturePng: () async => _validPngBytes(),
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    await tester.enterText(find.byType(TextField).first, 'Jane Customer');
    await tester.tap(find.text('Confirm Sign-Off'));
    await tester.pumpAndSettle();

    expect(signOffPosted, isTrue);
    expect(find.text('Signed off by Jane Customer and recorded.'), findsOneWidget);
  });

  testWidgets('SignaturePadSection queues offline signature and dependent sign-off when offline', (
    WidgetTester tester,
  ) async {
    final now = DateTime.utc(2026, 12, 10, 16, 10);
    final tempDir = await Directory.systemTemp.createTemp('maintenx_sig_test_');
    addTearDown(() async {
      if (await tempDir.exists()) {
        await tempDir.delete(recursive: true);
      }
    });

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
    final client = MockClient((http.Request req) async => http.Response('Offline', 503));
    final apiClient = MaintenXApiClient(
      baseUrl: 'https://api.maintenx.test',
      tokenStorage: storage,
      httpClient: client,
      clockUtc: () => now,
    );
    final attachmentRepo = AttachmentRepository(
      apiClient: apiClient,
      outboxStore: outbox,
      clockUtc: () => now,
      privateDirectoryProvider: () async => tempDir,
    );

    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: SingleChildScrollView(
            child: SignaturePadSection(
              tenantId: 'ten-1',
              workOrderId: 'wo-1',
              expectedVersion: 2,
              apiClient: apiClient,
              attachmentRepository: attachmentRepo,
              outboxStore: outbox,
              userId: 'tech@acme.com',
              onExportSignaturePng: () async => _validPngBytes(),
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    await tester.enterText(find.byType(TextField).first, 'Offline Customer');
    await tester.runAsync(() async {
      await tester.tap(find.text('Confirm Sign-Off'));
      await Future<void>.delayed(const Duration(milliseconds: 200));
    });
    await tester.pump();
    await tester.pump();

    final ops = await outbox.listForScope(userId: 'tech@acme.com', tenantId: 'ten-1');
    expect(ops.length, 2);
    expect(ops[0].operationType, OutboxOperationType.uploadAttachment);
    expect(ops[1].operationType, OutboxOperationType.submitSignOff);
    expect(ops[1].dependsOnOperationIds, <String>[ops[0].id]);
  });
}
