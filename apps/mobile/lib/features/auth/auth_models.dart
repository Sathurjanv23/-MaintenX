class TenantWorkspace {
  const TenantWorkspace({
    required this.membershipId,
    required this.tenantId,
    required this.tenantSlug,
    required this.tenantDisplayName,
    required this.role,
    required this.status,
  });

  final String membershipId;
  final String tenantId;
  final String tenantSlug;
  final String tenantDisplayName;
  final String role;
  final String status;

  bool get isActive => status.toLowerCase() == 'active';

  factory TenantWorkspace.fromJson(Map<String, dynamic> json) {
    return TenantWorkspace(
      membershipId: (json['membershipId'] ?? '').toString(),
      tenantId: (json['tenantId'] ?? '').toString(),
      tenantSlug: (json['tenantSlug'] ?? '').toString(),
      tenantDisplayName: (json['tenantDisplayName'] ?? '').toString(),
      role: (json['role'] ?? '').toString(),
      status: (json['status'] ?? '').toString(),
    );
  }
}

class ApiException implements Exception {
  ApiException(this.message, {this.statusCode, this.errorCode});

  final String message;
  final int? statusCode;
  final String? errorCode;

  @override
  String toString() => message;
}
