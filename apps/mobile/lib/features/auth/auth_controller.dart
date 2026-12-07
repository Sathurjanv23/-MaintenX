import 'package:flutter/foundation.dart';
import '../../core/network/api_client.dart';
import '../../core/storage/secure_token_storage.dart';
import 'auth_models.dart';

enum AuthStatus {
  restoring,
  unauthenticated,
  selectingWorkspace,
  authenticated,
}

class AuthController extends ChangeNotifier {
  AuthController({
    required MaintenXApiClient apiClient,
    required SecureTokenStorage tokenStorage,
  })  : _apiClient = apiClient,
        _tokenStorage = tokenStorage;

  final MaintenXApiClient _apiClient;
  final SecureTokenStorage _tokenStorage;

  AuthStatus _status = AuthStatus.restoring;
  StoredAuthSession? _session;
  List<TenantWorkspace> _workspaces = const <TenantWorkspace>[];
  TenantWorkspace? _selectedWorkspace;
  String? _errorMessage;
  bool _isBusy = false;
  int _workspaceGeneration = 0;

  AuthStatus get status => _status;
  StoredAuthSession? get session => _session;
  List<TenantWorkspace> get workspaces => _workspaces;
  TenantWorkspace? get selectedWorkspace => _selectedWorkspace;
  String? get errorMessage => _errorMessage;
  bool get isBusy => _isBusy;
  int get workspaceGeneration => _workspaceGeneration;

  Future<void> restoreSession() async {
    _status = AuthStatus.restoring;
    _errorMessage = null;
    notifyListeners();

    final stored = await _tokenStorage.readSession();
    if (stored == null) {
      _status = AuthStatus.unauthenticated;
      notifyListeners();
      return;
    }

    try {
      final active = await _apiClient.listMyWorkspaces();
      _session = await _tokenStorage.readSession();
      _workspaces = active;
      if (active.length == 1) {
        _selectedWorkspace = active.first;
        _workspaceGeneration++;
        _status = AuthStatus.authenticated;
      } else {
        _selectedWorkspace = null;
        _status = AuthStatus.selectingWorkspace;
      }
    } on ApiException {
      await _tokenStorage.clearSession();
      _session = null;
      _workspaces = const <TenantWorkspace>[];
      _selectedWorkspace = null;
      _status = AuthStatus.unauthenticated;
    } catch (_) {
      // Offline with existing stored session: allow workspace selection or bounded offline access.
      _session = stored;
      _status = _selectedWorkspace != null ? AuthStatus.authenticated : AuthStatus.selectingWorkspace;
    }
    notifyListeners();
  }

  Future<bool> signIn({
    required String email,
    required String password,
  }) async {
    _isBusy = true;
    _errorMessage = null;
    notifyListeners();

    try {
      final session = await _apiClient.login(email: email, password: password);
      final activeWorkspaces = await _apiClient.listMyWorkspaces();
      _session = session;
      _workspaces = activeWorkspaces;
      _workspaceGeneration++;

      if (activeWorkspaces.length == 1) {
        _selectedWorkspace = activeWorkspaces.first;
        _status = AuthStatus.authenticated;
      } else {
        _selectedWorkspace = null;
        _status = AuthStatus.selectingWorkspace;
      }
      _isBusy = false;
      notifyListeners();
      return true;
    } on ApiException catch (e) {
      _errorMessage = e.message;
      _status = AuthStatus.unauthenticated;
      _isBusy = false;
      notifyListeners();
      return false;
    } catch (_) {
      _errorMessage = 'Unable to reach MaintenX API. Check your connection.';
      _status = AuthStatus.unauthenticated;
      _isBusy = false;
      notifyListeners();
      return false;
    }
  }

  void selectWorkspace(TenantWorkspace workspace) {
    if (!workspace.isActive) {
      _errorMessage = 'Only active workspaces can be selected.';
      notifyListeners();
      return;
    }
    _selectedWorkspace = workspace;
    _workspaceGeneration++;
    _errorMessage = null;
    _status = AuthStatus.authenticated;
    notifyListeners();
  }

  Future<void> handleSessionInvalidated() async {
    _session = null;
    _workspaces = const <TenantWorkspace>[];
    _selectedWorkspace = null;
    _workspaceGeneration++;
    _status = AuthStatus.unauthenticated;
    _errorMessage = 'Session expired or revoked. Please sign in again.';
    notifyListeners();
  }

  Future<void> signOut() async {
    _isBusy = true;
    notifyListeners();
    await _apiClient.logout();
    _session = null;
    _workspaces = const <TenantWorkspace>[];
    _selectedWorkspace = null;
    _workspaceGeneration++;
    _errorMessage = null;
    _status = AuthStatus.unauthenticated;
    _isBusy = false;
    notifyListeners();
  }
}
