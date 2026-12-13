import 'package:flutter/material.dart';
import '../../core/theme/app_theme.dart';
import '../../shared/widgets/empty_state_view.dart';
import '../../shared/widgets/offline_banner.dart';
import '../../shared/widgets/status_badge.dart';
import '../assets/asset_repository.dart';
import '../assets/asset_scanner_screen.dart';
import '../auth/auth_controller.dart';
import '../auth/auth_models.dart';
import '../evidence/attachment_repository.dart';
import '../notifications/notification_inbox_screen.dart';
import '../notifications/notification_repository.dart';
import '../sync/outbox_store.dart';
import '../sync/sync_center_screen.dart';
import '../sync/sync_engine.dart';
import '../workorders/work_order_detail_screen.dart';
import '../workorders/work_order_models.dart';
import '../workorders/work_order_repository.dart';

class TechnicianDashboardScreen extends StatefulWidget {
  const TechnicianDashboardScreen({
    super.key,
    required this.authController,
    required this.workOrderRepository,
    this.assetRepository,
    this.attachmentRepository,
    this.outboxStore,
    this.syncEngine,
    this.notificationRepository,
  });

  final AuthController authController;
  final WorkOrderRepository workOrderRepository;
  final AssetRepository? assetRepository;
  final AttachmentRepository? attachmentRepository;
  final OutboxStore? outboxStore;
  final SyncEngine? syncEngine;
  final NotificationRepository? notificationRepository;

  @override
  State<TechnicianDashboardScreen> createState() => _TechnicianDashboardScreenState();
}

class _TechnicianDashboardScreenState extends State<TechnicianDashboardScreen> {
  final TextEditingController _searchController = TextEditingController();
  List<MobileWorkOrder> _workOrders = const <MobileWorkOrder>[];
  String _selectedStatus = '';
  bool _isLoading = false;
  bool _isOffline = false;
  String? _errorMessage;
  int _lastGeneration = -1;
  int _unreadNotifications = 0;

  @override
  void initState() {
    super.initState();
    widget.authController.addListener(_onAuthChanged);
    _lastGeneration = widget.authController.workspaceGeneration;
    Future<void>.microtask(_loadWorkOrders);
  }

  @override
  void dispose() {
    widget.authController.removeListener(_onAuthChanged);
    _searchController.dispose();
    super.dispose();
  }

  void _onAuthChanged() {
    final gen = widget.authController.workspaceGeneration;
    if (gen != _lastGeneration) {
      _lastGeneration = gen;
      setState(() {
        _workOrders = const <MobileWorkOrder>[];
        _errorMessage = null;
        _unreadNotifications = 0;
      });
      if (widget.authController.selectedWorkspace != null) {
        Future<void>.microtask(_loadWorkOrders);
      }
    }
  }

