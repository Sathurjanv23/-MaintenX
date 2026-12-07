import 'dart:convert';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:maintenx_mobile/core/di/app_dependencies.dart';
import 'package:maintenx_mobile/core/storage/secure_token_storage.dart';
import 'package:maintenx_mobile/features/auth/auth_models.dart';
import 'package:maintenx_mobile/features/dashboard/technician_dashboard_screen.dart';

void main() {
  testWidgets('TechnicianDashboardScreen loads assigned work orders and clears state on workspace switch', (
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

    final client = MockClient((http.Request req) async {
      final tenantId = req.headers['X-Tenant-Id'];
      if (req.url.path == '/api/v1/work-orders') {
        if (tenantId == 'ten-a') {
          return http.Response(
            jsonEncode(<String, dynamic>{
              'items': <Map<String, dynamic>>[
                <String, dynamic>{
                  'id': 'wo-a1',
                  'tenantId': 'ten-a',
                  'referenceNumber': 'WO-000001',
                  'title': 'Tenant A Chiller Fault',
                  'description': 'Check condenser pressure',
                  'category': 'Hvac',
                  'priority': 'High',
                  'status': 'Assigned',
                  'siteId': 'site-1',
                  'siteCode': 'S1',
                  'siteName': 'North Plant',
                  'version': 1,
                },
              ],
              'totalCount': 1,
            }),
            200,
          );
        }
        return http.Response(
          jsonEncode(<String, dynamic>{
            'items': <Map<String, dynamic>>[
              <String, dynamic>{
                'id': 'wo-b1',
                'tenantId': 'ten-b',
                'referenceNumber': 'WO-000009',
                'title': 'Tenant B Pump Seal',
                'description': 'Replace mechanical seal',
                'category': 'Mechanical',
                'priority': 'Medium',
                'status': 'InProgress',
                'siteId': 'site-2',
                'siteCode': 'S2',
                'siteName': 'South Plant',
                'version': 2,
              },
            ],
            'totalCount': 1,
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

    deps.authController.selectWorkspace(
      const TenantWorkspace(
        membershipId: 'm-a',
        tenantId: 'ten-a',
        tenantSlug: 'alpha',
        tenantDisplayName: 'Alpha Corp',
        role: 'Member',
        status: 'Active',
      ),
    );

    await tester.pumpWidget(
      MaterialApp(
        home: TechnicianDashboardScreen(
          authController: deps.authController,
          workOrderRepository: deps.workOrderRepository,
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Tenant A Chiller Fault'), findsOneWidget);
    expect(find.text('WO-000001'), findsOneWidget);

    deps.authController.selectWorkspace(
      const TenantWorkspace(
        membershipId: 'm-b',
        tenantId: 'ten-b',
        tenantSlug: 'beta',
        tenantDisplayName: 'Beta Corp',
        role: 'Member',
        status: 'Active',
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Tenant A Chiller Fault'), findsNothing);
    expect(find.text('Tenant B Pump Seal'), findsOneWidget);
  });
}
