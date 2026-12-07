import 'package:flutter/material.dart';

class AppTheme {
  static const Color brandPrimary = Color(0xFF0284C7);
  static const Color brandDark = Color(0xFF0F172A);
  static const Color surfaceLight = Color(0xFFF8FAFC);

  static ThemeData light() {
    final scheme = ColorScheme.fromSeed(
      seedColor: brandPrimary,
      brightness: Brightness.light,
    );

    return ThemeData(
      useMaterial3: true,
      colorScheme: scheme,
      scaffoldBackgroundColor: surfaceLight,
      appBarTheme: const AppBarTheme(
        centerTitle: false,
        elevation: 0,
      ),
      elevatedButtonTheme: ElevatedButtonThemeData(
        style: ElevatedButton.styleFrom(
          minimumSize: const Size(48, 48),
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(10),
          ),
        ),
      ),
      outlinedButtonTheme: OutlinedButtonThemeData(
        style: OutlinedButton.styleFrom(
          minimumSize: const Size(48, 48),
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(10),
          ),
        ),
      ),
      inputDecorationTheme: InputDecorationTheme(
        border: OutlineInputBorder(
          borderRadius: BorderRadius.circular(10),
        ),
        contentPadding: const EdgeInsets.symmetric(horizontal: 14, vertical: 14),
      ),
      cardTheme: CardThemeData(
        elevation: 0,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(12),
          side: BorderSide(color: Colors.grey.shade200),
        ),
      ),
    );
  }

  static Color statusColor(String status) {
    switch (status) {
      case 'InProgress':
        return const Color(0xFF0284C7);
      case 'Assigned':
        return const Color(0xFF7C3AED);
      case 'OnHold':
        return const Color(0xFFD97706);
      case 'PendingVerification':
        return const Color(0xFF0D9488);
      case 'Closed':
        return const Color(0xFF16A34A);
      case 'Cancelled':
        return const Color(0xFFDC2626);
      default:
        return const Color(0xFF475569);
    }
  }

  static Color priorityColor(String priority) {
    switch (priority) {
      case 'Emergency':
        return const Color(0xFFDC2626);
      case 'High':
        return const Color(0xFFEA580C);
      case 'Medium':
        return const Color(0xFF0284C7);
      default:
        return const Color(0xFF64748B);
    }
  }
}
