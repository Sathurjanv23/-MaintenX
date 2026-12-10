import 'dart:convert';
import '../../core/network/api_client.dart';
import '../../core/storage/offline_store.dart';
import 'work_order_models.dart';

class WorkOrderRepository {
  WorkOrderRepository({
    required MaintenXApiClient apiClient,
    OfflineStore? offlineStore,
    DateTime Function()? clockUtc,
  })  : _apiClient = apiClient,
        _offlineStore = offlineStore,
        _clockUtc = clockUtc ?? (() => DateTime.now().toUtc());

  final MaintenXApiClient _apiClient;
  final OfflineStore? _offlineStore;
  final DateTime Function() _clockUtc;

  Future<PagedWorkOrders> listWorkOrders({
    required String tenantId,
    String? userId,
    String? status,
    String? search,
    int page = 1,
    int pageSize = 25,
  }) async {
    final params = <String, String>{
      'page': page.toString(),
      'pageSize': pageSize.toString(),
    };
    if (status != null && status.isNotEmpty) {
      params['status'] = status;
    }
    if (search != null && search.trim().isNotEmpty) {
      params['search'] = search.trim();
    }

    final query = Uri(queryParameters: params).query;
    try {
      final res = await _apiClient.authorizedRequest(
        'GET',
        '/api/v1/work-orders?$query',
        tenantId: tenantId,
      );
      final json = jsonDecode(res.body) as Map<String, dynamic>;
      final rawItems = (json['items'] as List<dynamic>?) ?? const <dynamic>[];
      final items = rawItems
          .whereType<Map<String, dynamic>>()
          .map(MobileWorkOrder.fromJson)
          .toList(growable: false);
      final total = (json['totalCount'] as num?)?.toInt() ?? items.length;
      final store = _offlineStore;
      if (store != null && userId != null && userId.isNotEmpty) {
        await store.upsertWorkOrders(
          userId: userId,
          tenantId: tenantId,
          items: items,
          cachedAtUtc: _clockUtc(),
        );
      }
      return PagedWorkOrders(items: items, totalCount: total);
    } catch (_) {
      final store = _offlineStore;
      if (store != null && userId != null && userId.isNotEmpty) {
        final cached = await store.getCachedWorkOrders(
          userId: userId,
          tenantId: tenantId,
          nowUtc: _clockUtc(),
        );
        if (cached.isNotEmpty) {
          return PagedWorkOrders(items: cached, totalCount: cached.length);
        }
      }
      rethrow;
    }
  }

  Future<MobileWorkOrder> getWorkOrder({
    required String tenantId,
    required String workOrderId,
  }) async {
    final res = await _apiClient.authorizedRequest(
      'GET',
      '/api/v1/work-orders/$workOrderId',
      tenantId: tenantId,
    );
    return MobileWorkOrder.fromJson(jsonDecode(res.body) as Map<String, dynamic>);
  }

  Future<WorkOrderChecklist> getChecklist({
    required String tenantId,
    required String workOrderId,
  }) async {
    final res = await _apiClient.authorizedRequest(
      'GET',
      '/api/v1/work-orders/$workOrderId/checklist',
      tenantId: tenantId,
    );
    return WorkOrderChecklist.fromJson(jsonDecode(res.body) as Map<String, dynamic>);
  }

  Future<WorkOrderSafetyStatus> getSafetyStatus({
    required String tenantId,
    required String workOrderId,
  }) async {
    final res = await _apiClient.authorizedRequest(
      'GET',
      '/api/v1/work-orders/$workOrderId/safety-acknowledgements',
      tenantId: tenantId,
    );
    return WorkOrderSafetyStatus.fromJson(jsonDecode(res.body) as Map<String, dynamic>);
  }

  Future<void> acknowledgeSafety({
    required String tenantId,
    required String workOrderId,
    String? expectedSafetyHash,
  }) async {
    await _apiClient.authorizedRequest(
      'POST',
      '/api/v1/work-orders/$workOrderId/safety-acknowledgements',
      tenantId: tenantId,
      body: <String, dynamic>{
        'isConfirmed': true,
        'expectedSafetyHash': expectedSafetyHash,
      },
    );
  }

  Future<MobileWorkOrder> startWork({
    required String tenantId,
    required String workOrderId,
    required int expectedVersion,
  }) async {
    final res = await _apiClient.authorizedRequest(
      'POST',
      '/api/v1/work-orders/$workOrderId/start',
      tenantId: tenantId,
      body: <String, dynamic>{'expectedVersion': expectedVersion},
    );
    return MobileWorkOrder.fromJson(jsonDecode(res.body) as Map<String, dynamic>);
  }

  Future<MobileWorkOrder> putOnHold({
    required String tenantId,
    required String workOrderId,
    required int expectedVersion,
    required String reason,
  }) async {
    final res = await _apiClient.authorizedRequest(
      'POST',
      '/api/v1/work-orders/$workOrderId/hold',
      tenantId: tenantId,
      body: <String, dynamic>{'expectedVersion': expectedVersion, 'reason': reason},
    );
    return MobileWorkOrder.fromJson(jsonDecode(res.body) as Map<String, dynamic>);
  }

  Future<MobileWorkOrder> resumeWork({
    required String tenantId,
    required String workOrderId,
    required int expectedVersion,
  }) async {
    final res = await _apiClient.authorizedRequest(
      'POST',
      '/api/v1/work-orders/$workOrderId/resume',
      tenantId: tenantId,
      body: <String, dynamic>{'expectedVersion': expectedVersion},
    );
    return MobileWorkOrder.fromJson(jsonDecode(res.body) as Map<String, dynamic>);
  }

  Future<WorkOrderChecklistItemState> upsertChecklistItem({
    required String tenantId,
    required String workOrderId,
    required String checklistItemKey,
    required bool isCompleted,
    String? responseValue,
    int? expectedVersion,
  }) async {
    final res = await _apiClient.authorizedRequest(
      'PUT',
      '/api/v1/work-orders/$workOrderId/checklist/items',
      tenantId: tenantId,
      body: <String, dynamic>{
        'checklistItemKey': checklistItemKey,
        'isCompleted': isCompleted,
        'responseValue': responseValue,
        'expectedVersion': expectedVersion,
      },
    );
    return WorkOrderChecklistItemState.fromJson(jsonDecode(res.body) as Map<String, dynamic>);
  }

  Future<MobileWorkOrder> submitResolution({
    required String tenantId,
    required String workOrderId,
    required String resolutionSummary,
    required int laborMinutes,
    required double laborCost,
    required double partsCost,
    required int expectedVersion,
  }) async {
    final res = await _apiClient.authorizedRequest(
      'POST',
      '/api/v1/work-orders/$workOrderId/complete',
      tenantId: tenantId,
      body: <String, dynamic>{
        'resolutionSummary': resolutionSummary,
        'laborMinutes': laborMinutes,
        'laborCost': laborCost,
        'partsCost': partsCost,
        'expectedVersion': expectedVersion,
      },
    );
    return MobileWorkOrder.fromJson(jsonDecode(res.body) as Map<String, dynamic>);
  }
}
