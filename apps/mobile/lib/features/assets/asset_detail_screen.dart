import 'package:flutter/material.dart';
import '../../core/theme/app_theme.dart';
import '../../shared/widgets/status_badge.dart';
import 'asset_models.dart';
import 'asset_repository.dart';

class AssetDetailScreen extends StatefulWidget {
  const AssetDetailScreen({
    super.key,
    required this.tenantId,
    required this.asset,
    required this.assetRepository,
  });

  final String tenantId;
  final MobileAsset asset;
  final AssetRepository assetRepository;

  @override
  State<AssetDetailScreen> createState() => _AssetDetailScreenState();
}

class _AssetDetailScreenState extends State<AssetDetailScreen> {
  List<AssetLifecycleEntry> _history = const <AssetLifecycleEntry>[];
  bool _isLoadingHistory = false;
  String? _historyError;

  @override
  void initState() {
    super.initState();
    Future<void>.microtask(_loadHistory);
  }

  Future<void> _loadHistory() async {
    setState(() {
      _isLoadingHistory = true;
      _historyError = null;
    });
    try {
      final items = await widget.assetRepository.getAssetHistory(
        tenantId: widget.tenantId,
        assetId: widget.asset.id,
      );
      if (!mounted) return;
      setState(() {
        _history = items;
        _isLoadingHistory = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _historyError = e.toString();
        _isLoadingHistory = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final asset = widget.asset;

    return Scaffold(
      appBar: AppBar(
        title: Text(asset.assetTag),
      ),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: <Widget>[
          Row(
            children: <Widget>[
              StatusBadge(label: asset.status, color: AppTheme.brandPrimary),
              const SizedBox(width: 8),
              StatusBadge(label: 'Warranty: ${asset.warrantyStatus}', color: Colors.teal),
            ],
          ),
          const SizedBox(height: 12),
          Text(
            asset.name,
            style: Theme.of(context).textTheme.titleLarge?.copyWith(fontWeight: FontWeight.bold),
          ),
          const SizedBox(height: 10),
          Card(
            child: Padding(
              padding: const EdgeInsets.all(14),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: <Widget>[
                  Text('Category: ${asset.categoryName}'),
                  Text('Site: ${asset.siteCode} - ${asset.siteName}'),
                  if (asset.manufacturer != null) Text('Manufacturer: ${asset.manufacturer}'),
                  if (asset.model != null) Text('Model: ${asset.model}'),
                  if (asset.serialNumber != null) Text('Serial: ${asset.serialNumber}'),
                  if (asset.locationDescription != null) Text('Location: ${asset.locationDescription}'),
                ],
              ),
            ),
          ),
          const SizedBox(height: 16),
          const Text(
            'Maintenance & Lifecycle History',
            style: TextStyle(fontSize: 16, fontWeight: FontWeight.bold),
          ),
          const SizedBox(height: 8),
          if (_isLoadingHistory) const LinearProgressIndicator(),
          if (_historyError != null)
            Text(_historyError!, style: TextStyle(color: Colors.red.shade700)),
          if (!_isLoadingHistory && _history.isEmpty && _historyError == null)
            const Text('No lifecycle history recorded for this asset.'),
          ..._history.map(
            (entry) => Card(
              child: ListTile(
                title: Text(entry.action, style: const TextStyle(fontWeight: FontWeight.w600)),
                subtitle: entry.reason != null ? Text(entry.reason!) : null,
                trailing: Text(
                  entry.occurredAtUtc.toIso8601String().split('T').first,
                  style: TextStyle(fontSize: 12, color: Colors.grey.shade600),
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}
