import type { Metadata } from "next";
import { AuthSessionProvider } from "@/components/auth/AuthSessionContext";
import { AuthNavBar } from "@/components/auth/AuthNavBar";
import { WorkspaceProvider } from "@/components/workspace/WorkspaceContext";
import "./globals.css";

export const metadata: Metadata = {
  title: "MaintenX — Enterprise Facility Maintenance SaaS",
  description: "Next-generation facility maintenance, asset lifecycle, and work order management platform.",
};

export default function RootLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return (
    <html lang="en">
      <body className="min-h-screen bg-slate-950 text-slate-100 antialiased selection:bg-sky-500 selection:text-white">
        <AuthSessionProvider>
          <WorkspaceProvider>
            <AuthNavBar />
            {children}
          </WorkspaceProvider>
        </AuthSessionProvider>
      </body>
    </html>
  );
}
