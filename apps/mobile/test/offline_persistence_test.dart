import 'package:flutter_test/flutter_test.dart';
import 'package:maintenx_mobile/core/config/app_config.dart';
import 'package:maintenx_mobile/core/storage/offline_store.dart';
import 'package:maintenx_mobile/features/assets/asset_models.dart';
import 'package:maintenx_mobile/features/workorders/work_order_models.dart';

void main() {
  test('MemoryOfflineStore isolates cached work orders and assets by user and tenant', () async {
    final store = MemoryOfflineStore();
    final now = DateTime.utc(2026, 12, 7, 12, 0);

    await store.upsertWorkOrders(
      userId: 'user-1',
      tenantId: 'ten-a',
      cachedAtUtc: now,
      items: const <MobileWorkOrder>[
        MobileWorkOrder(
          id: 'wo-1',
          tenantId: 'ten-a',
          referenceNumber: 'WO-001',
          title: 'Tenant A Task',
          description: 'Desc',
          category: 'General',
          priority: 'Medium',
          status: 'Assigned',
          siteId: 'site-1',
          siteCode: 'S1',
          siteName: 'North',
          version: 1,
        ),
      ],
    );

    await store.upsertAsset(
      userId: 'user-1',
      tenantId: 'ten-a',
      cachedAtUtc: now,
      asset: const MobileAsset(
        id: 'ast-1',
        tenantId: 'ten-a',
        assetTag: 'PUMP-1',
        name: 'Main Pump',
        status: 'Active',
        warrantyStatus: 'InWarranty',
        siteId: 'site-1',
        siteCode: 'S1',
        siteName: 'North',
        categoryName: 'Pumps',
      ),
    );

    // Same user & tenant returns cached data
    expect((await store.getCachedWorkOrders(userId: 'user-1', tenantId: 'ten-a', nowUtc: now)).length, 1);
    expect(await store.findCachedAssetByTag(userId: 'user-1', tenantId: 'ten-a', tag: 'PUMP-1', nowUtc: now), isNotNull);

    // Different tenant or different user sees nothing
    expect(await store.getCachedWorkOrders(userId: 'user-1', tenantId: 'ten-b', nowUtc: now), isEmpty);
    expect(await store.getCachedWorkOrders(userId: 'user-2', tenantId: 'ten-a', nowUtc: now), isEmpty);
    expect(await store.findCachedAssetByTag(userId: 'user-1', tenantId: 'ten-b', tag: 'PUMP-1', nowUtc: now), isNull);

    // Expired retention window excludes stale entries
    final expiredNow = now.add(AppConfig.offlineAccessGracePeriod).add(const Duration(minutes: 1));
    expect(await store.getCachedWorkOrders(userId: 'user-1', tenantId: 'ten-a', nowUtc: expiredNow), isEmpty);
    expect(await store.findCachedAssetByTag(userId: 'user-1', tenantId: 'ten-a', tag: 'PUMP-1', nowUtc: expiredNow), isNull);
  });
}
