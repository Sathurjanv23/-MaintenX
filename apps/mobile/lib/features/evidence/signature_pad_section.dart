import 'dart:convert';
import 'dart:typed_data';
import 'package:flutter/material.dart';
import 'package:signature/signature.dart';
import '../../core/network/api_client.dart';
import '../sync/outbox_models.dart';
import '../sync/outbox_store.dart';
import 'attachment_models.dart';
import 'attachment_repository.dart';

typedef ExportSignatureBytes = Future<Uint8List?> Function();

class SignaturePadSection extends StatefulWidget {
  const SignaturePadSection({
    super.key,
    required this.tenantId,
    required this.workOrderId,
    required this.expectedVersion,
    required this.apiClient,
    required this.attachmentRepository,
    this.outboxStore,
    this.userId,
    this.onExportSignaturePng,
    this.onSignedOff,
  });

  final String tenantId;
  final String workOrderId;
  final int expectedVersion;
  final MaintenXApiClient apiClient;
  final AttachmentRepository attachmentRepository;
  final OutboxStore? outboxStore;
  final String? userId;
  final ExportSignatureBytes? onExportSignaturePng;
  final VoidCallback? onSignedOff;

  @override
  State<SignaturePadSection> createState() => _SignaturePadSectionState();
}

class _SignaturePadSectionState extends State<SignaturePadSection> {
  final SignatureController _signatureController = SignatureController(
    penStrokeWidth: 2.5,
    penColor: Colors.black87,
    exportBackgroundColor: Colors.white,
  );
  final TextEditingController _nameController = TextEditingController();
  final TextEditingController _roleController = TextEditingController(text: 'Site Contact');

  bool _isSubmitting = false;
  bool _isSignedOff = false;
  String? _statusMessage;

  @override
  void initState() {
    super.initState();
    Future<void>.microtask(_loadExistingSignOff);
  }

  @override
  void dispose() {
    _signatureController.dispose();
    _nameController.dispose();
    _roleController.dispose();
    super.dispose();
  }

  Future<void> _loadExistingSignOff() async {
    try {
      final res = await widget.apiClient.authorizedRequest(
        'GET',
        '/api/v1/work-orders/${widget.workOrderId}/sign-off',
        tenantId: widget.tenantId,
      );
      final decoded = jsonDecode(res.body) as Map<String, dynamic>;
      final name = (decoded['signatoryName'] as String?) ?? '';
      if (mounted && name.isNotEmpty) {
        setState(() {
          _isSignedOff = true;
          _statusMessage = 'Signed off by $name (immutable record).';
        });
      }
    } catch (_) {
      // Not yet signed off or offline.
    }
  }

