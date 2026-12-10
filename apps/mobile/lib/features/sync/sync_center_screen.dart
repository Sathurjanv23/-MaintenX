import 'package:flutter/material.dart';
import '../../shared/widgets/empty_state_view.dart';
import '../../shared/widgets/status_badge.dart';
import '../auth/auth_controller.dart';
import 'outbox_models.dart';
import 'sync_engine.dart';

class SyncCenterScreen extends StatefulWidget {
  const SyncCenterScreen({
    super.key,
    required this.authController,
    required this.syncEngine,
  });

  final AuthController authController;
  final SyncEngine syncEngine;

  @override
  State<SyncCenterScreen> createState() => _SyncCenterScreenState();
}

class _SyncCenterScreenState extends State<SyncCenterScreen> {
  String? _actionError;

  @override
  void initState() {
    super.initState();
    Future<void>.microtask(_refresh);
  }

  Future<void> _refresh() async {
    final userId = widget.authController.session?.email;
    final ws = widget.authController.selectedWorkspace;
    if (userId == null || ws == null) return;
    await widget.syncEngine.refreshState(userId: userId, tenantId: ws.tenantId);
  }

  Future<void> _syncNow() async {
    final userId = widget.authController.session?.email;
    final ws = widget.authController.selectedWorkspace;
    if (userId == null || ws == null) return;
    setState(() => _actionError = null);
    await widget.syncEngine.syncNow(userId: userId, tenantId: ws.tenantId);
  }

  Future<void> _rebaseConflict(String operationId) async {
    final userId = widget.authController.session?.email;
    final ws = widget.authController.selectedWorkspace;
    if (userId == null || ws == null) return;
    setState(() => _actionError = null);
    try {
      await widget.syncEngine.rebaseConflictToServerVersion(
        operationId: operationId,
        userId: userId,
        tenantId: ws.tenantId,
      );
    } catch (e) {
      if (mounted) {
        setState(() => _actionError = 'Unable to refresh server state: $e');
      }
    }
  }

  Future<void> _discard(String operationId) async {
    final userId = widget.authController.session?.email;
    final ws = widget.authController.selectedWorkspace;
    if (userId == null || ws == null) return;
    setState(() => _actionError = null);
    await widget.syncEngine.discardOperation(
      operationId: operationId,
      userId: userId,
      tenantId: ws.tenantId,
    );
  }

  Color _stateColor(OutboxOperationState state) {
    switch (state) {
      case OutboxOperationState.pending:
        return const Color(0xFF0284C7);
      case OutboxOperationState.sending:
        return const Color(0xFF7C3AED);
      case OutboxOperationState.retryScheduled:
        return const Color(0xFFD97706);
      case OutboxOperationState.conflict:
      case OutboxOperationState.rejected:
        return const Color(0xFFDC2626);
      case OutboxOperationState.acknowledged:
        return const Color(0xFF16A34A);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: const Text('Sync Center'),
        actions: <Widget>[
          IconButton(
            tooltip: 'Refresh Queue',
            icon: const Icon(Icons.refresh_rounded),
            onPressed: _refresh,
          ),
        ],
      ),
      body: ListenableBuilder(
        listenable: widget.syncEngine,
        builder: (BuildContext context, _) {
          final engine = widget.syncEngine;
          final ops = engine.operations;
          return Column(
            children: <Widget>[
              Container(
                width: double.infinity,
                padding: const EdgeInsets.all(16),
                color: Colors.grey.shade50,
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: <Widget>[
                    Row(
                      children: <Widget>[
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: <Widget>[
                              Text(
                                'Pending: ${engine.pendingCount} • Conflicts: ${engine.conflictCount}',
                                style: const TextStyle(fontWeight: FontWeight.w600, fontSize: 15),
                              ),
                              const SizedBox(height: 4),
                              Text(
                                engine.lastSyncedAtUtc != null
                                    ? 'Last sync: ${engine.lastSyncedAtUtc!.toIso8601String()}'
                                    : 'Not yet synchronized in this session',
                                style: TextStyle(fontSize: 12, color: Colors.grey.shade600),
                              ),
                            ],
                          ),
                        ),
                        ElevatedButton.icon(
                          onPressed: engine.isSyncing ? null : _syncNow,
                          icon: engine.isSyncing
                              ? const SizedBox(
                                  width: 16,
                                  height: 16,
                                  child: CircularProgressIndicator(strokeWidth: 2),
                                )
                              : const Icon(Icons.sync_rounded),
                          label: Text(engine.isSyncing ? 'Syncing...' : 'Sync Now'),
                        ),
                      ],
                    ),
                    if (_actionError ?? engine.lastError case final err?) ...<Widget>[
                      const SizedBox(height: 8),
                      Text(err, style: TextStyle(color: Colors.red.shade700, fontSize: 13)),
                    ],
                  ],
                ),
              ),
              const Divider(height: 1),
              Expanded(
                child: ops.isEmpty
                    ? EmptyStateView(
                        icon: Icons.cloud_done_outlined,
                        title: 'All Caught Up',
                        message: 'No queued offline operations in this workspace.',
                        actionLabel: 'Sync Now',
                        onAction: _syncNow,
                      )
                    : ListView.separated(
                        padding: const EdgeInsets.all(16),
                        itemCount: ops.length,
                        separatorBuilder: (_, __) => const SizedBox(height: 10),
                        itemBuilder: (BuildContext context, int index) {
                          final op = ops[index];
                          return Card(
                            child: Padding(
                              padding: const EdgeInsets.all(14),
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: <Widget>[
                                  Row(
                                    children: <Widget>[
                                      Expanded(
                                        child: Text(
                                          op.operationType.name,
                                          style: const TextStyle(fontWeight: FontWeight.w600, fontSize: 15),
                                        ),
                                      ),
                                      StatusBadge(
                                        label: op.state.name,
                                        color: _stateColor(op.state),
                                      ),
                                    ],
                                  ),
                                  const SizedBox(height: 6),
                                  Text(
                                    'Work Order: ${op.workOrderId} • Expected v${op.expectedResourceVersion} • Retries: ${op.retryCount}',
                                    style: TextStyle(fontSize: 12, color: Colors.grey.shade600),
                                  ),
                                  if (op.lastError != null && op.lastError!.isNotEmpty) ...<Widget>[
                                    const SizedBox(height: 6),
                                    Text(
                                      op.lastError!,
                                      style: TextStyle(fontSize: 13, color: Colors.red.shade700),
                                    ),
                                  ],
                                  if (op.state == OutboxOperationState.conflict) ...<Widget>[
                                    const SizedBox(height: 10),
                                    Wrap(
                                      spacing: 8,
                                      runSpacing: 8,
                                      children: <Widget>[
                                        OutlinedButton.icon(
                                          onPressed: () => _rebaseConflict(op.id),
                                          icon: const Icon(Icons.update_rounded, size: 18),
                                          label: const Text('Refresh & Rebase'),
                                        ),
                                        TextButton.icon(
                                          onPressed: () => _discard(op.id),
                                          icon: Icon(Icons.delete_outline, size: 18, color: Colors.red.shade700),
                                          label: Text(
                                            'Discard Local Change',
                                            style: TextStyle(color: Colors.red.shade700),
                                          ),
                                        ),
                                      ],
                                    ),
                                  ],
                                ],
                              ),
                            ),
                          );
                        },
                      ),
              ),
            ],
          );
        },
      ),
    );
  }
}
