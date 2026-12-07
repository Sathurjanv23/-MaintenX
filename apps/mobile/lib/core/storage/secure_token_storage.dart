import 'dart:convert';
import 'dart:math';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

class StoredAuthSession {
  const StoredAuthSession({
    required this.accessToken,
    required this.refreshToken,
    required this.expiresAtUtc,
    required this.sessionId,
    required this.email,
  });

  final String accessToken;
  final String refreshToken;
  final DateTime expiresAtUtc;
  final String sessionId;
  final String email;

  Map<String, dynamic> toJson() => <String, dynamic>{
        'accessToken': accessToken,
        'refreshToken': refreshToken,
        'expiresAtUtc': expiresAtUtc.toUtc().toIso8601String(),
        'sessionId': sessionId,
        'email': email,
      };

  static StoredAuthSession? fromJson(Map<String, dynamic> json) {
    final accessToken = json['accessToken'] as String?;
    final refreshToken = json['refreshToken'] as String?;
    final expiresRaw = json['expiresAtUtc'] as String?;
    final sessionId = json['sessionId'] as String?;
    final email = json['email'] as String?;
    if (accessToken == null ||
        refreshToken == null ||
        expiresRaw == null ||
        sessionId == null ||
        email == null) {
      return null;
    }
    final parsedExpires = DateTime.tryParse(expiresRaw)?.toUtc();
    if (parsedExpires == null) return null;

    return StoredAuthSession(
      accessToken: accessToken,
      refreshToken: refreshToken,
      expiresAtUtc: parsedExpires,
      sessionId: sessionId,
      email: email,
    );
  }
}

abstract class SecureTokenStorage {
  Future<StoredAuthSession?> readSession();
  Future<void> writeSession(StoredAuthSession session);
  Future<void> clearSession();
  Future<String> readOrCreateDatabaseKey();
}

class PlatformSecureTokenStorage implements SecureTokenStorage {
  PlatformSecureTokenStorage({FlutterSecureStorage? storage})
      : _storage = storage ??
            const FlutterSecureStorage(
              aOptions: AndroidOptions(encryptedSharedPreferences: true),
              iOptions: IOSOptions(accessibility: KeychainAccessibility.first_unlock_this_device),
            );

  static const String _sessionKey = 'maintenx.auth.session.v1';
  static const String _dbKey = 'maintenx.offline.db_key.v1';

  final FlutterSecureStorage _storage;

  @override
  Future<StoredAuthSession?> readSession() async {
    final raw = await _storage.read(key: _sessionKey);
    if (raw == null || raw.isEmpty) return null;
    try {
      final decoded = jsonDecode(raw) as Map<String, dynamic>;
      return StoredAuthSession.fromJson(decoded);
    } catch (_) {
      await _storage.delete(key: _sessionKey);
      return null;
    }
  }

  @override
  Future<void> writeSession(StoredAuthSession session) async {
    await _storage.write(key: _sessionKey, value: jsonEncode(session.toJson()));
  }

  @override
  Future<void> clearSession() async {
    await _storage.delete(key: _sessionKey);
  }

  @override
  Future<String> readOrCreateDatabaseKey() async {
    final existing = await _storage.read(key: _dbKey);
    if (existing != null && existing.isNotEmpty) return existing;
    final rng = Random.secure();
    final bytes = List<int>.generate(32, (_) => rng.nextInt(256));
    final key = base64UrlEncode(bytes);
    await _storage.write(key: _dbKey, value: key);
    return key;
  }
}

class MemorySecureTokenStorage implements SecureTokenStorage {
  StoredAuthSession? _session;
  String? _dbKey;

  @override
  Future<StoredAuthSession?> readSession() async => _session;

  @override
  Future<void> writeSession(StoredAuthSession session) async {
    _session = session;
  }

  @override
  Future<void> clearSession() async {
    _session = null;
  }

  @override
  Future<String> readOrCreateDatabaseKey() async {
    _dbKey ??= base64UrlEncode(List<int>.generate(32, (i) => i + 1));
    return _dbKey!;
  }
}
