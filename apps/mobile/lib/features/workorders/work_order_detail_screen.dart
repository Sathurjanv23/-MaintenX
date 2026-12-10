import 'dart:convert';
import 'package:flutter/material.dart';
import '../../core/theme/app_theme.dart';
import '../../shared/widgets/status_badge.dart';
import '../auth/auth_models.dart';
import '../evidence/attachment_repository.dart';
import '../evidence/photo_evidence_section.dart';
import '../evidence/signature_pad_section.dart';
import '../sync/outbox_models.dart';
import '../sync/outbox_store.dart';
import 'work_order_models.dart';
import 'work_order_repository.dart';

class WorkOrderDetailScreen extends StatefulWidget {
  const WorkOrderDetailScreen({
    super.key,
    required this.tenantId,
    required this.workOrderId,
    required this.workOrderRepository,
    this.attachmentRepository,
    this.outboxStore,
    this.userId,
    this.initialWorkOrder,
  });

  final String tenantId;
  final String workOrderId;
  final WorkOrderRepository workOrderRepository;
  final AttachmentRepository? attachmentRepository;
  final OutboxStore? outboxStore;
  final String? userId;
  final MobileWorkOrder? initialWorkOrder;

  @override
  State<WorkOrderDetailScreen> createState() => _WorkOrderDetailScreenState();
}

class _WorkOrderDetailScreenState extends State<WorkOrderDetailScreen> {
  final TextEditingController _resolutionController = TextEditingController();
  final TextEditingController _laborMinutesController = TextEditingController(text: '30');
  final TextEditingController _laborCostController = TextEditingController(text: '0');
  final TextEditingController _partsCostController = TextEditingController(text: '0');

