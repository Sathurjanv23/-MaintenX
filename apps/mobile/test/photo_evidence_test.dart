import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:maintenx_mobile/core/network/api_client.dart';
import 'package:maintenx_mobile/core/storage/offline_store.dart';
import 'package:maintenx_mobile/core/storage/secure_token_storage.dart';
import 'package:maintenx_mobile/features/evidence/attachment_models.dart';
import 'package:maintenx_mobile/features/evidence/attachment_repository.dart';
import 'package:maintenx_mobile/features/evidence/photo_evidence_section.dart';
import 'package:maintenx_mobile/features/sync/outbox_models.dart';
import 'package:maintenx_mobile/features/sync/outbox_store.dart';
import 'package:maintenx_mobile/features/sync/sync_engine.dart';
import 'package:maintenx_mobile/features/workorders/work_order_repository.dart';

Uint8List _sampleJpegWithExif() {
  // SOI (FF D8) + APP1 EXIF (FF E1, len 0x0008, "Exif\0\0") + SOS (FF DA) + payload + EOI (FF D9)
  return Uint8List.fromList(<int>[
    0xFF, 0xD8,
    0xFF, 0xE1, 0x00, 0x08, 0x45, 0x78, 0x69, 0x66, 0x00, 0x00,
    0xFF, 0xDA, 0x00, 0x03, 0x01, 0x11, 0x22,
    0xFF, 0xD9,
  ]);
}

Future<MemorySecureTokenStorage> _seededStorage(DateTime now) async {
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
  return storage;
}

