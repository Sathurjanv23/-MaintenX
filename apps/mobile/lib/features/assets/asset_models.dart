class MobileAsset {
  const MobileAsset({
    required this.id,
    required this.tenantId,
    required this.assetTag,
    required this.name,
    required this.status,
    required this.warrantyStatus,
    required this.siteId,
    required this.siteCode,
    required this.siteName,
    required this.categoryName,
    this.serialNumber,
    this.manufacturer,
    this.model,
    this.locationDescription,
  });

  final String id;
  final String tenantId;
  final String assetTag;
  final String name;
  final String status;
  final String warrantyStatus;
  final String siteId;
  final String siteCode;
  final String siteName;
  final String categoryName;
  final String? serialNumber;
  final String? manufacturer;
  final String? model;
  final String? locationDescription;

  factory MobileAsset.fromJson(Map<String, dynamic> json) {
    return MobileAsset(
      id: (json['id'] ?? '').toString(),
      tenantId: (json['tenantId'] ?? '').toString(),
      assetTag: (json['assetTag'] ?? '').toString(),
      name: (json['name'] ?? '').toString(),
      status: (json['status'] ?? '').toString(),
      warrantyStatus: (json['warrantyStatus'] ?? '').toString(),
      siteId: (json['siteId'] ?? '').toString(),
      siteCode: (json['siteCode'] ?? '').toString(),
      siteName: (json['siteName'] ?? '').toString(),
      categoryName: (json['categoryName'] ?? '').toString(),
      serialNumber: json['serialNumber']?.toString(),
      manufacturer: json['manufacturer']?.toString(),
      model: json['model']?.toString(),
      locationDescription: json['locationDescription']?.toString(),
    );
  }
}

class AssetLifecycleEntry {
  const AssetLifecycleEntry({
    required this.id,
    required this.action,
    required this.occurredAtUtc,
    this.reason,
  });

  final String id;
  final String action;
  final DateTime occurredAtUtc;
  final String? reason;

  factory AssetLifecycleEntry.fromJson(Map<String, dynamic> json) {
    return AssetLifecycleEntry(
      id: (json['id'] ?? '').toString(),
      action: (json['action'] ?? json['eventType'] ?? '').toString(),
      occurredAtUtc: DateTime.tryParse((json['occurredAtUtc'] ?? '').toString())?.toUtc() ??
          DateTime.fromMillisecondsSinceEpoch(0, isUtc: true),
      reason: json['reason']?.toString() ?? json['notes']?.toString(),
    );
  }
}
