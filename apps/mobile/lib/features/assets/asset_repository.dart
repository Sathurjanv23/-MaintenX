import 'dart:convert';
import '../../core/network/api_client.dart';
import '../../features/auth/auth_models.dart';
import 'asset_models.dart';

class AssetTagParser {
  static final RegExp _allowedTagPattern = RegExp(r'^[A-Za-z0-9._\-]{1,64}$');

  /// Treats scanned QR/barcode payloads as untrusted input.
  /// Rejects arbitrary URLs, credentials/tokens, control characters, and invalid tag formats.
  static String? parseTag(String rawInput) {
    final trimmed = rawInput.trim();
    if (trimmed.isEmpty) return null;

    final lower = trimmed.toLowerCase();
    if (lower.contains('http://') ||
        lower.contains('https://') ||
        lower.contains('token=') ||
        lower.contains('bearer ') ||
        lower.contains('password=')) {
      return null;
    }

    if (!_allowedTagPattern.hasMatch(trimmed)) {
      return null;
    }
    return trimmed;
  }
}

class AssetRepository {
  AssetRepository({required MaintenXApiClient apiClient}) : _apiClient = apiClient;

  final MaintenXApiClient _apiClient;

  Future<MobileAsset> lookupByTag({
    required String tenantId,
    required String rawTag,
  }) async {
    final tag = AssetTagParser.parseTag(rawTag);
    if (tag == null) {
      throw ApiException('Invalid or unsupported asset tag format.', statusCode: 400);
    }

    final encoded = Uri.encodeComponent(tag);
    final res = await _apiClient.authorizedRequest(
      'GET',
      '/api/v1/assets/by-tag/$encoded',
      tenantId: tenantId,
    );
    return MobileAsset.fromJson(jsonDecode(res.body) as Map<String, dynamic>);
  }

  Future<List<AssetLifecycleEntry>> getAssetHistory({
    required String tenantId,
    required String assetId,
  }) async {
    final res = await _apiClient.authorizedRequest(
      'GET',
      '/api/v1/assets/$assetId/history?page=1&pageSize=25',
      tenantId: tenantId,
    );
    final json = jsonDecode(res.body) as Map<String, dynamic>;
    final rawItems = (json['items'] as List<dynamic>?) ?? const <dynamic>[];
    return rawItems
        .whereType<Map<String, dynamic>>()
        .map(AssetLifecycleEntry.fromJson)
        .toList(growable: false);
  }
}
