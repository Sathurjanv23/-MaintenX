import 'package:http/http.dart' as http;
import '../config/app_config.dart';
import '../network/api_client.dart';
import '../storage/offline_store.dart';
import '../storage/secure_token_storage.dart';
import '../../features/assets/asset_repository.dart';
import '../../features/auth/auth_controller.dart';
import '../../features/evidence/attachment_repository.dart';
import '../../features/notifications/notification_repository.dart';
import '../../features/sync/outbox_store.dart';
import '../../features/sync/sync_engine.dart';
import '../../features/workorders/work_order_repository.dart';

typedef ClockUtc = DateTime Function();

class AppDependencies {
  AppDependencies({
    String? apiBaseUrl,
    ClockUtc? clockUtc,
    SecureTokenStorage? tokenStorage,
    OfflineStore? offlineStore,
    OutboxStore? outboxStore,
    http.Client? httpClient,
  })  : apiBaseUrl = apiBaseUrl ?? AppConfig.apiBaseUrl,
        clockUtc = clockUtc ?? (() => DateTime.now().toUtc()),
        tokenStorage = tokenStorage ?? PlatformSecureTokenStorage() {
    this.offlineStore = offlineStore ?? EncryptedSqliteOfflineStore(tokenStorage: this.tokenStorage);
    this.outboxStore = outboxStore ?? SqliteOutboxStore(tokenStorage: this.tokenStorage);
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
    workOrderRepository = WorkOrderRepository(
      apiClient: apiClient,
      offlineStore: this.offlineStore,
      clockUtc: this.clockUtc,
    );
    assetRepository = AssetRepository(
      apiClient: apiClient,
      offlineStore: this.offlineStore,
      clockUtc: this.clockUtc,
    );
    attachmentRepository = AttachmentRepository(
      apiClient: apiClient,
      outboxStore: this.outboxStore,
      clockUtc: this.clockUtc,
    );
    syncEngine = SyncEngine(
      apiClient: apiClient,
      outboxStore: this.outboxStore,
      workOrderRepository: workOrderRepository,
      attachmentRepository: attachmentRepository,
      clockUtc: this.clockUtc,
    );
    notificationRepository = NotificationRepository(apiClient: apiClient);
  }

  final String apiBaseUrl;
  final ClockUtc clockUtc;
  final SecureTokenStorage tokenStorage;
  late final OfflineStore offlineStore;
  late final OutboxStore outboxStore;
  late final MaintenXApiClient apiClient;
  late final AuthController authController;
  late final WorkOrderRepository workOrderRepository;
  late final AssetRepository assetRepository;
  late final AttachmentRepository attachmentRepository;
  late final SyncEngine syncEngine;
  late final NotificationRepository notificationRepository;
}
