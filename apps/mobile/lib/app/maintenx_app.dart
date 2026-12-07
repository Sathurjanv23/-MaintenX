import 'package:flutter/material.dart';
import '../core/config/app_config.dart';
import '../core/di/app_dependencies.dart';
import '../core/routing/app_routes.dart';
import '../core/theme/app_theme.dart';
import '../features/shell/splash_screen.dart';

class MaintenXApp extends StatelessWidget {
  MaintenXApp({
    super.key,
    AppDependencies? dependencies,
  }) : dependencies = dependencies ?? AppDependencies();

  final AppDependencies dependencies;

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: AppConfig.appName,
      debugShowCheckedModeBanner: false,
      theme: AppTheme.light(),
      initialRoute: AppRoutes.splash,
      routes: <String, WidgetBuilder>{
        AppRoutes.splash: (_) => const SplashScreen(),
      },
    );
  }
}
