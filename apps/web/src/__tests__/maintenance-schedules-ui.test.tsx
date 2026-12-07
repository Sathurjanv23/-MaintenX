import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import MaintenanceScheduleDetailPage from "@/app/maintenance-schedules/[id]/page";
import MaintenanceSchedulesPage from "@/app/maintenance-schedules/page";
import type { MaintenanceScheduleResponse } from "@/lib/maintenance-schedules-types";

const mockUseWorkspace = vi.fn();

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
  usePathname: () => "/maintenance-schedules",
  useParams: () => ({ id: "sched-1" }),
}));

vi.mock("@/components/auth/AuthGuard", () => ({
  AuthGuard: ({ children }: { children: React.ReactNode }) => <>{children}</>,
}));

vi.mock("@/components/workspace/WorkspaceContext", () => ({
  useWorkspace: () => mockUseWorkspace(),
}));

const makeSchedule = (
  overrides: Partial<MaintenanceScheduleResponse> = {}
): MaintenanceScheduleResponse => ({
  id: "sched-1",
  tenantId: "tenant-a",
  code: "PM-CAL-01",
  title: "Monthly Boiler Inspection",
  description: "Inspect pressure relief valves and gauges.",
  safetyGuidelines: "Lockout/Tagout required",
  status: "Active",
  recurrenceType: "Calendar",
  workOrderCategory: "Mechanical",
  workOrderPriority: "Medium",
  estimatedDurationMinutes: 60,
  leadTimeDays: 0,
  siteId: "site-1",
  buildingId: null,
  floorId: null,
  facilityUnitId: null,
  assetId: "asset-1",
  checklistId: null,
  defaultTechnicianTeamId: null,
  defaultAssignedToUserId: null,
  calendarRule: {
    frequency: "Monthly",
    interval: 1,
    daysOfWeekMask: 0,
    dayOfMonth: 15,
    monthOfYear: null,
    timeOfDayMinutes: 480,
    timeZoneId: "UTC",
    maxCatchUpOccurrences: 12,
  },
  runtimeRule: null,
  startAtUtc: "2026-12-01T08:00:00Z",
  endAtUtc: null,
  nextDueAtUtc: "2027-01-15T08:00:00Z",
  lastGeneratedAtUtc: null,
  lastOccurrenceSequence: 0,
  nextRuntimeThreshold: null,
  runtimeEpoch: 0,
  pausedAtUtc: null,
  archivedAtUtc: null,
  consecutiveFailureCount: 0,
  lastFailureReason: null,
  createdAtUtc: "2026-12-01T08:00:00Z",
  updatedAtUtc: "2026-12-01T08:00:00Z",
  version: 1,
  ...overrides,
});

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

