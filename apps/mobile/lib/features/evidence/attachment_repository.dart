import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';
import 'package:crypto/crypto.dart';
import 'package:path/path.dart' as p;
import 'package:path_provider/path_provider.dart';
import '../../core/network/api_client.dart';
import '../sync/outbox_models.dart';
import '../sync/outbox_store.dart';
import 'attachment_models.dart';

typedef DirectoryProvider = Future<Directory> Function();

class AttachmentRepository {
  AttachmentRepository({
    required MaintenXApiClient apiClient,
    OutboxStore? outboxStore,
    DateTime Function()? clockUtc,
    DirectoryProvider? privateDirectoryProvider,
  })  : _apiClient = apiClient,
        _outboxStore = outboxStore,
        _clockUtc = clockUtc ?? (() => DateTime.now().toUtc()),
        _privateDirectoryProvider = privateDirectoryProvider ?? getApplicationSupportDirectory;

  final MaintenXApiClient _apiClient;
  final OutboxStore? _outboxStore;
  final DateTime Function() _clockUtc;
  final DirectoryProvider _privateDirectoryProvider;

  MaintenXApiClient get apiClient => _apiClient;

  /// Strips JPEG APP1 (EXIF/XMP) and APP2..APP15 metadata segments while preserving
  /// image frames, quantization tables, Huffman tables, and entropy-coded scan data.
  static Uint8List stripJpegExif(Uint8List bytes) {
    if (bytes.length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) {
      return bytes;
    }

    final out = BytesBuilder(copy: false);
    out.add(<int>[0xFF, 0xD8]);
    int i = 2;
    while (i + 1 < bytes.length) {
      if (bytes[i] != 0xFF) {
        out.add(bytes.sublist(i));
        break;
      }
      final marker = bytes[i + 1];
      // Start of Scan (0xDA) or EOI (0xD9): copy remainder verbatim.
      if (marker == 0xDA || marker == 0xD9) {
        out.add(bytes.sublist(i));
        break;
      }
      // Standalone markers without length (RST0..RST7 or TEM/padding)
      if ((marker >= 0xD0 && marker <= 0xD7) || marker == 0x00 || marker == 0xFF) {
        out.add(<int>[0xFF, marker]);
        i += 2;
        continue;
      }
      if (i + 3 >= bytes.length) {
        out.add(bytes.sublist(i));
        break;
      }
      final segLen = (bytes[i + 2] << 8) | bytes[i + 3];
      if (segLen < 2 || i + 2 + segLen > bytes.length) {
        out.add(bytes.sublist(i));
        break;
      }
      // Strip APP1..APP15 (0xE1..0xEF); keep APP0 (JFIF 0xE0) and all frame/scan markers.
      if (marker >= 0xE1 && marker <= 0xEF) {
        i += 2 + segLen;
        continue;
      }
      out.add(bytes.sublist(i, i + 2 + segLen));
      i += 2 + segLen;
    }
    return out.toBytes();
  }

  static String computeSha256Hex(List<int> bytes) =>
      sha256.convert(bytes).toString().toUpperCase();

  Future<List<WorkOrderAttachmentItem>> listAttachments({
    required String tenantId,
    required String workOrderId,
  }) async {
    final res = await _apiClient.authorizedRequest(
      'GET',
      '/api/v1/work-orders/$workOrderId/attachments',
      tenantId: tenantId,
    );
    final decoded = jsonDecode(res.body) as List<dynamic>;
    return decoded
        .whereType<Map<String, dynamic>>()
        .map(WorkOrderAttachmentItem.fromJson)
        .toList(growable: false);
  }

  Future<WorkOrderAttachmentItem> uploadAttachmentBytes({
    required String tenantId,
    required String workOrderId,
    required AttachmentKind kind,
    required String fileName,
    required String contentType,
    required Uint8List rawBytes,
  }) async {
    final sanitizedBytes = contentType == 'image/jpeg' ? stripJpegExif(rawBytes) : rawBytes;
    final shaHex = computeSha256Hex(sanitizedBytes);

    final initRes = await _apiClient.authorizedRequest(
      'POST',
      '/api/v1/work-orders/$workOrderId/attachments/initiate',
      tenantId: tenantId,
      body: <String, dynamic>{
        'kind': kind.apiValue,
        'fileName': fileName,
        'contentType': contentType,
        'declaredSizeBytes': sanitizedBytes.length,
        'declaredSha256': shaHex,
      },
    );
    final initJson = jsonDecode(initRes.body) as Map<String, dynamic>;
    final attachmentId = (initJson['id'] as String?) ?? '';

    await _apiClient.authorizedBinaryPut(
      '/api/v1/work-orders/$workOrderId/attachments/$attachmentId/content',
      tenantId: tenantId,
      contentType: contentType,
      bytes: sanitizedBytes,
    );

    final finRes = await _apiClient.authorizedRequest(
      'POST',
      '/api/v1/work-orders/$workOrderId/attachments/$attachmentId/finalize',
      tenantId: tenantId,
      body: <String, dynamic>{'expectedSha256': shaHex},
    );
    return WorkOrderAttachmentItem.fromJson(jsonDecode(finRes.body) as Map<String, dynamic>);
  }

  Future<OutboxOperation> enqueueOfflineAttachment({
    required String userId,
    required String tenantId,
    required String workOrderId,
    required int expectedVersion,
    required AttachmentKind kind,
    required String fileName,
    required String contentType,
    required Uint8List rawBytes,
  }) async {
    final store = _outboxStore;
    if (store == null) {
      throw StateError('OutboxStore is required to queue offline attachments.');
    }

    final sanitizedBytes = contentType == 'image/jpeg' ? stripJpegExif(rawBytes) : rawBytes;
    final shaHex = computeSha256Hex(sanitizedBytes);
    final now = _clockUtc();
    final opId = 'att-${now.microsecondsSinceEpoch}';
    final supportDir = await _privateDirectoryProvider();
    final evidenceDir = Directory(p.join(supportDir.path, 'evidence', tenantId));
    await evidenceDir.create(recursive: true);
    final ext = contentType == 'image/png' ? 'png' : 'jpg';
    final localFile = File(p.join(evidenceDir.path, '$opId.$ext'));
    await localFile.writeAsBytes(sanitizedBytes, flush: true);

    final op = OutboxOperation(
      id: opId,
      idempotencyKey: 'idem-$opId',
      userId: userId,
      tenantId: tenantId,
      workOrderId: workOrderId,
      operationType: OutboxOperationType.uploadAttachment,
      payloadSchemaVersion: 1,
      expectedResourceVersion: expectedVersion,
      dependsOnOperationIds: const <String>[],
      payloadJson: jsonEncode(<String, dynamic>{
        'localFilePath': localFile.path,
        'kind': kind.apiValue,
        'fileName': fileName,
        'contentType': contentType,
        'sizeBytes': sanitizedBytes.length,
        'sha256': shaHex,
      }),
      createdAtUtc: now,
    );
    await store.enqueue(op);
    return op;
  }
}
