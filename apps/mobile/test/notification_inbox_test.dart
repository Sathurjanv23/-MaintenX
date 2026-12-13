import 'dart:convert';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:maintenx_mobile/core/di/app_dependencies.dart';
import 'package:maintenx_mobile/core/storage/secure_token_storage.dart';
import 'package:maintenx_mobile/features/auth/auth_models.dart';
import 'package:maintenx_mobile/features/dashboard/technician_dashboard_screen.dart';
import 'package:maintenx_mobile/features/notifications/notification_inbox_screen.dart';

void main() {
  testWidgets('NotificationInboxScreen loads inbox, marks read, and updates preferences', (
    WidgetTester tester,
  ) async {
    final storage = MemorySecureTokenStorage();
    final now = DateTime.utc(2026, 12, 11, 5, 0);
    await storage.writeSession(
      StoredAuthSession(
        accessToken: 'jwt-1',
        refreshToken: 'ref-1',
        expiresAtUtc: now.add(const Duration(minutes: 10)),
        sessionId: 'sess-1',
        email: 'tech@acme.com',
      ),
    );

    bool isRead = false;
    bool emailEnabled = true;

    final client = MockClient((http.Request req) async {
      if (req.url.path == '/api/v1/notifications' && req.method == 'GET') {
        return http.Response(
          jsonEncode(<String, dynamic>{
            'items': <Map<String, dynamic>>[
              <String, dynamic>{
                'id': 'notif-1',
                'eventType': 'WorkOrderAssigned',
                'severity': 'Info',
                'title': 'WO-000010 Assigned',
                'message': 'Boiler pressure check assigned.',
                'resourceType': 'WorkOrder',
                'resourceId': 'wo-10',
                'isRead': isRead,
                'createdAtUtc': '2026-12-11T04:55:00Z',
              },
            ],
            'totalCount': 1,
            'unreadCount': isRead ? 0 : 1,
            'page': 1,
            'pageSize': 50,
          }),
          200,
        );
      }
      if (req.url.path == '/api/v1/notifications/notif-1/read' && req.method == 'POST') {
        isRead = true;
        return http.Response(
          jsonEncode(<String, dynamic>{
            'id': 'notif-1',
            'eventType': 'WorkOrderAssigned',
            'severity': 'Info',
            'title': 'WO-000010 Assigned',
            'message': 'Boiler pressure check assigned.',
            'resourceType': 'WorkOrder',
            'resourceId': 'wo-10',
            'isRead': true,
            'readAtUtc': '2026-12-11T05:00:00Z',
            'createdAtUtc': '2026-12-11T04:55:00Z',
          }),
          200,
        );
      }
      if (req.url.path == '/api/v1/notifications/preferences' && req.method == 'GET') {
        return http.Response(
          jsonEncode(<String, dynamic>{
            'items': <Map<String, dynamic>>[
              <String, dynamic>{
                'eventType': 'WorkOrderAssigned',
                'channel': 'Email',
                'isEnabled': emailEnabled,
              },
            ],
          }),
          200,
        );
      }
      if (req.url.path == '/api/v1/notifications/preferences' && req.method == 'PUT') {
        final body = jsonDecode(req.body) as Map<String, dynamic>;
        emailEnabled = body['isEnabled'] as bool;
        return http.Response(
          jsonEncode(<String, dynamic>{
            'eventType': body['eventType'],
            'channel': body['channel'],
            'isEnabled': emailEnabled,
            'updatedAtUtc': '2026-12-11T05:00:00Z',
          }),
          200,
        );
      }
      return http.Response('{}', 404);
    });

    final deps = AppDependencies(tokenStorage: storage, httpClient: client, clockUtc: () => now);
    int latestUnread = -1;

    await tester.pumpWidget(
      MaterialApp(
        home: NotificationInboxScreen(
          tenantId: 'ten-a',
          notificationRepository: deps.notificationRepository,
          onUnreadCountChanged: (int v) => latestUnread = v,
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Notifications (1)'), findsOneWidget);
    expect(find.text('WO-000010 Assigned'), findsOneWidget);
    expect(latestUnread, 1);

    await tester.tap(find.text('Mark read'));
    await tester.pumpAndSettle();

    expect(find.text('Notifications (0)'), findsOneWidget);
    expect(latestUnread, 0);

    await tester.tap(find.text('Preferences'));
    await tester.pumpAndSettle();

    expect(find.text('WorkOrderAssigned'), findsOneWidget);
    await tester.tap(find.byType(SwitchListTile));
    await tester.pumpAndSettle();
    expect(emailEnabled, isFalse);
  });

  testWidgets('TechnicianDashboardScreen shows unread notification badge', (
    WidgetTester tester,
  ) async {
    final storage = MemorySecureTokenStorage();
    final now = DateTime.utc(2026, 12, 11, 5, 0);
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
      if (req.url.path == '/api/v1/work-orders') {
        return http.Response(
          jsonEncode(<String, dynamic>{'items': <dynamic>[], 'page': 1, 'pageSize': 50, 'totalCount': 0}),
          200,
        );
      }
      if (req.url.path == '/api/v1/notifications/unread-count') {
        return http.Response(jsonEncode(<String, dynamic>{'unreadCount': 4}), 200);
      }
      if (req.url.path == '/api/v1/tenants') {
        return http.Response(
          jsonEncode(<Map<String, dynamic>>[
            <String, dynamic>{
              'membershipId': 'm-1',
              'tenantId': 'ten-a',
              'tenantSlug': 'acme-a',
              'tenantDisplayName': 'Acme A',
              'role': 'Member',
              'status': 'Active',
              'tenantStatus': 'Active',
            },
          ]),
          200,
        );
      }
      return http.Response('{}', 404);
    });

    final deps = AppDependencies(tokenStorage: storage, httpClient: client, clockUtc: () => now);
    deps.authController.selectWorkspace(
      const TenantWorkspace(
        membershipId: 'm-1',
        tenantId: 'ten-a',
        tenantSlug: 'acme-a',
        tenantDisplayName: 'Acme A',
        role: 'Member',
        status: 'Active',
      ),
    );

    await tester.pumpWidget(
      MaterialApp(
        home: TechnicianDashboardScreen(
          authController: deps.authController,
          workOrderRepository: deps.workOrderRepository,
          notificationRepository: deps.notificationRepository,
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.byTooltip('Notifications'), findsOneWidget);
    expect(find.text('4'), findsOneWidget);
  });
}
