import 'dart:async';
import 'dart:convert';
import 'package:http/http.dart' as http;
import '../config/app_config.dart';
import '../storage/secure_token_storage.dart';
import '../../features/auth/auth_models.dart';

typedef SessionInvalidatedCallback = Future<void> Function();
typedef ClockUtc = DateTime Function();

class MaintenXApiClient {
  MaintenXApiClient({
    required this.baseUrl,
    required this.tokenStorage,
    http.Client? httpClient,
    ClockUtc? clockUtc,
    this.onSessionInvalidated,
  })  : _httpClient = httpClient ?? http.Client(),
        _clockUtc = clockUtc ?? (() => DateTime.now().toUtc());

  final String baseUrl;
  final SecureTokenStorage tokenStorage;
  final http.Client _httpClient;
  final ClockUtc _clockUtc;
  final SessionInvalidatedCallback? onSessionInvalidated;

  Completer<StoredAuthSession?>? _activeRefresh;

  Uri _uri(String path) => Uri.parse('$baseUrl$path');

  Future<StoredAuthSession> login({
    required String email,
    required String password,
  }) async {
    final res = await _httpClient
        .post(
          _uri('/api/v1/auth/login'),
          headers: const <String, String>{'Content-Type': 'application/json'},
          body: jsonEncode(<String, String>{
            'email': email.trim(),
            'password': password,
          }),
        )
        .timeout(AppConfig.requestTimeout);

    if (res.statusCode < 200 || res.statusCode >= 300) {
      throw _parseError(res, fallback: 'Invalid email or password.');
    }

    final body = jsonDecode(res.body) as Map<String, dynamic>;
    final expiresIn = (body['expiresInSeconds'] as num?)?.toInt() ?? 900;
    final session = StoredAuthSession(
      accessToken: body['accessToken'] as String,
      refreshToken: body['refreshToken'] as String,
      expiresAtUtc: _clockUtc().add(Duration(seconds: expiresIn)),
      sessionId: body['sessionId'] as String,
      email: email.trim(),
    );
    await tokenStorage.writeSession(session);
    return session;
  }

  Future<void> logout() async {
    final current = await tokenStorage.readSession();
    try {
      if (current != null) {
        await _httpClient
            .post(
              _uri('/api/v1/auth/logout'),
              headers: <String, String>{
                'Content-Type': 'application/json',
                'Authorization': 'Bearer ${current.accessToken}',
              },
              body: jsonEncode(<String, String>{
                'refreshToken': current.refreshToken,
              }),
            )
            .timeout(AppConfig.requestTimeout);
      }
    } catch (_) {
      // Best-effort server logout; local session is always cleared.
    } finally {
      await tokenStorage.clearSession();
    }
  }

  Future<List<TenantWorkspace>> listMyWorkspaces() async {
    final res = await authorizedRequest('GET', '/api/v1/tenants/me');
    final decoded = jsonDecode(res.body) as List<dynamic>;
    return decoded
        .whereType<Map<String, dynamic>>()
        .map(TenantWorkspace.fromJson)
        .where((w) => w.isActive)
        .toList(growable: false);
  }

  Future<StoredAuthSession?> refreshSingleFlight() async {
    if (_activeRefresh != null) {
      return _activeRefresh!.future;
    }

    final completer = Completer<StoredAuthSession?>();
    _activeRefresh = completer;
    try {
      final current = await tokenStorage.readSession();
      if (current == null || current.refreshToken.isEmpty) {
        completer.complete(null);
        return null;
      }

      final res = await _httpClient
          .post(
            _uri('/api/v1/auth/refresh'),
            headers: const <String, String>{'Content-Type': 'application/json'},
            body: jsonEncode(<String, String>{'refreshToken': current.refreshToken}),
          )
          .timeout(AppConfig.requestTimeout);

      if (res.statusCode < 200 || res.statusCode >= 300) {
        await tokenStorage.clearSession();
        if (onSessionInvalidated != null) {
          await onSessionInvalidated!();
        }
        completer.complete(null);
        return null;
      }

      final body = jsonDecode(res.body) as Map<String, dynamic>;
      final expiresIn = (body['expiresInSeconds'] as num?)?.toInt() ?? 900;
      final rotated = StoredAuthSession(
        accessToken: body['accessToken'] as String,
        refreshToken: body['refreshToken'] as String,
        expiresAtUtc: _clockUtc().add(Duration(seconds: expiresIn)),
        sessionId: body['sessionId'] as String,
        email: current.email,
      );
      await tokenStorage.writeSession(rotated);
      completer.complete(rotated);
      return rotated;
    } catch (_) {
      completer.complete(null);
      return null;
    } finally {
      _activeRefresh = null;
    }
  }

