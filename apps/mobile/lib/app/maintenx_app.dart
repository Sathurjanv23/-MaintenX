import 'package:flutter/material.dart';
import '../core/config/app_config.dart';
import '../core/di/app_dependencies.dart';
import '../core/theme/app_theme.dart';
import '../features/auth/auth_controller.dart';
import '../features/auth/login_screen.dart';
import '../features/auth/workspace_selection_screen.dart';
import '../features/shell/splash_screen.dart';

class MaintenXApp extends StatefulWidget {
  MaintenXApp({
    super.key,
    AppDependencies? dependencies,
    this.autoRestoreSession = true,
  }) : dependencies = dependencies ?? AppDependencies();

  final AppDependencies dependencies;
  final bool autoRestoreSession;

  @override
  State<MaintenXApp> createState() => _MaintenXAppState();
}

class _MaintenXAppState extends State<MaintenXApp> {
  @override
  void initState() {
    super.initState();
    if (widget.autoRestoreSession) {
      Future<void>.microtask(() => widget.dependencies.authController.restoreSession());
    }
  }

  @override
  Widget build(BuildContext context) {
    final auth = widget.dependencies.authController;

    return MaterialApp(
      title: AppConfig.appName,
      debugShowCheckedModeBanner: false,
      theme: AppTheme.light(),
      home: ListenableBuilder(
        listenable: auth,
        builder: (BuildContext context, _) {
          switch (auth.status) {
            case AuthStatus.restoring:
              return const SplashScreen();
            case AuthStatus.unauthenticated:
              return LoginScreen(authController: auth);
            case AuthStatus.selectingWorkspace:
              return WorkspaceSelectionScreen(authController: auth);
            case AuthStatus.authenticated:
              final ws = auth.selectedWorkspace;
              return Scaffold(
                appBar: AppBar(
                  title: Text(ws?.tenantDisplayName ?? AppConfig.appName),
                  actions: <Widget>[
                    IconButton(
                      tooltip: 'Switch Workspace',
                      icon: const Icon(Icons.swap_horiz_rounded),
                      onPressed: () => auth.restoreSession(),
                    ),
                    IconButton(
                      tooltip: 'Sign Out',
                      icon: const Icon(Icons.logout_rounded),
                      onPressed: () => auth.signOut(),
                    ),
                  ],
                ),
                body: Center(
                  child: Text('Authenticated Workspace: ${ws?.tenantDisplayName ?? ''}'),
                ),
              );
          }
        },
      ),
    );
  }
}