describe("Preventive Maintenance UI", () => {
  beforeEach(() => {
    vi.restoreAllMocks();
    window.localStorage.setItem("maintenx.access_token", "test-token");
  });

  it("clears previous tenant schedules when switching workspaces and renders calendar vs runtime", async () => {
    let currentTenantId = "tenant-a";
    mockUseWorkspace.mockImplementation(() => ({
      selectedWorkspace: { tenantId: currentTenantId, tenantName: currentTenantId },
      effectivePermissions: [
        "tenant.maintenance_schedules.read",
        "tenant.maintenance_schedules.manage",
      ],
    }));

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      const tenantHeader = new Headers(init?.headers).get("X-Tenant-Id");

      if (url.includes("/api/v1/maintenance-schedules")) {
        if (tenantHeader === "tenant-a") {
          return jsonResponse({
            items: [
              makeSchedule({ id: "sched-a", tenantId: "tenant-a", code: "PM-A", title: "Tenant A Calendar" }),
              makeSchedule({
                id: "sched-a-rt",
                tenantId: "tenant-a",
                code: "PM-RT",
                title: "Tenant A Runtime",
                recurrenceType: "Runtime",
                calendarRule: null,
                runtimeRule: {
                  meterUnit: "OperatingHours",
                  thresholdInterval: 250,
                  startingBaselineReading: 0,
                  maxOccurrencesPerBatch: 20,
                },
                nextDueAtUtc: null,
                nextRuntimeThreshold: 250,
              }),
            ],
            page: 1,
            pageSize: 50,
            totalCount: 2,
          });
        }
        return jsonResponse({
          items: [makeSchedule({ id: "sched-b", tenantId: "tenant-b", code: "PM-B", title: "Tenant B Schedule" })],
          page: 1,
          pageSize: 50,
          totalCount: 1,
        });
      }
      if (url.includes("/api/v1/sites")) {
        return jsonResponse({ items: [{ id: "site-1", code: "S1", name: "Main Plant" }], page: 1, pageSize: 100, totalCount: 1 });
      }
      if (url.includes("/api/v1/maintenance-checklists")) {
        return jsonResponse({ items: [], page: 1, pageSize: 50, totalCount: 0 });
      }
      return jsonResponse({}, 404);
    });
    vi.stubGlobal("fetch", fetchMock);

    const { rerender } = render(<MaintenanceSchedulesPage />);

    expect(await screen.findByText("Tenant A Calendar")).toBeInTheDocument();
    expect(screen.getByText("Tenant A Runtime")).toBeInTheDocument();
    expect(screen.getByText("Every 250 OperatingHours")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "New Schedule" })).toBeInTheDocument();

    currentTenantId = "tenant-b";
    rerender(<MaintenanceSchedulesPage />);

    await waitFor(() => {
      expect(screen.queryByText("Tenant A Calendar")).not.toBeInTheDocument();
    });
    expect(await screen.findByText("Tenant B Schedule")).toBeInTheDocument();
  });

  it("hides manage and meter actions when user only holds read permission and allows pause when authorized", async () => {
    mockUseWorkspace.mockReturnValue({
      selectedWorkspace: { tenantId: "tenant-a", tenantName: "Tenant A" },
      effectivePermissions: ["tenant.maintenance_schedules.read"],
    });

    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url.endsWith("/api/v1/maintenance-schedules/sched-1")) {
        return jsonResponse(makeSchedule());
      }
      if (url.includes("/occurrences")) {
        return jsonResponse({ items: [], page: 1, pageSize: 25, totalCount: 0 });
      }
      if (url.includes("/preview")) {
        return jsonResponse(["2027-01-15T08:00:00Z"]);
      }
      if (url.includes("/meter-readings")) {
        return jsonResponse({ items: [], page: 1, pageSize: 10, totalCount: 0 });
      }
      return jsonResponse({}, 404);
    });
    vi.stubGlobal("fetch", fetchMock);

    const { unmount } = render(<MaintenanceScheduleDetailPage />);
    expect(await screen.findByText(/PM-CAL-01/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Pause" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Record" })).not.toBeInTheDocument();
    unmount();

    mockUseWorkspace.mockReturnValue({
      selectedWorkspace: { tenantId: "tenant-a", tenantName: "Tenant A" },
      effectivePermissions: [
        "tenant.maintenance_schedules.read",
        "tenant.maintenance_schedules.manage",
        "tenant.meter_readings.record",
      ],
    });

    const pausedSchedule = makeSchedule({ status: "Paused", version: 2 });
    const manageFetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith("/pause") && init?.method === "POST") {
        return jsonResponse(pausedSchedule);
      }
      if (url.endsWith("/api/v1/maintenance-schedules/sched-1")) {
        return jsonResponse(makeSchedule());
      }
      if (url.includes("/occurrences")) {
        return jsonResponse({ items: [], page: 1, pageSize: 25, totalCount: 0 });
      }
      if (url.includes("/preview")) {
        return jsonResponse(["2027-01-15T08:00:00Z"]);
      }
      if (url.includes("/meter-readings")) {
        return jsonResponse({ items: [], page: 1, pageSize: 10, totalCount: 0 });
      }
      return jsonResponse({}, 404);
    });
    vi.stubGlobal("fetch", manageFetchMock);

    render(<MaintenanceScheduleDetailPage />);
    const pauseButton = await screen.findByRole("button", { name: "Pause" });
    expect(screen.getByRole("button", { name: "Record" })).toBeInTheDocument();

    fireEvent.click(pauseButton);

    await waitFor(() => {
      expect(manageFetchMock).toHaveBeenCalledWith(
        expect.stringContaining("/api/v1/maintenance-schedules/sched-1/pause"),
        expect.objectContaining({ method: "POST" })
      );
    });
  });
});
