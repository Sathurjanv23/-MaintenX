import 'dart:convert';
import '../../core/network/api_client.dart';
import 'notification_models.dart';

class NotificationRepository {
  NotificationRepository({required MaintenXApiClient apiClient}) : _apiClient = apiClient;

  final MaintenXApiClient _apiClient;

  Future<MobileNotificationPage> listNotifications({
    required String tenantId,
    bool unreadOnly = false,
    int page = 1,
    int pageSize = 50,
  }) async {
    final query = <String>['page=$page', 'pageSize=$pageSize'];
    if (unreadOnly) query.add('unreadOnly=true');
    final res = await _apiClient.authorizedRequest(
      'GET',
      '/api/v1/notifications?${query.join('&')}',
      tenantId: tenantId,
    );
    final body = jsonDecode(res.body) as Map<String, dynamic>;
    return MobileNotificationPage.fromJson(body);
  }

  Future<int> getUnreadCount({required String tenantId}) async {
    final res = await _apiClient.authorizedRequest(
      'GET',
      '/api/v1/notifications/unread-count',
      tenantId: tenantId,
    );
    final body = jsonDecode(res.body) as Map<String, dynamic>;
    return (body['unreadCount'] as num?)?.toInt() ?? 0;
  }

  Future<MobileNotification> markRead({
    required String tenantId,
    required String notificationId,
  }) async {
    final res = await _apiClient.authorizedRequest(
      'POST',
      '/api/v1/notifications/$notificationId/read',
      tenantId: tenantId,
    );
    final body = jsonDecode(res.body) as Map<String, dynamic>;
    return MobileNotification.fromJson(body);
  }

  Future<int> markAllRead({required String tenantId}) async {
    final res = await _apiClient.authorizedRequest(
      'POST',
      '/api/v1/notifications/read-all',
      tenantId: tenantId,
    );
    final body = jsonDecode(res.body) as Map<String, dynamic>;
    return (body['markedCount'] as num?)?.toInt() ?? 0;
  }

  Future<List<MobileNotificationPreference>> getPreferences({required String tenantId}) async {
    final res = await _apiClient.authorizedRequest(
      'GET',
      '/api/v1/notifications/preferences',
      tenantId: tenantId,
    );
    final body = jsonDecode(res.body) as Map<String, dynamic>;
    final items = body['items'] as List<dynamic>? ?? const <dynamic>[];
    return items
        .whereType<Map<String, dynamic>>()
        .map(MobileNotificationPreference.fromJson)
        .toList(growable: false);
  }

  Future<MobileNotificationPreference> updatePreference({
    required String tenantId,
    required String eventType,
    required String channel,
    required bool isEnabled,
  }) async {
    final res = await _apiClient.authorizedRequest(
      'PUT',
      '/api/v1/notifications/preferences',
      tenantId: tenantId,
      body: <String, dynamic>{
        'eventType': eventType,
        'channel': channel,
        'isEnabled': isEnabled,
      },
    );
    final body = jsonDecode(res.body) as Map<String, dynamic>;
    return MobileNotificationPreference.fromJson(body);
  }
}
