import 'dart:convert';
import '../../core/network/api_client.dart';
import '../../core/storage/offline_store.dart';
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
  AssetRepository({
    required MaintenXApiClient apiClient,
    OfflineStore? offlineStore,
    DateTime Function()? clockUtc,
  })  : _apiClient = apiClient,
        _offlineStore = offlineStore,
        _clockUtc = clockUtc ?? (() => DateTime.now().toUtc());

  final MaintenXApiClient _apiClient;
  final OfflineStore? _offlineStore;
  final DateTime Function() _clockUtc;

  Future<MobileAsset> lookupByTag({
    required String tenantId,
    required String rawTag,
    String? userId,
  }) async {
    final tag = AssetTagParser.parseTag(rawTag);
    if (tag == null) {
      throw ApiException('Invalid or unsupported asset tag format.', statusCode: 400);
    }

    final encoded = Uri.encodeComponent(tag);
    try {
      final res = await _apiClient.authorizedRequest(
        'GET',
        '/api/v1/assets/by-tag/$encoded',
        tenantId: tenantId,
      );
      final asset = MobileAsset.fromJson(jsonDecode(res.body) as Map<String, dynamic>);
      final store = _offlineStore;
      if (store != null && userId != null && userId.isNotEmpty) {
        await store.upsertAsset(
          userId: userId,
          tenantId: tenantId,
          asset: asset,
          cachedAtUtc: _clockUtc(),
        );
      }
      return asset;
    } on ApiException {
      rethrow;
    } catch (_) {
      final store = _offlineStore;
      if (store != null && userId != null && userId.isNotEmpty) {
        final cached = await store.findCachedAssetByTag(
          userId: userId,
          tenantId: tenantId,
          tag: tag,
          nowUtc: _clockUtc(),
        );
        if (cached != null) return cached;
      }
      rethrow;
    }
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
