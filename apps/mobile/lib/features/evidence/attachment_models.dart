enum AttachmentKind {
  beforePhoto,
  afterPhoto,
  generalPhoto,
  customerSignature,
}

extension AttachmentKindApi on AttachmentKind {
  String get apiValue {
    switch (this) {
      case AttachmentKind.beforePhoto:
        return 'BeforePhoto';
      case AttachmentKind.afterPhoto:
        return 'AfterPhoto';
      case AttachmentKind.generalPhoto:
        return 'GeneralPhoto';
      case AttachmentKind.customerSignature:
        return 'CustomerSignature';
    }
  }
}

class WorkOrderAttachmentItem {
  const WorkOrderAttachmentItem({
    required this.id,
    required this.workOrderId,
    required this.kind,
    required this.status,
    required this.fileName,
    required this.contentType,
    required this.declaredSizeBytes,
    this.actualSizeBytes,
    this.verifiedSha256,
    required this.createdAtUtc,
  });

  factory WorkOrderAttachmentItem.fromJson(Map<String, dynamic> json) {
    return WorkOrderAttachmentItem(
      id: (json['id'] as String?) ?? '',
      workOrderId: (json['workOrderId'] as String?) ?? '',
      kind: (json['kind'] as String?) ?? '',
      status: (json['status'] as String?) ?? '',
      fileName: (json['fileName'] as String?) ?? '',
      contentType: (json['contentType'] as String?) ?? '',
      declaredSizeBytes: (json['declaredSizeBytes'] as num?)?.toInt() ?? 0,
      actualSizeBytes: (json['actualSizeBytes'] as num?)?.toInt(),
      verifiedSha256: json['verifiedSha256'] as String?,
      createdAtUtc: DateTime.tryParse((json['createdAtUtc'] as String?) ?? '')?.toUtc() ??
          DateTime.fromMillisecondsSinceEpoch(0, isUtc: true),
    );
  }

  final String id;
  final String workOrderId;
  final String kind;
  final String status;
  final String fileName;
  final String contentType;
  final int declaredSizeBytes;
  final int? actualSizeBytes;
  final String? verifiedSha256;
  final DateTime createdAtUtc;
}