void main() {
  test('stripJpegExif removes APP1 EXIF segment while keeping image scan data', () {
    final withExif = _sampleJpegWithExif();
    final stripped = AttachmentRepository.stripJpegExif(withExif);

    expect(stripped.length, lessThan(withExif.length));
    expect(stripped.sublist(0, 4), <int>[0xFF, 0xD8, 0xFF, 0xDA]);
    expect(stripped.sublist(stripped.length - 2), <int>[0xFF, 0xD9]);
  });

  test('AttachmentRepository queues offline photo in private dir and SyncEngine uploads & cleans up', () async {
    final now = DateTime.utc(2026, 12, 10, 15, 15);
    final tempDir = await Directory.systemTemp.createTemp('maintenx_photo_test_');
    addTearDown(() async {
      if (await tempDir.exists()) {
        await tempDir.delete(recursive: true);
      }
    });

    final storage = await _seededStorage(now);
    final outbox = MemoryOutboxStore();
    bool initiated = false;
    bool uploaded = false;
    bool finalized = false;

    final client = MockClient((http.Request req) async {
      if (req.url.path == '/api/v1/work-orders/wo-1/attachments/initiate' && req.method == 'POST') {
        initiated = true;
        return http.Response(
          jsonEncode(<String, dynamic>{
            'id': 'att-1',
            'workOrderId': 'wo-1',
            'kind': 'BeforePhoto',
            'status': 'Pending',
            'fileName': 'before.jpg',
            'contentType': 'image/jpeg',
            'declaredSizeBytes': 11,
            'createdAtUtc': now.toIso8601String(),
          }),
          201,
        );
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/attachments/att-1/content' && req.method == 'PUT') {
        uploaded = true;
        expect(req.headers['Content-Type'], 'image/jpeg');
        expect(req.bodyBytes.sublist(0, 4), <int>[0xFF, 0xD8, 0xFF, 0xDA]);
        return http.Response(
          jsonEncode(<String, dynamic>{
            'id': 'att-1',
            'workOrderId': 'wo-1',
            'kind': 'BeforePhoto',
            'status': 'Pending',
            'fileName': 'before.jpg',
            'contentType': 'image/jpeg',
            'declaredSizeBytes': req.bodyBytes.length,
            'createdAtUtc': now.toIso8601String(),
          }),
          200,
        );
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/attachments/att-1/finalize' && req.method == 'POST') {
        finalized = true;
        return http.Response(
          jsonEncode(<String, dynamic>{
            'id': 'att-1',
            'workOrderId': 'wo-1',
            'kind': 'BeforePhoto',
            'status': 'Available',
            'fileName': 'before.jpg',
            'contentType': 'image/jpeg',
            'declaredSizeBytes': 11,
            'actualSizeBytes': 11,
            'createdAtUtc': now.toIso8601String(),
          }),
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
    final attachmentRepo = AttachmentRepository(
      apiClient: apiClient,
      outboxStore: outbox,
      clockUtc: () => now,
      privateDirectoryProvider: () async => tempDir,
    );
    final woRepo = WorkOrderRepository(
      apiClient: apiClient,
      offlineStore: MemoryOfflineStore(),
      clockUtc: () => now,
    );
    final syncEngine = SyncEngine(
      apiClient: apiClient,
      outboxStore: outbox,
      workOrderRepository: woRepo,
      attachmentRepository: attachmentRepo,
      clockUtc: () => now,
    );

    final op = await attachmentRepo.enqueueOfflineAttachment(
      userId: 'tech@acme.com',
      tenantId: 'ten-1',
      workOrderId: 'wo-1',
      expectedVersion: 1,
      kind: AttachmentKind.beforePhoto,
      fileName: 'before.jpg',
      contentType: 'image/jpeg',
      rawBytes: _sampleJpegWithExif(),
    );

    final payload = jsonDecode(op.payloadJson) as Map<String, dynamic>;
    final localFile = File(payload['localFilePath'] as String);
    expect(await localFile.exists(), isTrue);

    final summary = await syncEngine.syncNow(userId: 'tech@acme.com', tenantId: 'ten-1');
    expect(summary.acknowledgedCount, 1);
    expect(initiated, isTrue);
    expect(uploaded, isTrue);
    expect(finalized, isTrue);
    expect(await localFile.exists(), isFalse);

    final opsAfter = await outbox.listForScope(userId: 'tech@acme.com', tenantId: 'ten-1');
    expect(opsAfter.single.state, OutboxOperationState.acknowledged);
  });

  testWidgets('PhotoEvidenceSection captures and uploads before photo', (WidgetTester tester) async {
    final now = DateTime.utc(2026, 12, 10, 15, 15);
    final storage = await _seededStorage(now);
    int listCalls = 0;

    final client = MockClient((http.Request req) async {
      if (req.url.path == '/api/v1/work-orders/wo-1/attachments' && req.method == 'GET') {
        listCalls++;
        if (listCalls == 1) {
          return http.Response('[]', 200);
        }
        return http.Response(
          jsonEncode(<Map<String, dynamic>>[
            <String, dynamic>{
              'id': 'att-1',
              'workOrderId': 'wo-1',
              'kind': 'BeforePhoto',
              'status': 'Available',
              'fileName': 'before.jpg',
              'contentType': 'image/jpeg',
              'declaredSizeBytes': 11,
              'actualSizeBytes': 11,
              'createdAtUtc': now.toIso8601String(),
            },
          ]),
          200,
        );
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/attachments/initiate') {
        return http.Response(
          jsonEncode(<String, dynamic>{
            'id': 'att-1',
            'workOrderId': 'wo-1',
            'kind': 'BeforePhoto',
            'status': 'Pending',
            'fileName': 'before.jpg',
            'contentType': 'image/jpeg',
            'declaredSizeBytes': 11,
            'createdAtUtc': now.toIso8601String(),
          }),
          201,
        );
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/attachments/att-1/content') {
        return http.Response('{}', 200);
      }
      if (req.url.path == '/api/v1/work-orders/wo-1/attachments/att-1/finalize') {
        return http.Response(
          jsonEncode(<String, dynamic>{
            'id': 'att-1',
            'workOrderId': 'wo-1',
            'kind': 'BeforePhoto',
            'status': 'Available',
            'fileName': 'before.jpg',
            'contentType': 'image/jpeg',
            'declaredSizeBytes': 11,
            'actualSizeBytes': 11,
            'createdAtUtc': now.toIso8601String(),
          }),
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
    final repo = AttachmentRepository(apiClient: apiClient, clockUtc: () => now);

    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: PhotoEvidenceSection(
            tenantId: 'ten-1',
            workOrderId: 'wo-1',
            expectedVersion: 1,
            attachmentRepository: repo,
            onCapturePhoto: (_) async => _sampleJpegWithExif(),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Capture Before'), findsOneWidget);
    await tester.tap(find.text('Capture Before'));
    await tester.pumpAndSettle();

    expect(find.text('BeforePhoto uploaded and verified.'), findsOneWidget);
    expect(find.text('Before photos: 1 • After photos: 0'), findsOneWidget);
  });
}
