import 'package:flutter/material.dart';
import '../../core/theme/app_theme.dart';
import '../../shared/widgets/status_badge.dart';
import 'work_order_models.dart';
import 'work_order_repository.dart';

class WorkOrderDetailScreen extends StatefulWidget {
  const WorkOrderDetailScreen({
    super.key,
    required this.tenantId,
    required this.workOrderId,
    required this.workOrderRepository,
    this.initialWorkOrder,
  });

  final String tenantId;
  final String workOrderId;
  final WorkOrderRepository workOrderRepository;
  final MobileWorkOrder? initialWorkOrder;

  @override
  State<WorkOrderDetailScreen> createState() => _WorkOrderDetailScreenState();
}

class _WorkOrderDetailScreenState extends State<WorkOrderDetailScreen> {
  MobileWorkOrder? _workOrder;
  WorkOrderChecklist? _checklist;
  WorkOrderSafetyStatus? _safetyStatus;
  bool _isLoading = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    _workOrder = widget.initialWorkOrder;
    Future<void>.microtask(_loadDetails);
  }

  Future<void> _loadDetails() async {
    setState(() {
      _isLoading = true;
      _error = null;
    });
    try {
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

  @override
  Widget build(BuildContext context) {
    final wo = _workOrder;

    return Scaffold(
      appBar: AppBar(
        title: Text(wo?.referenceNumber ?? 'Work Order'),
        actions: <Widget>[
          IconButton(
            icon: const Icon(Icons.refresh_rounded),
            onPressed: _loadDetails,
          ),
        ],
      ),
      body: wo == null
          ? const Center(child: CircularProgressIndicator())
          : ListView(
              padding: const EdgeInsets.all(16),
              children: <Widget>[
                if (_isLoading) const LinearProgressIndicator(),
                if (_error != null)
                  Padding(
                    padding: const EdgeInsets.only(bottom: 12),
                    child: Text(_error!, style: TextStyle(color: Colors.red.shade700)),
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
                          const SizedBox(height: 6),
                          Text(
                            _safetyStatus!.currentUserAcknowledged
                                ? 'Safety Acknowledged'
                                : 'Acknowledgement Required Before Starting Work',
                            style: TextStyle(
                              fontWeight: FontWeight.w600,
                              color: _safetyStatus!.currentUserAcknowledged
                                  ? Colors.green.shade800
                                  : Colors.orange.shade900,
                            ),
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
                          Text(
                            'Checklist: ${_checklist!.checklistName ?? 'Maintenance Checklist'}',
                            style: const TextStyle(fontWeight: FontWeight.bold),
                          ),
                          const SizedBox(height: 8),
                          ..._checklist!.items.map(
                            (item) => Padding(
                              padding: const EdgeInsets.symmetric(vertical: 4),
                              child: Row(
                                children: <Widget>[
                                  Icon(
                                    item.isCompleted
                                        ? Icons.check_box_rounded
                                        : Icons.check_box_outline_blank_rounded,
                                    size: 20,
                                    color: item.isCompleted ? Colors.green : Colors.grey,
                                  ),
                                  const SizedBox(width: 8),
                                  Expanded(
                                    child: Text(
                                      '${item.title}${item.isRequired ? ' (Required)' : ''}',
                                    ),
                                  ),
                                ],
                              ),
                            ),
                          ),
                        ],
                      ),
                    ),
                  ),
                ],
              ],
            ),
    );
  }
}
