class AppConfig {
  static const String appName = 'MaintenX Field';
  static const String appVersion = '0.2.0-field';

  /// Default to Android emulator loopback; override via --dart-define=API_BASE_URL=...
  static const String apiBaseUrl = String.fromEnvironment(
    'API_BASE_URL',
    defaultValue: 'http://10.0.2.2:5000',
  );

  static const Duration requestTimeout = Duration(seconds: 20);
  static const Duration offlineAccessGracePeriod = Duration(days: 7);
  static const int maxCachedWorkOrdersPerWorkspace = 200;
  static const int syncBatchLimit = 20;
}
