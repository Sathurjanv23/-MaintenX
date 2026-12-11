class MobileNotification {
  const MobileNotification({
    required this.id,
    this.siteId,
    required this.eventType,
    required this.severity,
    required this.title,
    required this.message,
    required this.resourceType,
    required this.resourceId,
    required this.isRead,
    this.readAtUtc,
    required this.createdAtUtc,
  });

  final String id;
  final String? siteId;
  final String eventType;
  final String severity;
  final String title;
  final String message;
  final String resourceType;
  final String resourceId;
  final bool isRead;
  final DateTime? readAtUtc;
  final DateTime createdAtUtc;

  factory MobileNotification.fromJson(Map<String, dynamic> json) {
    return MobileNotification(
      id: json['id'] as String? ?? '',
      siteId: json['siteId'] as String?,
      eventType: json['eventType'] as String? ?? '',
      severity: json['severity'] as String? ?? 'Info',
      title: json['title'] as String? ?? '',
      message: json['message'] as String? ?? '',
      resourceType: json['resourceType'] as String? ?? '',
      resourceId: json['resourceId'] as String? ?? '',
      isRead: json['isRead'] as bool? ?? false,
      readAtUtc: json['readAtUtc'] != null ? DateTime.tryParse(json['readAtUtc'] as String) : null,
      createdAtUtc: DateTime.tryParse(json['createdAtUtc'] as String? ?? '') ?? DateTime.fromMillisecondsSinceEpoch(0, isUtc: true),
    );
  }
}

class MobileNotificationPage {
  const MobileNotificationPage({
    required this.items,
    required this.totalCount,
    required this.unreadCount,
    required this.page,
    required this.pageSize,
  });

  final List<MobileNotification> items;
  final int totalCount;
  final int unreadCount;
  final int page;
  final int pageSize;

  factory MobileNotificationPage.fromJson(Map<String, dynamic> json) {
    final rawItems = json['items'] as List<dynamic>? ?? const <dynamic>[];
    return MobileNotificationPage(
      items: rawItems
          .whereType<Map<String, dynamic>>()
          .map(MobileNotification.fromJson)
          .toList(growable: false),
      totalCount: (json['totalCount'] as num?)?.toInt() ?? 0,
      unreadCount: (json['unreadCount'] as num?)?.toInt() ?? 0,
      page: (json['page'] as num?)?.toInt() ?? 1,
      pageSize: (json['pageSize'] as num?)?.toInt() ?? 20,
    );
  }
}

class MobileNotificationPreference {
  const MobileNotificationPreference({
    required this.eventType,
    required this.channel,
    required this.isEnabled,
    this.updatedAtUtc,
  });

  final String eventType;
  final String channel;
  final bool isEnabled;
  final DateTime? updatedAtUtc;

  factory MobileNotificationPreference.fromJson(Map<String, dynamic> json) {
    return MobileNotificationPreference(
      eventType: json['eventType'] as String? ?? '',
      channel: json['channel'] as String? ?? 'InApp',
      isEnabled: json['isEnabled'] as bool? ?? true,
      updatedAtUtc: json['updatedAtUtc'] != null ? DateTime.tryParse(json['updatedAtUtc'] as String) : null,
    );
  }
}
