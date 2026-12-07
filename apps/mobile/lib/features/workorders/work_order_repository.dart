import 'dart:convert';
import '../../core/network/api_client.dart';
import 'work_order_models.dart';

class WorkOrderRepository {
  WorkOrderRepository({required MaintenXApiClient apiClient}) : _apiClient = apiClient;

  final MaintenXApiClient _apiClient;

  Future<PagedWorkOrders> listWorkOrders({
    required String tenantId,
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
    return PagedWorkOrders(items: items, totalCount: total);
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
}