  Future<void> _submit() async {
    final name = _nameController.text.trim();
    if (name.isEmpty) {
      setState(() => _statusMessage = 'Signatory name is required.');
      return;
    }

    setState(() {
      _isSubmitting = true;
      _statusMessage = null;
    });

    try {
      final pngBytes = widget.onExportSignaturePng != null
          ? await widget.onExportSignaturePng!()
          : await _signatureController.toPngBytes();

      if (pngBytes == null || pngBytes.isEmpty) {
        setState(() {
          _isSubmitting = false;
          _statusMessage = 'Please capture a signature before confirming.';
        });
        return;
      }

      final shaHex = AttachmentRepository.computeSha256Hex(pngBytes);
      final capturedAt = DateTime.now().toUtc();

      try {
        final uploaded = await widget.attachmentRepository.uploadAttachmentBytes(
          tenantId: widget.tenantId,
          workOrderId: widget.workOrderId,
          kind: AttachmentKind.customerSignature,
          fileName: 'signature-${capturedAt.millisecondsSinceEpoch}.png',
          contentType: 'image/png',
          rawBytes: pngBytes,
        );
        await widget.apiClient.authorizedRequest(
          'POST',
          '/api/v1/work-orders/${widget.workOrderId}/sign-off',
          tenantId: widget.tenantId,
          body: <String, dynamic>{
            'signatoryName': name,
            'signatoryRole': _roleController.text.trim().isEmpty ? 'Site Contact' : _roleController.text.trim(),
            'acknowledgementStatement': 'Customer acknowledges maintenance work was performed.',
            'signatureAttachmentId': uploaded.id,
            'signatureSha256': shaHex,
            'capturedAtUtc': capturedAt.toIso8601String(),
          },
        );
        widget.onSignedOff?.call();
        if (mounted) {
          setState(() {
            _isSignedOff = true;
            _statusMessage = 'Signed off by $name and recorded.';
          });
        }
      } catch (_) {
        final store = widget.outboxStore;
        final uid = widget.userId;
        if (store != null && uid != null && uid.isNotEmpty) {
          final attOp = await widget.attachmentRepository.enqueueOfflineAttachment(
            userId: uid,
            tenantId: widget.tenantId,
            workOrderId: widget.workOrderId,
            expectedVersion: widget.expectedVersion,
            kind: AttachmentKind.customerSignature,
            fileName: 'signature-${capturedAt.millisecondsSinceEpoch}.png',
            contentType: 'image/png',
            rawBytes: pngBytes,
          );
          final signOffId = 'so-${capturedAt.microsecondsSinceEpoch}';
          await store.enqueue(
            OutboxOperation(
              id: signOffId,
              idempotencyKey: 'idem-$signOffId',
              userId: uid,
              tenantId: widget.tenantId,
              workOrderId: widget.workOrderId,
              operationType: OutboxOperationType.submitSignOff,
              payloadSchemaVersion: 1,
              expectedResourceVersion: widget.expectedVersion,
              dependsOnOperationIds: <String>[attOp.id],
              payloadJson: jsonEncode(<String, dynamic>{
                'signatoryName': name,
                'signatoryRole': _roleController.text.trim().isEmpty ? 'Site Contact' : _roleController.text.trim(),
                'acknowledgementStatement': 'Customer acknowledges maintenance work was performed.',
                'signatureSha256': shaHex,
                'capturedAtUtc': capturedAt.toIso8601String(),
              }),
              createdAtUtc: capturedAt,
            ),
          );
          if (mounted) {
            setState(() {
              _isSignedOff = true;
              _statusMessage = 'Sign-off saved offline and queued for sync.';
            });
          }
        } else if (mounted) {
          setState(() => _statusMessage = 'Unable to record sign-off. Please retry.');
        }
      }
    } finally {
      if (mounted) setState(() => _isSubmitting = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(14),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: <Widget>[
            const Text('Customer Sign-Off', style: TextStyle(fontWeight: FontWeight.bold, fontSize: 15)),
            const SizedBox(height: 4),
            Text(
              'Captures customer acknowledgement and signature image (not a legally qualified digital signature).',
              style: TextStyle(fontSize: 12, color: Colors.grey.shade600),
            ),
            const SizedBox(height: 10),
            if (!_isSignedOff) ...<Widget>[
              TextField(
                controller: _nameController,
                decoration: const InputDecoration(labelText: 'Signatory Full Name'),
              ),
              const SizedBox(height: 8),
              TextField(
                controller: _roleController,
                decoration: const InputDecoration(labelText: 'Signatory Role'),
              ),
              const SizedBox(height: 10),
              Container(
                height: 140,
                decoration: BoxDecoration(
                  border: Border.all(color: Colors.grey.shade400),
                  borderRadius: BorderRadius.circular(8),
                ),
                child: ClipRRect(
                  borderRadius: BorderRadius.circular(8),
                  child: Signature(
                    controller: _signatureController,
                    backgroundColor: Colors.white,
                  ),
                ),
              ),
              const SizedBox(height: 10),
              Row(
                children: <Widget>[
                  TextButton(
                    onPressed: _isSubmitting ? null : () => _signatureController.clear(),
                    child: const Text('Clear'),
                  ),
                  const Spacer(),
                  ElevatedButton.icon(
                    onPressed: _isSubmitting ? null : _submit,
                    icon: const Icon(Icons.draw_rounded, size: 18),
                    label: Text(_isSubmitting ? 'Recording...' : 'Confirm Sign-Off'),
                  ),
                ],
              ),
            ],
            if (_statusMessage != null) ...<Widget>[
              const SizedBox(height: 8),
              Text(_statusMessage!, style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w500)),
            ],
          ],
        ),
      ),
    );
  }
}
