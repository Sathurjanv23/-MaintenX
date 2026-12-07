import '../config/app_config.dart';

typedef ClockUtc = DateTime Function();

class AppDependencies {
  AppDependencies({
    String? apiBaseUrl,
    ClockUtc? clockUtc,
  })  : apiBaseUrl = apiBaseUrl ?? AppConfig.apiBaseUrl,
        clockUtc = clockUtc ?? (() => DateTime.now().toUtc());

  final String apiBaseUrl;
  final ClockUtc clockUtc;
}
