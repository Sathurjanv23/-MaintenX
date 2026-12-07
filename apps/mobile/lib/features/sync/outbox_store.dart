import 'dart:convert';
import 'package:path/path.dart' as p;
import 'package:path_provider/path_provider.dart';
import 'package:sqflite_sqlcipher/sqflite.dart';
import '../../core/storage/secure_token_storage.dart';
import 'outbox_models.dart';

abstract class OutboxStore {
  Future<void> enqueue(OutboxOperation operation);

  Future<List<OutboxOperation>> listForScope({
    required String userId,
    required String tenantId,
  });

  Future<List<OutboxOperation>> listDispatchable({
    required String userId,
    required String tenantId,
    required DateTime nowUtc,
  });

  Future<void> updateOperation(OutboxOperation updated);

  /// Resets any operations left in `sending` state after an unexpected process termination.
  Future<void> recoverInterruptedSending({
    required String userId,
    required String tenantId,
  });

  Future<int> countPending({
    required String userId,
    required String tenantId,
  });

  Future<void> removeOperation(String operationId);
}

class SqliteOutboxStore implements OutboxStore {
  SqliteOutboxStore({required SecureTokenStorage tokenStorage}) : _tokenStorage = tokenStorage;

  static const String _dbFileName = 'maintenx_outbox_encrypted.db';
  final SecureTokenStorage _tokenStorage;
  Database? _db;

  Future<Database> _openDb() async {
    if (_db != null && _db!.isOpen) return _db!;
    final dir = await getApplicationSupportDirectory();
    final dbPath = p.join(dir.path, _dbFileName);
    final key = await _tokenStorage.readOrCreateDatabaseKey();
    _db = await openDatabase(
      dbPath,
      password: key,
      version: 1,
      onCreate: (Database db, int version) async {
        await db.execute('''
          CREATE TABLE IF NOT EXISTS outbox_operations (
            id TEXT PRIMARY KEY,
            idempotency_key TEXT NOT NULL UNIQUE,
            user_id TEXT NOT NULL,
            tenant_id TEXT NOT NULL,
            work_order_id TEXT NOT NULL,
            operation_type TEXT NOT NULL,
            payload_schema_version INTEGER NOT NULL,
            expected_resource_version INTEGER NOT NULL,
            depends_on_json TEXT NOT NULL,
            payload_json TEXT NOT NULL,
            created_at_utc TEXT NOT NULL,
            retry_count INTEGER NOT NULL,
            next_retry_at_utc TEXT,
            state TEXT NOT NULL,
            last_error TEXT
          )
        ''');
        await db.execute(
          'CREATE INDEX IF NOT EXISTS ix_outbox_scope ON outbox_operations (user_id, tenant_id, created_at_utc)',
        );
      },
    );
    return _db!;
  }

  Map<String, Object?> _toRow(OutboxOperation op) => <String, Object?>{
        'id': op.id,
        'idempotency_key': op.idempotencyKey,
        'user_id': op.userId,
        'tenant_id': op.tenantId,
        'work_order_id': op.workOrderId,
        'operation_type': op.operationType.name,
        'payload_schema_version': op.payloadSchemaVersion,
        'expected_resource_version': op.expectedResourceVersion,
        'depends_on_json': jsonEncode(op.dependsOnOperationIds),
        'payload_json': op.payloadJson,
        'created_at_utc': op.createdAtUtc.toUtc().toIso8601String(),
        'retry_count': op.retryCount,
        'next_retry_at_utc': op.nextRetryAtUtc?.toUtc().toIso8601String(),
        'state': op.state.name,
        'last_error': op.lastError,
      };

  OutboxOperation _fromRow(Map<String, Object?> row) {
    final deps = (jsonDecode(row['depends_on_json']! as String) as List<dynamic>)
        .map((e) => e.toString())
        .toList(growable: false);
    return OutboxOperation(
      id: row['id']! as String,
      idempotencyKey: row['idempotency_key']! as String,
      userId: row['user_id']! as String,
      tenantId: row['tenant_id']! as String,
      workOrderId: row['work_order_id']! as String,
      operationType: OutboxOperationType.values.byName(row['operation_type']! as String),
      payloadSchemaVersion: (row['payload_schema_version']! as num).toInt(),
      expectedResourceVersion: (row['expected_resource_version']! as num).toInt(),
      dependsOnOperationIds: deps,
      payloadJson: row['payload_json']! as String,
      createdAtUtc: DateTime.parse(row['created_at_utc']! as String).toUtc(),
      retryCount: (row['retry_count']! as num).toInt(),
      nextRetryAtUtc: row['next_retry_at_utc'] != null
          ? DateTime.parse(row['next_retry_at_utc']! as String).toUtc()
          : null,
      state: OutboxOperationState.values.byName(row['state']! as String),
      lastError: row['last_error'] as String?,
    );
  }