  Future<http.Response> authorizedRequest(
    String method,
    String path, {
    String? tenantId,
    Object? body,
    bool retryOnUnauthorized = true,
  }) async {
    var session = await tokenStorage.readSession();
    if (session == null) {
      throw ApiException('Session expired. Please sign in again.', statusCode: 401);
    }

    if (!_clockUtc().isBefore(session.expiresAtUtc.subtract(const Duration(seconds: 15)))) {
      session = await refreshSingleFlight();
      if (session == null) {
        throw ApiException('Session expired. Please sign in again.', statusCode: 401);
      }
    }

    final res = await _send(method, path, session.accessToken, tenantId: tenantId, body: body);
    if (res.statusCode == 401 && retryOnUnauthorized) {
      final rotated = await refreshSingleFlight();
      if (rotated == null) {
        throw ApiException('Session expired or revoked. Please sign in again.', statusCode: 401);
      }
      final retried = await _send(method, path, rotated.accessToken, tenantId: tenantId, body: body);
      if (retried.statusCode < 200 || retried.statusCode >= 300) {
        throw _parseError(retried);
      }
      return retried;
    }

    if (res.statusCode < 200 || res.statusCode >= 300) {
      throw _parseError(res);
    }
    return res;
  }

  Future<http.Response> authorizedBinaryPut(
    String path, {
    required String tenantId,
    required String contentType,
    required List<int> bytes,
  }) async {
    var session = await tokenStorage.readSession();
    if (session == null) {
      throw ApiException('Session expired. Please sign in again.', statusCode: 401);
    }

    if (!_clockUtc().isBefore(session.expiresAtUtc.subtract(const Duration(seconds: 15)))) {
      session = await refreshSingleFlight();
      if (session == null) {
        throw ApiException('Session expired. Please sign in again.', statusCode: 401);
      }
    }

    Future<http.Response> sendBinary(String token) {
      return _httpClient
          .put(
            _uri(path),
            headers: <String, String>{
              'Authorization': 'Bearer $token',
              'X-Tenant-Id': tenantId,
              'Content-Type': contentType,
            },
            body: bytes,
          )
          .timeout(AppConfig.requestTimeout);
    }

    var res = await sendBinary(session.accessToken);
    if (res.statusCode == 401) {
      final rotated = await refreshSingleFlight();
      if (rotated == null) {
        throw ApiException('Session expired or revoked. Please sign in again.', statusCode: 401);
      }
      res = await sendBinary(rotated.accessToken);
    }
    if (res.statusCode < 200 || res.statusCode >= 300) {
      throw _parseError(res);
    }
    return res;
  }

  Future<http.Response> _send(
    String method,
    String path,
    String accessToken, {
    String? tenantId,
    Object? body,
  }) async {
    final headers = <String, String>{
      'Authorization': 'Bearer $accessToken',
      'Content-Type': 'application/json',
    };
    if (tenantId != null && tenantId.isNotEmpty) {
      headers['X-Tenant-Id'] = tenantId;
    }

    final uri = _uri(path);
    final encodedBody = body == null ? null : jsonEncode(body);
    switch (method.toUpperCase()) {
      case 'GET':
        return _httpClient.get(uri, headers: headers).timeout(AppConfig.requestTimeout);
      case 'POST':
        return _httpClient.post(uri, headers: headers, body: encodedBody).timeout(AppConfig.requestTimeout);
      case 'PUT':
        return _httpClient.put(uri, headers: headers, body: encodedBody).timeout(AppConfig.requestTimeout);
      case 'DELETE':
        return _httpClient.delete(uri, headers: headers, body: encodedBody).timeout(AppConfig.requestTimeout);
      default:
        throw ArgumentError('Unsupported HTTP method: $method');
    }
  }

  ApiException _parseError(http.Response res, {String fallback = 'Request failed.'}) {
    try {
      final json = jsonDecode(res.body);
      if (json is Map<String, dynamic>) {
        final detail = json['detail'] as String? ?? json['title'] as String? ?? fallback;
        final code = json['errorCode'] as String?;
        return ApiException(detail, statusCode: res.statusCode, errorCode: code);
      }
    } catch (_) {
      // Ignore malformed JSON body.
    }
    return ApiException(fallback, statusCode: res.statusCode);
  }
}
