import 'package:flutter/material.dart';
import 'package:mobile_scanner/mobile_scanner.dart';
import '../../core/theme/app_theme.dart';
import '../auth/auth_models.dart';
import 'asset_detail_screen.dart';
import 'asset_repository.dart';

typedef ScannerViewBuilder = Widget Function(BuildContext context, ValueChanged<String> onRawCodeDetected);

class AssetScannerScreen extends StatefulWidget {
  const AssetScannerScreen({
    super.key,
    required this.tenantId,
    required this.assetRepository,
    this.clockUtc,
    this.scannerBuilder,
  });

  final String tenantId;
  final AssetRepository assetRepository;
  final DateTime Function()? clockUtc;
  final ScannerViewBuilder? scannerBuilder;

  @override
  State<AssetScannerScreen> createState() => _AssetScannerScreenState();
}

class _AssetScannerScreenState extends State<AssetScannerScreen> {
  final TextEditingController _manualTagController = TextEditingController();
  bool _isLookingUp = false;
  String? _errorMessage;
  String? _lastScannedCode;
  DateTime? _lastScannedAtUtc;

  DateTime _nowUtc() => widget.clockUtc?.call() ?? DateTime.now().toUtc();

  @override
  void dispose() {
    _manualTagController.dispose();
    super.dispose();
  }

  Future<void> _handleRawCode(String rawCode) async {
    final now = _nowUtc();
    if (_isLookingUp) return;
    if (_lastScannedCode == rawCode &&
        _lastScannedAtUtc != null &&
        now.difference(_lastScannedAtUtc!) < const Duration(seconds: 2)) {
      return;
    }

    _lastScannedCode = rawCode;
    _lastScannedAtUtc = now;

    final parsed = AssetTagParser.parseTag(rawCode);
    if (parsed == null) {
      setState(() {
        _errorMessage = 'Invalid or untrusted asset tag payload.';
      });
      return;
    }

    setState(() {
      _isLookingUp = true;
      _errorMessage = null;
    });

    try {
      final asset = await widget.assetRepository.lookupByTag(
        tenantId: widget.tenantId,
        rawTag: parsed,
      );
      if (!mounted) return;
      setState(() => _isLookingUp = false);
      await Navigator.of(context).push(
        MaterialPageRoute<void>(
          builder: (_) => AssetDetailScreen(
            tenantId: widget.tenantId,
            asset: asset,
            assetRepository: widget.assetRepository,
          ),
        ),
      );
    } on ApiException catch (e) {
      if (!mounted) return;
      setState(() {
        _errorMessage = e.message;
        _isLookingUp = false;
      });
    } catch (_) {
      if (!mounted) return;
      setState(() {
        _errorMessage = 'Unable to look up asset tag. Check connectivity.';
        _isLookingUp = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Scan Equipment Tag')),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: <Widget>[
          SizedBox(
            height: 240,
            child: ClipRRect(
              borderRadius: BorderRadius.circular(14),
              child: widget.scannerBuilder != null
                  ? widget.scannerBuilder!(context, _handleRawCode)
                  : MobileScanner(
                      onDetect: (BarcodeCapture capture) {
                        for (final barcode in capture.barcodes) {
                          final raw = barcode.rawValue;
                          if (raw != null && raw.isNotEmpty) {
                            _handleRawCode(raw);
                            break;
                          }
                        }
                      },
                      errorBuilder: (BuildContext context, MobileScannerException error, Widget? child) {
                        return Container(
                          color: Colors.black87,
                          alignment: Alignment.center,
                          padding: const EdgeInsets.all(16),
                          child: const Text(
                            'Camera unavailable or permission denied. Use manual asset tag lookup below.',
                            style: TextStyle(color: Colors.white),
                            textAlign: TextAlign.center,
                          ),
                        );
                      },
                    ),
            ),
          ),
          const SizedBox(height: 16),
          if (_isLookingUp) const LinearProgressIndicator(),
          if (_errorMessage != null)
            Container(
              margin: const EdgeInsets.only(bottom: 12),
              padding: const EdgeInsets.all(12),
              decoration: BoxDecoration(
                color: Colors.red.shade50,
                borderRadius: BorderRadius.circular(10),
                border: Border.all(color: Colors.red.shade200),
              ),
              child: Text(_errorMessage!, style: TextStyle(color: Colors.red.shade800)),
            ),
          const Text(
            'Manual Asset Tag Lookup',
            style: TextStyle(fontWeight: FontWeight.w600),
          ),
          const SizedBox(height: 8),
          Row(
            children: <Widget>[
              Expanded(
                child: TextField(
                  controller: _manualTagController,
                  decoration: const InputDecoration(
                    hintText: 'e.g. PUMP-HVAC-001',
                    prefixIcon: Icon(Icons.qr_code_2_rounded),
                  ),
                  onSubmitted: _handleRawCode,
                ),
              ),
              const SizedBox(width: 8),
              ElevatedButton(
                onPressed: _isLookingUp ? null : () => _handleRawCode(_manualTagController.text),
                style: ElevatedButton.styleFrom(
                  backgroundColor: AppTheme.brandPrimary,
                  foregroundColor: Colors.white,
                ),
                child: const Text('Lookup'),
              ),
            ],
          ),
        ],
      ),
    );
  }
}
