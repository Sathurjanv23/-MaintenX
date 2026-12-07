import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:maintenx_mobile/app/maintenx_app.dart';
import 'package:maintenx_mobile/core/di/app_dependencies.dart';
import 'package:maintenx_mobile/core/storage/secure_token_storage.dart';
import 'package:maintenx_mobile/core/theme/app_theme.dart';
import 'package:maintenx_mobile/shared/widgets/empty_state_view.dart';
import 'package:maintenx_mobile/shared/widgets/offline_banner.dart';
import 'package:maintenx_mobile/shared/widgets/status_badge.dart';

void main() {
  testWidgets('MaintenXApp renders SplashScreen while restoring session', (WidgetTester tester) async {
    final deps = AppDependencies(tokenStorage: MemorySecureTokenStorage());
    await tester.pumpWidget(MaintenXApp(dependencies: deps, autoRestoreSession: false));

    expect(find.text('MaintenX'), findsWidgets);
    expect(find.text('Field Architecture Ready'), findsOneWidget);
  });

  testWidgets('MaintenXApp routes to LoginScreen when no session is stored', (WidgetTester tester) async {
    final deps = AppDependencies(tokenStorage: MemorySecureTokenStorage());
    await tester.pumpWidget(MaintenXApp(dependencies: deps, autoRestoreSession: true));
    await tester.pumpAndSettle();

    expect(find.text('Sign in to MaintenX Field'), findsOneWidget);
  });

  testWidgets('Shared UI components render status, offline banner, and empty state', (WidgetTester tester) async {
    await tester.pumpWidget(
      MaterialApp(
        theme: AppTheme.light(),
        home: Scaffold(
          body: Column(
            children: <Widget>[
              const OfflineBanner(isOffline: true, pendingSyncCount: 3),
              StatusBadge(label: 'InProgress', color: AppTheme.statusColor('InProgress')),
              const Expanded(
                child: EmptyStateView(
                  icon: Icons.assignment_outlined,
                  title: 'No Assigned Work Orders',
                  message: 'Assigned tickets will appear here.',
                ),
              ),
            ],
          ),
        ),
      ),
    );

    expect(find.text('Offline Mode — 3 pending operation(s)'), findsOneWidget);
    expect(find.text('InProgress'), findsOneWidget);
    expect(find.text('No Assigned Work Orders'), findsOneWidget);
  });
}
