import 'dart:typed_data';
import 'package:flutter/material.dart';
import 'package:image_picker/image_picker.dart';
import 'attachment_models.dart';
import 'attachment_repository.dart';

typedef CapturePhotoCallback = Future<Uint8List?> Function(AttachmentKind kind);

class PhotoEvidenceSection extends StatefulWidget {
  const PhotoEvidenceSection({
    super.key,
    required this.tenantId,
    required this.workOrderId,
    required this.expectedVersion,
    required this.attachmentRepository,
    this.userId,
    this.onCapturePhoto,
    this.onEvidenceUpdated,
  });

  final String tenantId;
  final String workOrderId;
  final int expectedVersion;
  final AttachmentRepository attachmentRepository;
  final String? userId;
  final CapturePhotoCallback? onCapturePhoto;
  final VoidCallback? onEvidenceUpdated;

  @override
  State<PhotoEvidenceSection> createState() => _PhotoEvidenceSectionState();
}

class _PhotoEvidenceSectionState extends State<PhotoEvidenceSection> {
  final ImagePicker _picker = ImagePicker();
  List<WorkOrderAttachmentItem> _attachments = const <WorkOrderAttachmentItem>[];
  bool _isBusy = false;
  String? _statusMessage;

  @override
  void initState() {
    super.initState();
    Future<void>.microtask(_load);
  }

  Future<void> _load() async {
    try {
      final list = await widget.attachmentRepository.listAttachments(
        tenantId: widget.tenantId,
        workOrderId: widget.workOrderId,
      );
      if (mounted) {
        setState(() => _attachments = list);
      }
    } catch (_) {
      // Offline or uncached: keep current view cleanly without blocking execution.
    }
  }

  Future<void> _capture(AttachmentKind kind) async {
    setState(() {
      _isBusy = true;
      _statusMessage = null;
    });
    try {
      Uint8List? bytes;
      if (widget.onCapturePhoto != null) {
        bytes = await widget.onCapturePhoto!(kind);
      } else {
        final XFile? file = await _picker.pickImage(
          source: ImageSource.camera,
          imageQuality: 85,
          maxWidth: 1920,
        );
        if (file != null) {
          bytes = await file.readAsBytes();
        }
      }

      if (bytes == null) {
        if (mounted) setState(() => _isBusy = false);
        return;
      }

      final fileName = '${kind.apiValue.toLowerCase()}-${DateTime.now().millisecondsSinceEpoch}.jpg';
      try {
        await widget.attachmentRepository.uploadAttachmentBytes(
          tenantId: widget.tenantId,
          workOrderId: widget.workOrderId,
          kind: kind,
          fileName: fileName,
          contentType: 'image/jpeg',
          rawBytes: bytes,
        );
        await _load();
        widget.onEvidenceUpdated?.call();
        if (mounted) {
          setState(() => _statusMessage = '${kind.apiValue} uploaded and verified.');
        }
      } catch (_) {
        final uid = widget.userId;
        if (uid != null && uid.isNotEmpty) {
          await widget.attachmentRepository.enqueueOfflineAttachment(
            userId: uid,
            tenantId: widget.tenantId,
            workOrderId: widget.workOrderId,
            expectedVersion: widget.expectedVersion,
            kind: kind,
            fileName: fileName,
            contentType: 'image/jpeg',
            rawBytes: bytes,
          );
          if (mounted) {
            setState(() => _statusMessage = '${kind.apiValue} saved offline and queued for sync.');
          }
        } else {
          if (mounted) {
            setState(() => _statusMessage = 'Upload failed. Please retry when online.');
          }
        }
      }
    } finally {
      if (mounted) setState(() => _isBusy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final beforeCount = _attachments.where((a) => a.kind == 'BeforePhoto' && a.status == 'Available').length;
    final afterCount = _attachments.where((a) => a.kind == 'AfterPhoto' && a.status == 'Available').length;

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(14),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: <Widget>[
            const Text('Photo Evidence', style: TextStyle(fontWeight: FontWeight.bold, fontSize: 15)),
            const SizedBox(height: 6),
            Text(
              'Before photos: $beforeCount • After photos: $afterCount',
              style: TextStyle(fontSize: 13, color: Colors.grey.shade700),
            ),
            const SizedBox(height: 10),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: <Widget>[
                OutlinedButton.icon(
                  onPressed: _isBusy ? null : () => _capture(AttachmentKind.beforePhoto),
                  icon: const Icon(Icons.photo_camera_outlined, size: 18),
                  label: const Text('Capture Before'),
                ),
                OutlinedButton.icon(
                  onPressed: _isBusy ? null : () => _capture(AttachmentKind.afterPhoto),
                  icon: const Icon(Icons.camera_alt_rounded, size: 18),
                  label: const Text('Capture After'),
                ),
              ],
            ),
            if (_statusMessage != null) ...<Widget>[
              const SizedBox(height: 8),
              Text(_statusMessage!, style: const TextStyle(fontSize: 12, fontWeight: FontWeight.w500)),
            ],
          ],
        ),
      ),
    );
  }
}
