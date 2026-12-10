import 'dart:convert';
import 'dart:io';
import 'package:path/path.dart' as p;
import 'package:path_provider/path_provider.dart';
import 'package:sqflite_sqlcipher/sqflite.dart';
import '../config/app_config.dart';
import '../../features/assets/asset_models.dart';
import '../../features/workorders/work_order_models.dart';
import 'secure_token_storage.dart';

abstract class OfflineStore {
  Future<void> upsertWorkOrders({
    required String userId,
    required String tenantId,
    required List<MobileWorkOrder> items,
    required DateTime cachedAtUtc,
  });

  Future<List<MobileWorkOrder>> getCachedWorkOrders({
    required String userId,
    required String tenantId,
    required DateTime nowUtc,
  });

  Future<void> upsertAsset({
    required String userId,
    required String tenantId,
    required MobileAsset asset,
    required DateTime cachedAtUtc,
  });

  Future<MobileAsset?> findCachedAssetByTag({
    required String userId,
    required String tenantId,
    required String tag,
    required DateTime nowUtc,
  });

  Future<void> clearTenantCache({
    required String userId,
    required String tenantId,
  });

  Future<void> clearUserData(String userId);
}

class EncryptedSqliteOfflineStore implements OfflineStore {
  EncryptedSqliteOfflineStore({required SecureTokenStorage tokenStorage})
      : _tokenStorage = tokenStorage;

  static const int _schemaVersion = 1;
  static const String _dbFileName = 'maintenx_field_encrypted.db';

  final SecureTokenStorage _tokenStorage;
  Database? _db;

  Future<Database> _openDb() async {
    if (_db != null && _db!.isOpen) return _db!;
    final dir = await getApplicationSupportDirectory();
    final dbPath = p.join(dir.path, _dbFileName);
    final key = await _tokenStorage.readOrCreateDatabaseKey();

    try {
      _db = await openDatabase(
        dbPath,
        password: key,
        version: _schemaVersion,
        onCreate: (Database db, int version) async {
          await _createTables(db);
        },
      );
      return _db!;
    } catch (_) {
      // Corruption or key mismatch recovery: wipe local cache DB and recreate cleanly.
      final file = File(dbPath);
      if (await file.exists()) {
        await file.delete();
      }
      _db = await openDatabase(
        dbPath,
        password: key,
        version: _schemaVersion,
        onCreate: (Database db, int version) async {
          await _createTables(db);
        },
      );
      return _db!;
    }
  }

  Future<void> _createTables(Database db) async {
    await db.execute('''
      CREATE TABLE IF NOT EXISTS cached_work_orders (
        user_id TEXT NOT NULL,
        tenant_id TEXT NOT NULL,
        work_order_id TEXT NOT NULL,
        payload_json TEXT NOT NULL,
        cached_at_utc TEXT NOT NULL,
        PRIMARY KEY (user_id, tenant_id, work_order_id)
      )
    ''');
    await db.execute('''
      CREATE TABLE IF NOT EXISTS cached_assets (
        user_id TEXT NOT NULL,
        tenant_id TEXT NOT NULL,
        asset_tag TEXT NOT NULL,
        payload_json TEXT NOT NULL,
        cached_at_utc TEXT NOT NULL,
        PRIMARY KEY (user_id, tenant_id, asset_tag)
      )
    ''');
  }

  @override
  Future<void> upsertWorkOrders({
    required String userId,
    required String tenantId,
    required List<MobileWorkOrder> items,
    required DateTime cachedAtUtc,
  }) async {
    final db = await _openDb();
    final batch = db.batch();
    final trimmed = items.take(AppConfig.maxCachedWorkOrdersPerWorkspace);
    for (final wo in trimmed) {
      batch.insert(
        'cached_work_orders',
        <String, Object?>{
          'user_id': userId,
          'tenant_id': tenantId,
          'work_order_id': wo.id,
          'payload_json': jsonEncode(wo.toJson()),
          'cached_at_utc': cachedAtUtc.toUtc().toIso8601String(),
        },
        conflictAlgorithm: ConflictAlgorithm.replace,
      );
    }
    await batch.commit(noResult: true);
  }

  @override
  Future<List<MobileWorkOrder>> getCachedWorkOrders({
    required String userId,
    required String tenantId,
    required DateTime nowUtc,
  }) async {
    final db = await _openDb();
    final cutoff = nowUtc.toUtc().subtract(AppConfig.offlineAccessGracePeriod).toIso8601String();
    await db.delete(
      'cached_work_orders',
      where: 'user_id = ? AND tenant_id = ? AND cached_at_utc < ?',
      whereArgs: <Object?>[userId, tenantId, cutoff],
    );

    final rows = await db.query(
      'cached_work_orders',
      where: 'user_id = ? AND tenant_id = ?',
      whereArgs: <Object?>[userId, tenantId],
    );

    return rows
        .map((r) => MobileWorkOrder.fromJson(
              jsonDecode(r['payload_json']! as String) as Map<String, dynamic>,
            ))
        .toList(growable: false);
  }