  MobileWorkOrder? _workOrder;
  WorkOrderChecklist? _checklist;
  WorkOrderSafetyStatus? _safetyStatus;
  bool _isLoading = false;
  bool _isMutating = false;
  bool _completionPendingSync = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    _workOrder = widget.initialWorkOrder;
    Future<void>.microtask(_loadDetails);
  }

  @override
  void dispose() {
    _resolutionController.dispose();
    _laborMinutesController.dispose();
    _laborCostController.dispose();
    _partsCostController.dispose();
    super.dispose();
  }

  Future<void> _loadDetails() async {
    setState(() {
      _isLoading = true;
      _error = null;
    });
    try {
      await _refreshPendingCompletionState();
      final results = await Future.wait<dynamic>(<Future<dynamic>>[
        widget.workOrderRepository.getWorkOrder(
          tenantId: widget.tenantId,
          workOrderId: widget.workOrderId,
        ),
        widget.workOrderRepository.getChecklist(
          tenantId: widget.tenantId,
          workOrderId: widget.workOrderId,
        ),
        widget.workOrderRepository.getSafetyStatus(
          tenantId: widget.tenantId,
          workOrderId: widget.workOrderId,
        ),
      ]);
      if (!mounted) return;
      setState(() {
        _workOrder = results[0] as MobileWorkOrder;
        _checklist = results[1] as WorkOrderChecklist;
        _safetyStatus = results[2] as WorkOrderSafetyStatus;
        _isLoading = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = e.toString();
        _isLoading = false;
      });
    }
  }

  Future<void> _refreshPendingCompletionState() async {
    final store = widget.outboxStore;
    final uid = widget.userId;
    if (store == null || uid == null || uid.isEmpty) return;
    final ops = await store.listForScope(userId: uid, tenantId: widget.tenantId);
    final pending = ops.any((o) =>
        o.workOrderId == widget.workOrderId &&
        o.operationType == OutboxOperationType.submitResolution &&
        o.isPendingForSync);
    if (mounted) {
      setState(() => _completionPendingSync = pending);
    }
  }

  Future<void> _submitResolutionWithOfflineFallback(MobileWorkOrder wo) async {
    final summary = _resolutionController.text.trim();
    final laborMinutes = int.tryParse(_laborMinutesController.text) ?? 0;
    final laborCost = double.tryParse(_laborCostController.text) ?? 0;
    final partsCost = double.tryParse(_partsCostController.text) ?? 0;

    setState(() {
      _isMutating = true;
      _error = null;
    });
    try {
      await widget.workOrderRepository.submitResolution(
        tenantId: widget.tenantId,
        workOrderId: wo.id,
        resolutionSummary: summary,
        laborMinutes: laborMinutes,
        laborCost: laborCost,
        partsCost: partsCost,
        expectedVersion: wo.version,
      );
      await _loadDetails();
    } on ApiException catch (e) {
      if (mounted) {
        setState(() => _error = e.message);
      }
    } catch (e) {
      final store = widget.outboxStore;
      final uid = widget.userId;
      if (store != null && uid != null && uid.isNotEmpty) {
        final existingOps = await store.listForScope(userId: uid, tenantId: widget.tenantId);
        final priorIds = existingOps
            .where((o) => o.workOrderId == wo.id && o.isPendingForSync)
            .map((o) => o.id)
            .toList(growable: false);
        final now = DateTime.now().toUtc();
        final opId = 'res-${now.microsecondsSinceEpoch}';
        await store.enqueue(
          OutboxOperation(
            id: opId,
            idempotencyKey: 'idem-$opId',
            userId: uid,
            tenantId: widget.tenantId,
            workOrderId: wo.id,
            operationType: OutboxOperationType.submitResolution,
            payloadSchemaVersion: 1,
            expectedResourceVersion: wo.version,
            dependsOnOperationIds: priorIds,
            payloadJson: jsonEncode(<String, dynamic>{
              'expectedVersion': wo.version,
              'resolutionSummary': summary,
              'laborMinutes': laborMinutes,
              'laborCost': laborCost,
              'partsCost': partsCost,
            }),
            createdAtUtc: now,
          ),
        );
        if (mounted) {
          setState(() {
            _completionPendingSync = true;
            _error = null;
          });
        }
      } else if (mounted) {
        setState(() => _error = e.toString());
      }
    } finally {
      if (mounted) {
        setState(() => _isMutating = false);
      }
    }
  }

  Future<void> _runMutation(Future<void> Function() action) async {
    setState(() {
      _isMutating = true;
      _error = null;
    });
    try {
      await action();
      await _loadDetails();
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = e.toString();
      });
    } finally {
      if (mounted) {
        setState(() {
          _isMutating = false;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final wo = _workOrder;

    return Scaffold(
      appBar: AppBar(
        title: Text(wo?.referenceNumber ?? 'Work Order'),
        actions: <Widget>[
          IconButton(
            icon: const Icon(Icons.refresh_rounded),
            onPressed: _isMutating ? null : _loadDetails,
          ),
        ],
      ),
      body: wo == null
          ? const Center(child: CircularProgressIndicator())
          : ListView(
              padding: const EdgeInsets.all(16),
              children: <Widget>[
                if (_isLoading || _isMutating) const LinearProgressIndicator(),
                if (_completionPendingSync)
                  Container(
                    margin: const EdgeInsets.only(bottom: 12),
                    padding: const EdgeInsets.all(12),
                    decoration: BoxDecoration(
                      color: Colors.amber.shade50,
                      borderRadius: BorderRadius.circular(10),
                      border: Border.all(color: Colors.amber.shade300),
                    ),
                    child: const Text(
                      'Completion pending synchronization',
                      style: TextStyle(fontWeight: FontWeight.w600, color: Color(0xFF92400E)),
                    ),
                  ),
                if (_error != null)
                  Container(
                    margin: const EdgeInsets.only(bottom: 12),
                    padding: const EdgeInsets.all(12),
                    decoration: BoxDecoration(
                      color: Colors.red.shade50,
                      borderRadius: BorderRadius.circular(10),
                      border: Border.all(color: Colors.red.shade200),
                    ),
                    child: Text(_error!, style: TextStyle(color: Colors.red.shade800)),
                  ),
                Row(
                  children: <Widget>[
                    StatusBadge(label: wo.status, color: AppTheme.statusColor(wo.status)),
                    const SizedBox(width: 8),
                    StatusBadge(label: wo.priority, color: AppTheme.priorityColor(wo.priority)),
                  ],
                ),
                const SizedBox(height: 12),
                Text(
                  wo.title,
                  style: Theme.of(context).textTheme.titleLarge?.copyWith(fontWeight: FontWeight.bold),
                ),
                const SizedBox(height: 6),
                Text(wo.description),
                const SizedBox(height: 14),
                Card(
                  child: Padding(
                    padding: const EdgeInsets.all(14),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: <Widget>[
                        Text('Site: ${wo.siteCode} - ${wo.siteName}'),
                        if (wo.assetTag != null) Text('Asset: ${wo.assetTag} - ${wo.assetName ?? ''}'),
                        Text('Category: ${wo.category}'),
                        Text('Version: v${wo.version}'),
                      ],
                    ),
                  ),
                ),
                if (_safetyStatus?.requiresAcknowledgement == true) ...<Widget>[
                  const SizedBox(height: 12),
                  Card(
                    color: const Color(0xFFFFFBEB),
                    child: Padding(
                      padding: const EdgeInsets.all(14),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: <Widget>[
                          const Text(
                            'Safety Guidelines',
                            style: TextStyle(fontWeight: FontWeight.bold, color: Color(0xFF92400E)),
                          ),
                          const SizedBox(height: 4),
                          Text(_safetyStatus!.safetyGuidelines ?? ''),
                          const SizedBox(height: 10),
                          if (_safetyStatus!.currentUserAcknowledged)
                            Text(
                              'Safety Acknowledged',
                              style: TextStyle(fontWeight: FontWeight.w600, color: Colors.green.shade800),
                            )
                          else if (wo.status != 'Closed' && wo.status != 'Cancelled')
                            ElevatedButton(
                              onPressed: _isMutating
                                  ? null
                                  : () => _runMutation(() => widget.workOrderRepository.acknowledgeSafety(
                                        tenantId: widget.tenantId,
                                        workOrderId: wo.id,
                                        expectedSafetyHash: _safetyStatus!.safetySnapshotHash,
                                      )),
                              style: ElevatedButton.styleFrom(
                                backgroundColor: const Color(0xFFD97706),
                                foregroundColor: Colors.white,
                              ),
                              child: const Text('Acknowledge Safety Guidelines'),
                            ),
                        ],
                      ),
                    ),
                  ),
                ],
                if (_checklist?.hasChecklist == true) ...<Widget>[
                  const SizedBox(height: 12),
                  Card(
                    child: Padding(
                      padding: const EdgeInsets.all(14),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: <Widget>[
                          Row(
                            mainAxisAlignment: MainAxisAlignment.spaceBetween,
                            children: <Widget>[
                              Text(
                                'Checklist: ${_checklist!.checklistName ?? 'Maintenance Checklist'}',
                                style: const TextStyle(fontWeight: FontWeight.bold),
                              ),
                              Text(
                                _checklist!.allRequiredCompleted ? 'Ready' : 'Required Pending',
                                style: TextStyle(
                                  fontSize: 12,
                                  fontWeight: FontWeight.w600,
                                  color: _checklist!.allRequiredCompleted ? Colors.green : Colors.orange.shade800,
                                ),
                              ),
                            ],
                          ),
                          const SizedBox(height: 8),
                          ..._checklist!.items.map(
                            (item) => CheckboxListTile(
                              contentPadding: EdgeInsets.zero,
                              value: item.isCompleted,
                              title: Text('${item.title}${item.isRequired ? ' (Required)' : ''}'),
                              subtitle: item.instructions != null ? Text(item.instructions!) : null,
                              onChanged: _isMutating ||
                                      wo.status == 'Closed' ||
                                      wo.status == 'Cancelled' ||
                                      wo.status == 'PendingVerification'
                                  ? null
                                  : (bool? nextVal) {
                                      if (nextVal == null) return;
                                      _runMutation(() => widget.workOrderRepository.upsertChecklistItem(
                                            tenantId: widget.tenantId,
                                            workOrderId: wo.id,
                                            checklistItemKey: item.checklistItemKey,
                                            isCompleted: nextVal,
                                            expectedVersion: item.version ?? 0,
                                          ));
                                    },
                            ),
                          ),
                        ],
                      ),
                    ),
                  ),
                ],
                const SizedBox(height: 16),
                if (wo.status == 'Assigned')
                  ElevatedButton.icon(
                    onPressed: _isMutating
                        ? null
                        : () => _runMutation(() => widget.workOrderRepository.startWork(
                              tenantId: widget.tenantId,
                              workOrderId: wo.id,
                              expectedVersion: wo.version,
                            )),
                    icon: const Icon(Icons.play_arrow_rounded),
                    label: const Text('Start Work'),
                    style: ElevatedButton.styleFrom(
                      backgroundColor: AppTheme.brandPrimary,
                      foregroundColor: Colors.white,
                    ),
                  ),
                if (wo.status == 'OnHold')
                  ElevatedButton.icon(
                    onPressed: _isMutating
                        ? null
                        : () => _runMutation(() => widget.workOrderRepository.resumeWork(
                              tenantId: widget.tenantId,
                              workOrderId: wo.id,
                              expectedVersion: wo.version,
                            )),
                    icon: const Icon(Icons.play_circle_outline_rounded),
                    label: const Text('Resume Work'),
                  ),
                if (wo.status == 'InProgress') ...<Widget>[
                  Card(
                    child: Padding(
                      padding: const EdgeInsets.all(14),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: <Widget>[
                          const Text(
                            'Work Completion & Labor',
                            style: TextStyle(fontWeight: FontWeight.bold),
                          ),
                          const SizedBox(height: 10),
                          TextField(
                            controller: _resolutionController,
                            maxLines: 3,
                            decoration: const InputDecoration(
                              labelText: 'Resolution Summary',
                              hintText: 'Describe work completed and parts replaced...',
                            ),
                          ),
                          const SizedBox(height: 10),
                          Row(
                            children: <Widget>[
                              Expanded(
                                child: TextField(
                                  controller: _laborMinutesController,
                                  keyboardType: TextInputType.number,
                                  decoration: const InputDecoration(labelText: 'Labor (min)'),
                                ),
                              ),
                              const SizedBox(width: 8),
                              Expanded(
                                child: TextField(
                                  controller: _laborCostController,
                                  keyboardType: const TextInputType.numberWithOptions(decimal: true),
                                  decoration: const InputDecoration(labelText: 'Labor Cost'),
                                ),
                              ),
                              const SizedBox(width: 8),
                              Expanded(
                                child: TextField(
                                  controller: _partsCostController,
                                  keyboardType: const TextInputType.numberWithOptions(decimal: true),
                                  decoration: const InputDecoration(labelText: 'Parts Cost'),
                                ),
                              ),
                            ],
                          ),
                          const SizedBox(height: 12),
                          ElevatedButton.icon(
                            onPressed: _isMutating
                                ? null
                                : () => _submitResolutionWithOfflineFallback(wo),
                            icon: const Icon(Icons.check_circle_outline_rounded),
                            label: const Text('Submit Resolution'),
                            style: ElevatedButton.styleFrom(
                              backgroundColor: const Color(0xFF16A34A),
                              foregroundColor: Colors.white,
                            ),
                          ),
                        ],
                      ),
                    ),
                  ),
                ],
                if (widget.attachmentRepository != null) ...<Widget>[
                  const SizedBox(height: 12),
                  PhotoEvidenceSection(
                    tenantId: widget.tenantId,
                    workOrderId: wo.id,
                    expectedVersion: wo.version,
                    attachmentRepository: widget.attachmentRepository!,
                    userId: widget.userId,
                  ),
                  const SizedBox(height: 12),
                  SignaturePadSection(
                    tenantId: widget.tenantId,
                    workOrderId: wo.id,
                    expectedVersion: wo.version,
                    apiClient: widget.attachmentRepository!.apiClient,
                    attachmentRepository: widget.attachmentRepository!,
                    outboxStore: widget.outboxStore,
                    userId: widget.userId,
                  ),
                ],
                if (wo.status == 'PendingVerification')
                  const Card(
                    child: Padding(
                      padding: EdgeInsets.all(14),
                      child: Text(
                        'Resolution submitted. Awaiting manager verification and closure.',
                        style: TextStyle(fontWeight: FontWeight.w600),
                      ),
                    ),
                  ),
              ],
            ),
    );
  }
}
