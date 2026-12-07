import 'package:flutter/material.dart';
import '../../shared/widgets/empty_state_view.dart';
import 'auth_controller.dart';

class WorkspaceSelectionScreen extends StatelessWidget {
  const WorkspaceSelectionScreen({
    super.key,
    required this.authController,
  });

  final AuthController authController;

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: const Text('Select Workspace'),
        actions: <Widget>[
          IconButton(
            tooltip: 'Sign Out',
            icon: const Icon(Icons.logout_rounded),
            onPressed: () => authController.signOut(),
          ),
        ],
      ),
      body: ListenableBuilder(
        listenable: authController,
        builder: (BuildContext context, _) {
          final workspaces = authController.workspaces;
          if (workspaces.isEmpty) {
            return EmptyStateView(
              icon: Icons.domain_disabled_rounded,
              title: 'No Active Workspaces',
              message: 'Your account does not have an active tenant workspace assignment.',
              actionLabel: 'Sign Out',
              onAction: () => authController.signOut(),
            );
          }

          return ListView.separated(
            padding: const EdgeInsets.all(16),
            itemCount: workspaces.length,
            separatorBuilder: (_, __) => const SizedBox(height: 10),
            itemBuilder: (BuildContext context, int index) {
              final ws = workspaces[index];
              return Card(
                child: ListTile(
                  leading: const CircleAvatar(child: Icon(Icons.business_rounded)),
                  title: Text(ws.tenantDisplayName, style: const TextStyle(fontWeight: FontWeight.w600)),
                  subtitle: Text('${ws.tenantSlug} • Role: ${ws.role}'),
                  trailing: const Icon(Icons.chevron_right_rounded),
                  onTap: () => authController.selectWorkspace(ws),
                ),
              );
            },
          );
        },
      ),
    );
  }
}
