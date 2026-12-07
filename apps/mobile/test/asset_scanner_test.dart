import 'dart:convert';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:maintenx_mobile/core/di/app_dependencies.dart';
import 'package:maintenx_mobile/core/storage/secure_token_storage.dart';
import 'package:maintenx_mobile/features/assets/asset_repository.dart';
import 'package:maintenx_mobile/features/assets/asset_scanner_screen.dart';

void main() {
  test('AssetTagParser validates safe tags and rejects URLs and token payloads', () {
    expect(AssetTagParser.parseTag('CMP-001_A'), 'CMP-001_A');
    expect(AssetTagParser.parseTag('https://evil.example/payload'), isNull);
    expect(AssetTagParser.parseTag('token=secret123'), isNull);
    expect(AssetTagParser.parseTag('   '), isNull);
  });

  testWidgets('AssetScannerScreen looks up authorized asset tag and suppresses duplicate scans', (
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

    int lookupCalls = 0;
    final client = MockClient((http.Request req) async {
      if (req.url.path == '/api/v1/assets/by-tag/PUMP-01') {
        lookupCalls++;
        return http.Response(
          jsonEncode(<String, dynamic>{
            'id': 'ast-1',
            'tenantId': 'ten-1',
            'assetTag': 'PUMP-01',
            'name': 'Chilled Water Pump',
            'status': 'Active',
            'warrantyStatus': 'InWarranty',
            'siteId': 'site-1',
            'siteCode': 'S1',
            'siteName': 'Main Plant',
            'categoryName': 'Pumps',
          }),
          200,
        );
      }
      if (req.url.path == '/api/v1/assets/ast-1/history') {
        return http.Response(
          jsonEncode(<String, dynamic>{
            'items': <Map<String, dynamic>>[
              <String, dynamic>{
                'id': 'h-1',
                'action': 'Commissioned',
                'occurredAtUtc': '2026-11-01T10:00:00Z',
                'reason': 'Initial install',
              },
            ],
          }),
          200,
        );
      }
      if (req.url.path == '/api/v1/assets/by-tag/DENIED-01') {
        return http.Response('{"detail":"Site access denied"}', 403);
      }
      return http.Response('{}', 404);
    });

    final deps = AppDependencies(
      apiBaseUrl: 'https://api.maintenx.test',
      clockUtc: () => now,
      tokenStorage: storage,
      httpClient: client,
    );

    late ValueChanged<String> triggerScan;
    await tester.pumpWidget(
      MaterialApp(
        home: AssetScannerScreen(
          tenantId: 'ten-1',
          assetRepository: AssetRepository(apiClient: deps.apiClient),
          clockUtc: () => now,
          scannerBuilder: (_, onDetected) {
            triggerScan = onDetected;
            return const SizedBox.shrink();
          },
        ),
      ),
    );

    // Denied tag shows authorization error
    await tester.enterText(find.byType(TextField), 'DENIED-01');
    await tester.tap(find.text('Lookup'));
    await tester.pumpAndSettle();
    expect(find.text('Site access denied'), findsOneWidget);

    // Valid scan + immediate duplicate scan -> only 1 lookup call
    triggerScan('PUMP-01');
    triggerScan('PUMP-01');
    await tester.pumpAndSettle();

    expect(lookupCalls, 1);
    expect(find.text('Chilled Water Pump'), findsOneWidget);
    expect(find.text('Commissioned'), findsOneWidget);
  });
}