  @override
  Future<void> upsertAsset({
    required String userId,
    required String tenantId,
    required MobileAsset asset,
    required DateTime cachedAtUtc,
  }) async {
    final db = await _openDb();
    await db.insert(
      'cached_assets',
      <String, Object?>{
        'user_id': userId,
        'tenant_id': tenantId,
        'asset_tag': asset.assetTag,
        'payload_json': jsonEncode(<String, dynamic>{
          'id': asset.id,
          'tenantId': asset.tenantId,
          'assetTag': asset.assetTag,
          'name': asset.name,
          'status': asset.status,
          'warrantyStatus': asset.warrantyStatus,
          'siteId': asset.siteId,
          'siteCode': asset.siteCode,
          'siteName': asset.siteName,
          'categoryName': asset.categoryName,
          'serialNumber': asset.serialNumber,
          'manufacturer': asset.manufacturer,
          'model': asset.model,
          'locationDescription': asset.locationDescription,
        }),
        'cached_at_utc': cachedAtUtc.toUtc().toIso8601String(),
      },
      conflictAlgorithm: ConflictAlgorithm.replace,
    );
  }

  @override
  Future<MobileAsset?> findCachedAssetByTag({
    required String userId,
    required String tenantId,
    required String tag,
    required DateTime nowUtc,
  }) async {
    final db = await _openDb();
    final cutoff = nowUtc.toUtc().subtract(AppConfig.offlineAccessGracePeriod);
    final rows = await db.query(
      'cached_assets',
      where: 'user_id = ? AND tenant_id = ? AND asset_tag = ?',
      whereArgs: <Object?>[userId, tenantId, tag],
      limit: 1,
    );
    if (rows.isEmpty) return null;
    final cachedAt = DateTime.tryParse(rows.first['cached_at_utc']! as String)?.toUtc();
    if (cachedAt == null || cachedAt.isBefore(cutoff)) {
      return null;
    }
    return MobileAsset.fromJson(
      jsonDecode(rows.first['payload_json']! as String) as Map<String, dynamic>,
    );
  }

  @override
  Future<void> clearTenantCache({
    required String userId,
    required String tenantId,
  }) async {
    final db = await _openDb();
    await db.delete('cached_work_orders', where: 'user_id = ? AND tenant_id = ?', whereArgs: <Object?>[userId, tenantId]);
    await db.delete('cached_assets', where: 'user_id = ? AND tenant_id = ?', whereArgs: <Object?>[userId, tenantId]);
  }

  @override
  Future<void> clearUserData(String userId) async {
    final db = await _openDb();
    await db.delete('cached_work_orders', where: 'user_id = ?', whereArgs: <Object?>[userId]);
    await db.delete('cached_assets', where: 'user_id = ?', whereArgs: <Object?>[userId]);
  }
}

class MemoryOfflineStore implements OfflineStore {
  final Map<String, Map<String, _CachedEntry<MobileWorkOrder>>> _workOrders =
      <String, Map<String, _CachedEntry<MobileWorkOrder>>>{};
  final Map<String, Map<String, _CachedEntry<MobileAsset>>> _assets =
      <String, Map<String, _CachedEntry<MobileAsset>>>{};

  String _scopeKey(String userId, String tenantId) => '$userId::$tenantId';

  @override
  Future<void> upsertWorkOrders({
    required String userId,
    required String tenantId,
    required List<MobileWorkOrder> items,
    required DateTime cachedAtUtc,
  }) async {
    final scope = _workOrders.putIfAbsent(_scopeKey(userId, tenantId), () => <String, _CachedEntry<MobileWorkOrder>>{});
    for (final wo in items.take(AppConfig.maxCachedWorkOrdersPerWorkspace)) {
      scope[wo.id] = _CachedEntry<MobileWorkOrder>(wo, cachedAtUtc.toUtc());
    }
  }

  @override
  Future<List<MobileWorkOrder>> getCachedWorkOrders({
    required String userId,
    required String tenantId,
    required DateTime nowUtc,
  }) async {
    final scope = _workOrders[_scopeKey(userId, tenantId)];
    if (scope == null) return const <MobileWorkOrder>[];
    final cutoff = nowUtc.toUtc().subtract(AppConfig.offlineAccessGracePeriod);
    scope.removeWhere((_, v) => v.cachedAtUtc.isBefore(cutoff));
    return scope.values.map((e) => e.value).toList(growable: false);
  }

  @override
  Future<void> upsertAsset({
    required String userId,
    required String tenantId,
    required MobileAsset asset,
    required DateTime cachedAtUtc,
  }) async {
    final scope = _assets.putIfAbsent(_scopeKey(userId, tenantId), () => <String, _CachedEntry<MobileAsset>>{});
    scope[asset.assetTag] = _CachedEntry<MobileAsset>(asset, cachedAtUtc.toUtc());
  }

  @override
  Future<MobileAsset?> findCachedAssetByTag({
    required String userId,
    required String tenantId,
    required String tag,
    required DateTime nowUtc,
  }) async {
    final scope = _assets[_scopeKey(userId, tenantId)];
    if (scope == null) return null;
    final entry = scope[tag];
    if (entry == null) return null;
    final cutoff = nowUtc.toUtc().subtract(AppConfig.offlineAccessGracePeriod);
    if (entry.cachedAtUtc.isBefore(cutoff)) {
      scope.remove(tag);
      return null;
    }
    return entry.value;
  }

  @override
  Future<void> clearTenantCache({
    required String userId,
    required String tenantId,
  }) async {
    _workOrders.remove(_scopeKey(userId, tenantId));
    _assets.remove(_scopeKey(userId, tenantId));
  }

  @override
  Future<void> clearUserData(String userId) async {
    _workOrders.removeWhere((k, _) => k.startsWith('$userId::'));
    _assets.removeWhere((k, _) => k.startsWith('$userId::'));
  }
}

class _CachedEntry<T> {
  const _CachedEntry(this.value, this.cachedAtUtc);
  final T value;
  final DateTime cachedAtUtc;
}
