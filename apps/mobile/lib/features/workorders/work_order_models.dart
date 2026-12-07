class MobileWorkOrder {
  const MobileWorkOrder({
    required this.id,
    required this.tenantId,
    required this.referenceNumber,
    required this.title,
    required this.description,
    required this.category,
    required this.priority,
    required this.status,
    required this.siteId,
    required this.siteCode,
    required this.siteName,
    required this.version,
    this.assignedToUserId,
    this.assetId,
    this.assetTag,
    this.assetName,
    this.scheduledDueAtUtc,
    this.safetyGuidelines,
    this.checklistSnapshotJson,
    this.resolutionSummary,
    this.laborMinutes = 0,
    this.laborCost = 0,
    this.partsCost = 0,
    this.updatedAtUtc,
    this.hasPendingLocalChanges = false,
  });

  final String id;
  final String tenantId;
  final String referenceNumber;
  final String title;
  final String description;
  final String category;
  final String priority;
  final String status;
  final String siteId;
  final String siteCode;
  final String siteName;
  final int version;
  final String? assignedToUserId;
  final String? assetId;
  final String? assetTag;
  final String? assetName;
  final DateTime? scheduledDueAtUtc;
  final String? safetyGuidelines;
  final String? checklistSnapshotJson;
  final String? resolutionSummary;
  final int laborMinutes;
  final double laborCost;
  final double partsCost;
  final DateTime? updatedAtUtc;
  final bool hasPendingLocalChanges;

  factory MobileWorkOrder.fromJson(Map<String, dynamic> json) {
    return MobileWorkOrder(
      id: (json['id'] ?? '').toString(),
      tenantId: (json['tenantId'] ?? '').toString(),
      referenceNumber: (json['referenceNumber'] ?? '').toString(),
      title: (json['title'] ?? '').toString(),
      description: (json['description'] ?? '').toString(),
      category: (json['category'] ?? 'General').toString(),
      priority: (json['priority'] ?? 'Medium').toString(),
      status: (json['status'] ?? 'Open').toString(),
      siteId: (json['siteId'] ?? '').toString(),
      siteCode: (json['siteCode'] ?? '').toString(),
      siteName: (json['siteName'] ?? '').toString(),
      version: (json['version'] as num?)?.toInt() ?? 1,
      assignedToUserId: json['assignedToUserId']?.toString(),
      assetId: json['assetId']?.toString(),
      assetTag: json['assetTag']?.toString(),
      assetName: json['assetName']?.toString(),
      scheduledDueAtUtc: json['scheduledDueAtUtc'] != null
          ? DateTime.tryParse(json['scheduledDueAtUtc'].toString())?.toUtc()
          : null,
      safetyGuidelines: json['safetyGuidelines']?.toString(),
      checklistSnapshotJson: json['checklistSnapshotJson']?.toString(),
      resolutionSummary: json['resolutionSummary']?.toString(),
      laborMinutes: (json['laborMinutes'] as num?)?.toInt() ?? 0,
      laborCost: (json['laborCost'] as num?)?.toDouble() ?? 0,
      partsCost: (json['partsCost'] as num?)?.toDouble() ?? 0,
      updatedAtUtc: json['updatedAtUtc'] != null
          ? DateTime.tryParse(json['updatedAtUtc'].toString())?.toUtc()
          : null,
    );
  }

  Map<String, dynamic> toJson() => <String, dynamic>{
        'id': id,
        'tenantId': tenantId,
        'referenceNumber': referenceNumber,
        'title': title,
        'description': description,
        'category': category,
        'priority': priority,
        'status': status,
        'siteId': siteId,
        'siteCode': siteCode,
        'siteName': siteName,
        'version': version,
        'assignedToUserId': assignedToUserId,
        'assetId': assetId,
        'assetTag': assetTag,
        'assetName': assetName,
        'scheduledDueAtUtc': scheduledDueAtUtc?.toIso8601String(),
        'safetyGuidelines': safetyGuidelines,
        'checklistSnapshotJson': checklistSnapshotJson,
        'resolutionSummary': resolutionSummary,
        'laborMinutes': laborMinutes,
        'laborCost': laborCost,
        'partsCost': partsCost,
        'updatedAtUtc': updatedAtUtc?.toIso8601String(),
      };
}

class WorkOrderChecklistItemState {
  const WorkOrderChecklistItemState({
    required this.checklistItemKey,
    required this.sortOrder,
    required this.title,
    required this.isRequired,
    required this.isCompleted,
    this.instructions,
    this.responseValue,
    this.version,
  });

  final String checklistItemKey;
  final int sortOrder;
  final String title;
  final String? instructions;
  final bool isRequired;
  final bool isCompleted;
  final String? responseValue;
  final int? version;

  factory WorkOrderChecklistItemState.fromJson(Map<String, dynamic> json) {
    return WorkOrderChecklistItemState(
      checklistItemKey: (json['checklistItemKey'] ?? '').toString(),
      sortOrder: (json['sortOrder'] as num?)?.toInt() ?? 0,
      title: (json['title'] ?? '').toString(),
      instructions: json['instructions']?.toString(),
      isRequired: json['isRequired'] == true,
      isCompleted: json['isCompleted'] == true,
      responseValue: json['responseValue']?.toString(),
      version: (json['version'] as num?)?.toInt(),
    );
  }
}

class WorkOrderChecklist {
  const WorkOrderChecklist({
    required this.workOrderId,
    required this.hasChecklist,
    required this.allRequiredCompleted,
    required this.items,
    this.checklistName,
    this.safetyGuidelines,
  });

  final String workOrderId;
  final String? checklistName;
  final String? safetyGuidelines;
  final bool hasChecklist;
  final bool allRequiredCompleted;
  final List<WorkOrderChecklistItemState> items;

  factory WorkOrderChecklist.fromJson(Map<String, dynamic> json) {
    final rawItems = (json['items'] as List<dynamic>?) ?? const <dynamic>[];
    return WorkOrderChecklist(
      workOrderId: (json['workOrderId'] ?? '').toString(),
      checklistName: json['checklistName']?.toString(),
      safetyGuidelines: json['safetyGuidelines']?.toString(),
      hasChecklist: json['hasChecklist'] == true,
      allRequiredCompleted: json['allRequiredCompleted'] == true,
      items: rawItems
          .whereType<Map<String, dynamic>>()
          .map(WorkOrderChecklistItemState.fromJson)
          .toList(growable: false),
    );
  }
}

class WorkOrderSafetyStatus {
  const WorkOrderSafetyStatus({
    required this.workOrderId,
    required this.requiresAcknowledgement,
    required this.currentUserAcknowledged,
    this.safetyGuidelines,
    this.safetySnapshotHash,
  });

  final String workOrderId;
  final bool requiresAcknowledgement;
  final String? safetyGuidelines;
  final String? safetySnapshotHash;
  final bool currentUserAcknowledged;

  factory WorkOrderSafetyStatus.fromJson(Map<String, dynamic> json) {
    return WorkOrderSafetyStatus(
      workOrderId: (json['workOrderId'] ?? '').toString(),
      requiresAcknowledgement: json['requiresAcknowledgement'] == true,
      safetyGuidelines: json['safetyGuidelines']?.toString(),
      safetySnapshotHash: json['safetySnapshotHash']?.toString(),
      currentUserAcknowledged: json['currentUserAcknowledged'] == true,
    );
  }
}

class PagedWorkOrders {
  const PagedWorkOrders({
    required this.items,
    required this.totalCount,
  });

  final List<MobileWorkOrder> items;
  final int totalCount;
}
