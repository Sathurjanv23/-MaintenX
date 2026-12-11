import 'package:flutter/material.dart';
import '../../shared/widgets/empty_state_view.dart';
import 'notification_models.dart';
import 'notification_repository.dart';

class NotificationInboxScreen extends StatefulWidget {
  const NotificationInboxScreen({
    super.key,
    required this.tenantId,
    required this.notificationRepository,
    this.onUnreadCountChanged,
  });

  final String tenantId;
  final NotificationRepository notificationRepository;
  final ValueChanged<int>? onUnreadCountChanged;

  @override
  State<NotificationInboxScreen> createState() => _NotificationInboxScreenState();
}

class _NotificationInboxScreenState extends State<NotificationInboxScreen> {
  bool _showPreferences = false;
  bool _unreadOnly = false;
  bool _isLoading = false;
  String? _errorMessage;
  List<MobileNotification> _notifications = const <MobileNotification>[];
  List<MobileNotificationPreference> _preferences = const <MobileNotificationPreference>[];
  int _unreadCount = 0;

  @override
  void initState() {
    super.initState();
    Future<void>.microtask(_load);
  }

  Future<void> _load() async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });
    try {
      final page = await widget.notificationRepository.listNotifications(
        tenantId: widget.tenantId,
        unreadOnly: _unreadOnly,
      );
      final prefs = await widget.notificationRepository.getPreferences(tenantId: widget.tenantId);
      if (!mounted) return;
      setState(() {
        _notifications = page.items;
        _unreadCount = page.unreadCount;
        _preferences = prefs;
        _isLoading = false;
      });
      widget.onUnreadCountChanged?.call(page.unreadCount);
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _errorMessage = e.toString();
        _isLoading = false;
      });
    }
  }

  Future<void> _markRead(MobileNotification item) async {
    try {
      final updated = await widget.notificationRepository.markRead(
        tenantId: widget.tenantId,
        notificationId: item.id,
      );
      if (!mounted) return;
      final nextUnread = (_unreadCount - (item.isRead ? 0 : 1)).clamp(0, 9999);
      setState(() {
        _unreadCount = nextUnread;
        _notifications = _notifications
            .map((n) => n.id == updated.id ? updated : n)
            .where((n) => !_unreadOnly || !n.isRead)
            .toList(growable: false);
      });
      widget.onUnreadCountChanged?.call(nextUnread);
    } catch (e) {
      if (!mounted) return;
      setState(() => _errorMessage = e.toString());
    }
  }

  Future<void> _markAllRead() async {
    try {
      await widget.notificationRepository.markAllRead(tenantId: widget.tenantId);
      await _load();
    } catch (e) {
      if (!mounted) return;
      setState(() => _errorMessage = e.toString());
    }
  }

  Future<void> _togglePreference(MobileNotificationPreference pref, bool value) async {
    try {
      final updated = await widget.notificationRepository.updatePreference(
        tenantId: widget.tenantId,
        eventType: pref.eventType,
        channel: pref.channel,
        isEnabled: value,
      );
      if (!mounted) return;
      setState(() {
        _preferences = _preferences
            .map((p) => (p.eventType == updated.eventType && p.channel == updated.channel) ? updated : p)
            .toList(growable: false);
      });
    } catch (e) {
      if (!mounted) return;
      setState(() => _errorMessage = e.toString());
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: Text('Notifications ($_unreadCount)'),
        actions: <Widget>[
          TextButton(
            onPressed: () => setState(() => _showPreferences = !_showPreferences),
            child: Text(_showPreferences ? 'Inbox' : 'Preferences'),
          ),
        ],
      ),
      body: Column(
        children: <Widget>[
          if (_errorMessage != null)
            Padding(
              padding: const EdgeInsets.all(12),
              child: Text(
                _errorMessage!,
                style: TextStyle(color: Theme.of(context).colorScheme.error),
              ),
            ),
          if (!_showPreferences)
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 8),
              child: Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: <Widget>[
                  FilterChip(
                    label: const Text('Unread only'),
                    selected: _unreadOnly,
                    onSelected: (bool v) {
                      setState(() => _unreadOnly = v);
                      _load();
                    },
                  ),
                  TextButton(
                    onPressed: _unreadCount > 0 ? _markAllRead : null,
                    child: const Text('Mark all read'),
                  ),
                ],
              ),
            ),
          Expanded(
            child: _isLoading
                ? const Center(child: CircularProgressIndicator())
                : _showPreferences
                    ? ListView.builder(
                        itemCount: _preferences.length,
                        itemBuilder: (BuildContext context, int index) {
                          final pref = _preferences[index];
                          return SwitchListTile(
                            title: Text(pref.eventType),
                            subtitle: Text(pref.channel),
                            value: pref.isEnabled,
                            onChanged: (bool val) => _togglePreference(pref, val),
                          );
                        },
                      )
                    : _notifications.isEmpty
                        ? const EmptyStateView(
                            icon: Icons.notifications_none_rounded,
                            title: 'No notifications',
                            subtitle: 'You are all caught up.',
                          )
                        : RefreshIndicator(
                            onRefresh: _load,
                            child: ListView.builder(
                              padding: const EdgeInsets.all(12),
                              itemCount: _notifications.length,
                              itemBuilder: (BuildContext context, int index) {
                                final item = _notifications[index];
                                return Card(
                                  child: ListTile(
                                    leading: Icon(
                                      item.isRead
                                          ? Icons.notifications_none_rounded
                                          : Icons.notifications_active_rounded,
                                      color: item.isRead ? null : Theme.of(context).colorScheme.primary,
                                    ),
                                    title: Text(
                                      item.title,
                                      style: TextStyle(
                                        fontWeight: item.isRead ? FontWeight.normal : FontWeight.bold,
                                      ),
                                    ),
                                    subtitle: Text(item.message),
                                    trailing: item.isRead
                                        ? null
                                        : TextButton(
                                            onPressed: () => _markRead(item),
                                            child: const Text('Mark read'),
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
