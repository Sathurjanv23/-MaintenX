import 'dart:convert';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:maintenx_mobile/core/di/app_dependencies.dart';
import 'package:maintenx_mobile/core/storage/secure_token_storage.dart';
import 'package:maintenx_mobile/features/auth/auth_controller.dart';

void main() {
  group('Mobile Authentication & Single-Flight Refresh', () {
    test('signIn persists session in SecureTokenStorage and selects single active workspace', () async {
      final storage = MemorySecureTokenStorage();
      final client = MockClient((http.Request req) async {
        if (req.url.path == '/api/v1/auth/login') {
          return http.Response(
            jsonEncode(<String, dynamic>{
              'accessToken': 'jwt-1',
              'refreshToken': 'ref-1',
              'expiresInSeconds': 900,
              'tokenType': 'Bearer',
              'sessionId': 'sess-1',
            }),
            200,
          );
        }
        if (req.url.path == '/api/v1/tenants/me') {
          expect(req.headers['Authorization'], 'Bearer jwt-1');
          return http.Response(
            jsonEncode(<Map<String, dynamic>>[
              <String, dynamic>{
                'membershipId': 'mem-1',
                'tenantId': 'ten-1',
                'tenantSlug': 'acme',
                'tenantDisplayName': 'Acme Facilities',
                'role': 'Member',
                'status': 'Active',
              },
            ]),
            200,
          );
        }
        return http.Response('{}', 404);
      });

      final deps = AppDependencies(
        apiBaseUrl: 'https://api.maintenx.test',
        tokenStorage: storage,
        httpClient: client,
      );

      final ok = await deps.authController.signIn(
        email: 'tech@acme.com',
        password: 'Password123!',
      );

      expect(ok, isTrue);
      expect(deps.authController.status, AuthStatus.authenticated);
      expect(deps.authController.selectedWorkspace?.tenantId, 'ten-1');
      final saved = await storage.readSession();
      expect(saved?.accessToken, 'jwt-1');
      expect(saved?.refreshToken, 'ref-1');
    });

    test('concurrent 401 responses perform single-flight refresh rotation', () async {
      final storage = MemorySecureTokenStorage();
      final now = DateTime.utc(2026, 12, 7, 12, 0);
      await storage.writeSession(
        StoredAuthSession(
          accessToken: 'stale-jwt',
          refreshToken: 'ref-1',
          expiresAtUtc: now.add(const Duration(minutes: 10)),
          sessionId: 'sess-1',
          email: 'tech@acme.com',
        ),
      );

      int refreshCalls = 0;
      final client = MockClient((http.Request req) async {
        if (req.url.path == '/api/v1/auth/refresh') {
          refreshCalls++;
          await Future<void>.delayed(const Duration(milliseconds: 20));
          return http.Response(
            jsonEncode(<String, dynamic>{
              'accessToken': 'rotated-jwt',
              'refreshToken': 'ref-2',
              'expiresInSeconds': 900,
              'tokenType': 'Bearer',
              'sessionId': 'sess-1',
            }),
            200,
          );
        }
        if (req.url.path == '/api/v1/work-orders') {
          if (req.headers['Authorization'] == 'Bearer stale-jwt') {
            return http.Response('{"detail":"Unauthorized"}', 401);
          }
          expect(req.headers['Authorization'], 'Bearer rotated-jwt');
          return http.Response('{"items":[]}', 200);
        }
        return http.Response('{}', 404);
      });

      final deps = AppDependencies(
        apiBaseUrl: 'https://api.maintenx.test',
        clockUtc: () => now,
        tokenStorage: storage,
        httpClient: client,
      );

      final results = await Future.wait(<Future<http.Response>>[
        deps.apiClient.authorizedRequest('GET', '/api/v1/work-orders', tenantId: 'ten-1'),
        deps.apiClient.authorizedRequest('GET', '/api/v1/work-orders', tenantId: 'ten-1'),
      ]);

      expect(refreshCalls, 1);
      expect(results[0].statusCode, 200);
      expect(results[1].statusCode, 200);
      expect((await storage.readSession())?.refreshToken, 'ref-2');
    });

    test('revoked refresh fails closed and clears session without infinite loop', () async {
      final storage = MemorySecureTokenStorage();
      final now = DateTime.utc(2026, 12, 7, 12, 0);
      await storage.writeSession(
        StoredAuthSession(
          accessToken: 'stale-jwt',
          refreshToken: 'revoked-ref',
          expiresAtUtc: now.add(const Duration(minutes: 10)),
          sessionId: 'sess-1',
          email: 'tech@acme.com',
        ),
      );

      int refreshCalls = 0;
      final client = MockClient((http.Request req) async {
        if (req.url.path == '/api/v1/auth/refresh') {
          refreshCalls++;
          return http.Response('{"detail":"Invalid refresh token"}', 401);
        }
        return http.Response('{"detail":"Unauthorized"}', 401);
      });

      final deps = AppDependencies(
        apiBaseUrl: 'https://api.maintenx.test',
        clockUtc: () => now,
        tokenStorage: storage,
        httpClient: client,
      );

      await expectLater(
        deps.apiClient.authorizedRequest('GET', '/api/v1/tenants/me'),
        throwsException,
      );

      expect(refreshCalls, 1);
      expect(await storage.readSession(), isNull);
      expect(deps.authController.status, AuthStatus.unauthenticated);
    });
  });
}