  @override
  Future<void> enqueue(OutboxOperation operation) async {
    final db = await _openDb();
    await db.insert('outbox_operations', _toRow(operation), conflictAlgorithm: ConflictAlgorithm.abort);
  }

  @override
  Future<List<OutboxOperation>> listForScope({
    required String userId,
    required String tenantId,
  }) async {
    final db = await _openDb();
    final rows = await db.query(
      'outbox_operations',
      where: 'user_id = ? AND tenant_id = ?',
      whereArgs: <Object?>[userId, tenantId],
      orderBy: 'created_at_utc ASC',
    );
    return rows.map(_fromRow).toList(growable: false);
  }

  @override
  Future<List<OutboxOperation>> listDispatchable({
    required String userId,
    required String tenantId,
    required DateTime nowUtc,
  }) async {
    final all = await listForScope(userId: userId, tenantId: tenantId);
    return filterDispatchable(all, nowUtc);
  }

  @override
  Future<void> updateOperation(OutboxOperation updated) async {
    final db = await _openDb();
    await db.update(
      'outbox_operations',
      _toRow(updated),
      where: 'id = ?',
      whereArgs: <Object?>[updated.id],
    );
  }

  @override
  Future<void> recoverInterruptedSending({
    required String userId,
    required String tenantId,
  }) async {
    final db = await _openDb();
    await db.update(
      'outbox_operations',
      <String, Object?>{'state': OutboxOperationState.pending.name},
      where: 'user_id = ? AND tenant_id = ? AND state = ?',
      whereArgs: <Object?>[userId, tenantId, OutboxOperationState.sending.name],
    );
  }

  @override
  Future<int> countPending({
    required String userId,
    required String tenantId,
  }) async {
    final all = await listForScope(userId: userId, tenantId: tenantId);
    return all.where((op) => op.isPendingForSync).length;
  }

  @override
  Future<void> removeOperation(String operationId) async {
    final db = await _openDb();
    await db.delete('outbox_operations', where: 'id = ?', whereArgs: <Object?>[operationId]);
  }
}

List<OutboxOperation> filterDispatchable(List<OutboxOperation> all, DateTime nowUtc) {
  final byId = <String, OutboxOperation>{for (final op in all) op.id: op};
  return all.where((OutboxOperation op) {
    final due = op.state == OutboxOperationState.pending ||
        (op.state == OutboxOperationState.retryScheduled &&
            (op.nextRetryAtUtc == null || !nowUtc.isBefore(op.nextRetryAtUtc!)));
    if (!due) return false;
    for (final depId in op.dependsOnOperationIds) {
      final dep = byId[depId];
      if (dep != null && dep.state != OutboxOperationState.acknowledged) {
        return false;
      }
    }
    return true;
  }).toList(growable: false);
}

class MemoryOutboxStore implements OutboxStore {
  final List<OutboxOperation> _ops = <OutboxOperation>[];

  @override
  Future<void> enqueue(OutboxOperation operation) async {
    if (_ops.any((o) => o.idempotencyKey == operation.idempotencyKey)) {
      throw StateError('Duplicate idempotencyKey: ${operation.idempotencyKey}');
    }
    _ops.add(operation);
  }

  @override
  Future<List<OutboxOperation>> listForScope({
    required String userId,
    required String tenantId,
  }) async {
    final filtered = _ops
        .where((o) => o.userId == userId && o.tenantId == tenantId)
        .toList(growable: false)
      ..sort((a, b) => a.createdAtUtc.compareTo(b.createdAtUtc));
    return filtered;
  }

  @override
  Future<List<OutboxOperation>> listDispatchable({
    required String userId,
    required String tenantId,
    required DateTime nowUtc,
  }) async {
    final all = await listForScope(userId: userId, tenantId: tenantId);
    return filterDispatchable(all, nowUtc);
  }

  @override
  Future<void> updateOperation(OutboxOperation updated) async {
    final idx = _ops.indexWhere((o) => o.id == updated.id);
    if (idx >= 0) {
      _ops[idx] = updated;
    }
  }

  @override
  Future<void> recoverInterruptedSending({
    required String userId,
    required String tenantId,
  }) async {
    for (int i = 0; i < _ops.length; i++) {
      final op = _ops[i];
      if (op.userId == userId && op.tenantId == tenantId && op.state == OutboxOperationState.sending) {
        _ops[i] = op.copyWith(state: OutboxOperationState.pending);
      }
    }
  }

  @override
  Future<int> countPending({
    required String userId,
    required String tenantId,
  }) async {
    final all = await listForScope(userId: userId, tenantId: tenantId);
    return all.where((o) => o.isPendingForSync).length;
  }

  @override
  Future<void> removeOperation(String operationId) async {
    _ops.removeWhere((o) => o.id == operationId);
  }
}
