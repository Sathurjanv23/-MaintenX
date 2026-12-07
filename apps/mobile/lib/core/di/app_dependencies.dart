import 'package:http/http.dart' as http;
import '../config/app_config.dart';
import '../network/api_client.dart';
import '../storage/secure_token_storage.dart';
import '../../features/assets/asset_repository.dart';
import '../../features/auth/auth_controller.dart';
import '../../features/workorders/work_order_repository.dart';

typedef ClockUtc = DateTime Function();

class AppDependencies {
  AppDependencies({
    String? apiBaseUrl,
    ClockUtc? clockUtc,
    SecureTokenStorage? tokenStorage,
    http.Client? httpClient,
  })  : apiBaseUrl = apiBaseUrl ?? AppConfig.apiBaseUrl,
        clockUtc = clockUtc ?? (() => DateTime.now().toUtc()),
        tokenStorage = tokenStorage ?? PlatformSecureTokenStorage() {
    late final AuthController controller;
    apiClient = MaintenXApiClient(
      baseUrl: this.apiBaseUrl,
      tokenStorage: this.tokenStorage,
      httpClient: httpClient,
      clockUtc: this.clockUtc,
      onSessionInvalidated: () => controller.handleSessionInvalidated(),
    );
    controller = AuthController(
      apiClient: apiClient,
      tokenStorage: this.tokenStorage,
    );
    authController = controller;
    workOrderRepository = WorkOrderRepository(apiClient: apiClient);
    assetRepository = AssetRepository(apiClient: apiClient);
  }

  final String apiBaseUrl;
  final ClockUtc clockUtc;
  final SecureTokenStorage tokenStorage;
  late final MaintenXApiClient apiClient;
  late final AuthController authController;
  late final WorkOrderRepository workOrderRepository;
  late final AssetRepository assetRepository;
}