  Future<void> _loadWorkOrders() async {
    final ws = widget.authController.selectedWorkspace;
    if (ws == null) return;
    final requestGen = widget.authController.workspaceGeneration;

    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });

    if (widget.notificationRepository != null) {
      widget.notificationRepository!.getUnreadCount(tenantId: ws.tenantId).then((int count) {
        if (mounted && widget.authController.workspaceGeneration == requestGen) {
          setState(() => _unreadNotifications = count);
        }
      }).catchError((_) {});
    }

    try {
      final result = await widget.workOrderRepository.listWorkOrders(
        tenantId: ws.tenantId,
        status: _selectedStatus.isEmpty ? null : _selectedStatus,
        search: _searchController.text,
      );
      if (!mounted || requestGen != widget.authController.workspaceGeneration) {
        return;
      }
      setState(() {
        _workOrders = result.items;
        _isOffline = false;
        _isLoading = false;
      });
    } on ApiException catch (e) {
      if (!mounted || requestGen != widget.authController.workspaceGeneration) {
        return;
      }
      setState(() {
        _errorMessage = e.message;
        _isLoading = false;
      });
    } catch (_) {
      if (!mounted || requestGen != widget.authController.workspaceGeneration) {
        return;
      }
      setState(() {
        _isOffline = true;
        _errorMessage = 'Network unavailable. Showing cached assignments when available.';
        _isLoading = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final ws = widget.authController.selectedWorkspace;
    final assignedCount = _workOrders.where((w) => w.status == 'Assigned').length;
    final inProgressCount = _workOrders.where((w) => w.status == 'InProgress').length;
    final urgentCount = _workOrders.where((w) => w.priority == 'High' || w.priority == 'Emergency').length;

    return Scaffold(
      appBar: AppBar(
        title: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: <Widget>[
            const Text('Technician Dashboard'),
            if (ws != null)
              Text(
                ws.tenantDisplayName,
                style: Theme.of(context).textTheme.bodySmall?.copyWith(color: Colors.grey.shade600),
              ),
          ],
        ),
        actions: <Widget>[
          if (widget.syncEngine != null)
            ListenableBuilder(
              listenable: widget.syncEngine!,
              builder: (BuildContext context, _) {
                final pending = widget.syncEngine!.pendingCount;
                return IconButton(
                  tooltip: 'Sync Center',
                  icon: Badge(
                    isLabelVisible: pending > 0,
                    label: Text('$pending'),
                    child: const Icon(Icons.sync_rounded),
                  ),
                  onPressed: () {
                    Navigator.of(context).push(
                      MaterialPageRoute<void>(
                        builder: (_) => SyncCenterScreen(
                          authController: widget.authController,
                          syncEngine: widget.syncEngine!,
                        ),
                      ),
                    );
                  },
                );
              },
            ),
          if (widget.notificationRepository != null && ws != null)
            IconButton(
              tooltip: 'Notifications',
              icon: Badge(
                isLabelVisible: _unreadNotifications > 0,
                label: Text('$_unreadNotifications'),
                child: const Icon(Icons.notifications_outlined),
              ),
              onPressed: () {
                Navigator.of(context).push(
                  MaterialPageRoute<void>(
                    builder: (_) => NotificationInboxScreen(
                      tenantId: ws.tenantId,
                      notificationRepository: widget.notificationRepository!,
                      onUnreadCountChanged: (int nextCount) {
                        if (mounted) {
                          setState(() => _unreadNotifications = nextCount);
                        }
                      },
                    ),
                  ),
                );
              },
            ),
          if (widget.assetRepository != null && ws != null)
            IconButton(
              tooltip: 'Scan Asset Tag',
              icon: const Icon(Icons.qr_code_scanner_rounded),
              onPressed: () {
                Navigator.of(context).push(
                  MaterialPageRoute<void>(
                    builder: (_) => AssetScannerScreen(
                      tenantId: ws.tenantId,
                      assetRepository: widget.assetRepository!,
                    ),
                  ),
                );
              },
            ),
          IconButton(
            tooltip: 'Switch Workspace',
            icon: const Icon(Icons.swap_horiz_rounded),
            onPressed: () => widget.authController.restoreSession(),
          ),
          IconButton(
            tooltip: 'Sign Out',
            icon: const Icon(Icons.logout_rounded),
            onPressed: () => widget.authController.signOut(),
          ),
        ],
      ),
      body: Column(
        children: <Widget>[
          if (widget.syncEngine != null)
            ListenableBuilder(
              listenable: widget.syncEngine!,
              builder: (BuildContext context, _) {
                return OfflineBanner(
                  isOffline: _isOffline,
                  pendingSyncCount: widget.syncEngine!.pendingCount,
                );
              },
            )
          else
            OfflineBanner(isOffline: _isOffline, pendingSyncCount: 0),
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 12, 16, 8),
            child: Row(
              children: <Widget>[
                _SummaryMetric(label: 'Assigned', value: '$assignedCount', color: const Color(0xFF7C3AED)),
                const SizedBox(width: 8),
                _SummaryMetric(label: 'In Progress', value: '$inProgressCount', color: const Color(0xFF0284C7)),
                const SizedBox(width: 8),
                _SummaryMetric(label: 'High / Urgent', value: '$urgentCount', color: const Color(0xFFDC2626)),
              ],
            ),
          ),
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
            child: TextField(
              controller: _searchController,
              decoration: InputDecoration(
                hintText: 'Search reference, title, or site...',
                prefixIcon: const Icon(Icons.search_rounded),
                suffixIcon: IconButton(
                  icon: const Icon(Icons.arrow_forward_rounded),
                  onPressed: _loadWorkOrders,
                ),
              ),
              onSubmitted: (_) => _loadWorkOrders(),
            ),
          ),
          SingleChildScrollView(
            scrollDirection: Axis.horizontal,
            padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 4),
            child: Row(
              children: <String>['', 'Assigned', 'InProgress', 'OnHold', 'PendingVerification'].map((status) {
                final label = status.isEmpty ? 'All' : status;
                return Padding(
                  padding: const EdgeInsets.only(right: 8),
                  child: ChoiceChip(
                    label: Text(label),
                    selected: _selectedStatus == status,
                    onSelected: (_) {
                      setState(() => _selectedStatus = status);
                      _loadWorkOrders();
                    },
                  ),
                );
              }).toList(),
            ),
          ),
          if (_errorMessage != null)
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 4),
              child: Text(
                _errorMessage!,
                style: TextStyle(color: Colors.red.shade700, fontSize: 13),
              ),
            ),
          Expanded(
            child: _isLoading
                ? const Center(child: CircularProgressIndicator())
                : _workOrders.isEmpty
                    ? EmptyStateView(
                        icon: Icons.assignment_turned_in_outlined,
                        title: 'No Assigned Work Orders',
                        message: 'No work orders match the current workspace or filter.',
                        actionLabel: 'Refresh',
                        onAction: _loadWorkOrders,
                      )
                    : RefreshIndicator(
                        onRefresh: _loadWorkOrders,
                        child: ListView.separated(
                          padding: const EdgeInsets.all(16),
                          itemCount: _workOrders.length,
                          separatorBuilder: (_, __) => const SizedBox(height: 10),
                          itemBuilder: (BuildContext context, int index) {
                            final wo = _workOrders[index];
                            return Card(
                              child: InkWell(
                                borderRadius: BorderRadius.circular(12),
                                onTap: ws == null
                                    ? null
                                    : () {
                                        Navigator.of(context).push(
                                          MaterialPageRoute<void>(
                                            builder: (_) => WorkOrderDetailScreen(
                                              tenantId: ws.tenantId,
                                              workOrderId: wo.id,
                                              initialWorkOrder: wo,
                                              workOrderRepository: widget.workOrderRepository,
                                              attachmentRepository: widget.attachmentRepository,
                                              outboxStore: widget.outboxStore,
                                              userId: widget.authController.session?.email,
                                            ),
                                          ),
                                        );
                                      },
                                child: Padding(
                                  padding: const EdgeInsets.all(14),
                                  child: Column(
                                    crossAxisAlignment: CrossAxisAlignment.start,
                                    children: <Widget>[
                                      Row(
                                        children: <Widget>[
                                          Text(
                                            wo.referenceNumber,
                                            style: const TextStyle(
                                              fontFamily: 'monospace',
                                              fontSize: 12,
                                              fontWeight: FontWeight.w700,
                                              color: AppTheme.brandPrimary,
                                            ),
                                          ),
                                          const Spacer(),
                                          StatusBadge(
                                            label: wo.priority,
                                            color: AppTheme.priorityColor(wo.priority),
                                          ),
                                          const SizedBox(width: 6),
                                          StatusBadge(
                                            label: wo.status,
                                            color: AppTheme.statusColor(wo.status),
                                          ),
                                        ],
                                      ),
                                      const SizedBox(height: 8),
                                      Text(
                                        wo.title,
                                        style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w600),
                                      ),
                                      const SizedBox(height: 4),
                                      Text(
                                        '${wo.siteCode} - ${wo.siteName}${wo.assetTag != null ? ' • ${wo.assetTag}' : ''}',
                                        style: TextStyle(fontSize: 12, color: Colors.grey.shade600),
                                      ),
                                    ],
                                  ),
                                ),
                              ),
                            );
                          },
                        ),
                      ),
          ),
        ],
      ),
    );
  }
}

class _SummaryMetric extends StatelessWidget {
  const _SummaryMetric({
    required this.label,
    required this.value,
    required this.color,
  });

  final String label;
  final String value;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Expanded(
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 10),
        decoration: BoxDecoration(
          color: color.withValues(alpha: 0.08),
          borderRadius: BorderRadius.circular(10),
          border: Border.all(color: color.withValues(alpha: 0.25)),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: <Widget>[
            Text(
              value,
              style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold, color: color),
            ),
            Text(
              label,
              style: TextStyle(fontSize: 11, color: Colors.grey.shade700),
            ),
          ],
        ),
      ),
    );
  }
}
