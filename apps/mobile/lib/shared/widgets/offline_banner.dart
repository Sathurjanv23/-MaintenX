import 'package:flutter/material.dart';

class OfflineBanner extends StatelessWidget {
  const OfflineBanner({
    super.key,
    required this.isOffline,
    required this.pendingSyncCount,
    this.onTapSync,
  });

  final bool isOffline;
  final int pendingSyncCount;
  final VoidCallback? onTapSync;

  @override
  Widget build(BuildContext context) {
    if (!isOffline && pendingSyncCount == 0) {
      return const SizedBox.shrink();
    }

    final bgColor = isOffline ? const Color(0xFFFEF3C7) : const Color(0xFFE0F2FE);
    final fgColor = isOffline ? const Color(0xFF92400E) : const Color(0xFF075985);
    final message = isOffline
        ? 'Offline Mode — $pendingSyncCount pending operation(s)'
        : '$pendingSyncCount local operation(s) pending synchronization';

    return Material(
      color: bgColor,
      child: InkWell(
        onTap: onTapSync,
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
          child: Row(
            children: <Widget>[
              Icon(
                isOffline ? Icons.cloud_off_rounded : Icons.sync_rounded,
                size: 18,
                color: fgColor,
              ),
              const SizedBox(width: 10),
              Expanded(
                child: Text(
                  message,
                  style: TextStyle(
                    fontSize: 13,
                    fontWeight: FontWeight.w600,
                    color: fgColor,
                  ),
                ),
              ),
              if (onTapSync != null)
                Icon(Icons.chevron_right_rounded, size: 18, color: fgColor),
            ],
          ),
        ),
      ),
    );
  }
}
