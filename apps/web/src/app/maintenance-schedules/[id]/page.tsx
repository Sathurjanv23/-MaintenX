"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useCallback, useEffect, useState } from "react";
import { AuthGuard } from "@/components/auth/AuthGuard";
import { useWorkspace } from "@/components/workspace/WorkspaceContext";
import { ApiClientError, apiClient } from "@/lib/api-client";
import type {
  EquipmentMeterReadingKind,
  EquipmentMeterReadingResponse,
  EquipmentMeterUnit,
  MaintenanceScheduleOccurrenceResponse,
  MaintenanceScheduleResponse,
} from "@/lib/maintenance-schedules-types";

export default function MaintenanceScheduleDetailPage() {
  const params = useParams<{ id: string }>();
  const scheduleId = params.id;
  const { selectedWorkspace, effectivePermissions } = useWorkspace();
  const tenantId = selectedWorkspace?.tenantId ?? null;

  const canRead = effectivePermissions.includes("tenant.maintenance_schedules.read");
  const canManage = effectivePermissions.includes("tenant.maintenance_schedules.manage");
  const canRecordMeters = effectivePermissions.includes("tenant.meter_readings.record");

  const [schedule, setSchedule] = useState<MaintenanceScheduleResponse | null>(null);
  const [previewDates, setPreviewDates] = useState<string[]>([]);
  const [occurrences, setOccurrences] = useState<MaintenanceScheduleOccurrenceResponse[]>([]);
  const [meterReadings, setMeterReadings] = useState<EquipmentMeterReadingResponse[]>([]);

  const [meterUnit, setMeterUnit] = useState<EquipmentMeterUnit>("OperatingHours");
  const [readingKind, setReadingKind] = useState<EquipmentMeterReadingKind>("Cumulative");
  const [readingValue, setReadingValue] = useState("");
  const [readingNotes, setReadingNotes] = useState("");

  const [isLoading, setIsLoading] = useState(false);
  const [isMutating, setIsMutating] = useState(false);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const loadSchedule = useCallback(async () => {
    if (!tenantId || !scheduleId || !canRead) {
      return;
    }

    setIsLoading(true);
    setErrorMessage(null);
    try {
      const [detail, occResult] = await Promise.all([
        apiClient.getMaintenanceScheduleById(tenantId, scheduleId),
        apiClient.getMaintenanceScheduleOccurrences(tenantId, scheduleId, 1, 25),
      ]);

      setSchedule(detail);
      setOccurrences(occResult.items);

      if (detail.recurrenceType === "Calendar") {
        const preview = await apiClient.getMaintenanceSchedulePreview(tenantId, scheduleId, 6);
        setPreviewDates(preview);
      } else {
        setPreviewDates([]);
        if (detail.runtimeRule) {
          setMeterUnit(detail.runtimeRule.meterUnit);
        }
      }

      if (detail.assetId) {
        const readingsRes = await apiClient.getAssetMeterReadings(tenantId, detail.assetId, {
          page: 1,
          pageSize: 10,
        });
        setMeterReadings(readingsRes.items);
      } else {
        setMeterReadings([]);
      }
    } catch (err) {
      setErrorMessage(err instanceof ApiClientError ? err.message : "Failed to load schedule details.");
    } finally {
      setIsLoading(false);
    }
  }, [tenantId, scheduleId, canRead]);

  useEffect(() => {
    setSchedule(null);
    setPreviewDates([]);
    setOccurrences([]);
    setMeterReadings([]);
    setStatusMessage(null);
    setErrorMessage(null);
    void loadSchedule();
  }, [tenantId, scheduleId, loadSchedule]);

  async function runLifecycleAction(
    action: "activate" | "pause" | "resume" | "archive" | "generate"
  ) {
    if (!tenantId || !schedule || !canManage) {
      return;
    }

    setIsMutating(true);
    setErrorMessage(null);
    setStatusMessage(null);
    try {
      if (action === "activate") {
        const updated = await apiClient.activateMaintenanceSchedule(tenantId, schedule.id, schedule.version);
        setSchedule(updated);
        setStatusMessage("Schedule activated.");
      } else if (action === "pause") {
        const updated = await apiClient.pauseMaintenanceSchedule(tenantId, schedule.id, schedule.version);
        setSchedule(updated);
        setStatusMessage("Schedule paused.");
      } else if (action === "resume") {
        const updated = await apiClient.resumeMaintenanceSchedule(tenantId, schedule.id, schedule.version);
        setSchedule(updated);
        setStatusMessage("Schedule resumed.");
      } else if (action === "archive") {
        const updated = await apiClient.archiveMaintenanceSchedule(tenantId, schedule.id, schedule.version);
        setSchedule(updated);
        setStatusMessage("Schedule archived.");
      } else if (action === "generate") {
        const result = await apiClient.generateMaintenanceScheduleNow(tenantId, schedule.id);
        setStatusMessage(
          `Generation completed: ${result.generatedCount} created, ${result.skippedCount} skipped, ${result.failedCount} failed.`
        );
      }
      await loadSchedule();
    } catch (err) {
      setErrorMessage(err instanceof ApiClientError ? err.message : "Operation failed.");
    } finally {
      setIsMutating(false);
    }
  }

  async function handleRecordMeter(e: React.FormEvent) {
    e.preventDefault();
    if (!tenantId || !schedule?.assetId || !canRecordMeters) {
      return;
    }

    const numericValue = Number(readingValue);
    if (Number.isNaN(numericValue)) {
      setErrorMessage("Enter a valid numeric meter reading.");
      return;
    }

    setIsMutating(true);
    setErrorMessage(null);
    setStatusMessage(null);
    try {
      const response = await apiClient.recordAssetMeterReading(tenantId, schedule.assetId, {
        unit: meterUnit,
        readingKind,
        value: numericValue,
        notes: readingNotes.trim() || null,
      });
      setReadingValue("");
      setReadingNotes("");
      setStatusMessage(
        `Meter reading recorded (cumulative: ${response.reading.cumulativeTotal}). Triggered ${response.triggeredOccurrences.length} occurrence(s).`
      );
      await loadSchedule();
    } catch (err) {
      setErrorMessage(err instanceof ApiClientError ? err.message : "Failed to record meter reading.");
    } finally {
      setIsMutating(false);
    }
  }

  return (
    <AuthGuard>
      <div className="mx-auto max-w-5xl space-y-6 px-4 py-8 text-slate-100">
        <div className="flex flex-wrap items-center justify-between gap-4">
          <div>
            <Link href="/maintenance-schedules" className="text-xs text-cyan-400 hover:underline">
              &larr; Back to Preventive Maintenance
            </Link>
            <h1 className="mt-1 text-2xl font-semibold text-white">
              {schedule ? `${schedule.code} — ${schedule.title}` : "Maintenance Schedule"}
            </h1>
          </div>

          {schedule && canManage && (
            <div className="flex flex-wrap gap-2">
              {schedule.status === "Draft" && (
                <button
                  type="button"
                  disabled={isMutating}
                  onClick={() => void runLifecycleAction("activate")}
                  className="rounded-lg bg-emerald-500 px-3.5 py-2 text-xs font-semibold text-slate-950 hover:bg-emerald-400 disabled:opacity-50"
                >
                  Activate
                </button>
              )}
              {schedule.status === "Active" && (
                <>
                  <button
                    type="button"
                    disabled={isMutating}
                    onClick={() => void runLifecycleAction("generate")}
                    className="rounded-lg bg-cyan-500 px-3.5 py-2 text-xs font-semibold text-slate-950 hover:bg-cyan-400 disabled:opacity-50"
                  >
                    Generate Due Work Orders
                  </button>
                  <button
                    type="button"
                    disabled={isMutating}
                    onClick={() => void runLifecycleAction("pause")}
                    className="rounded-lg border border-amber-500/50 bg-amber-500/10 px-3.5 py-2 text-xs font-semibold text-amber-200 hover:bg-amber-500/20 disabled:opacity-50"
                  >
                    Pause
                  </button>
                </>
              )}
              {schedule.status === "Paused" && (
                <button
                  type="button"
                  disabled={isMutating}
                  onClick={() => void runLifecycleAction("resume")}
                  className="rounded-lg bg-emerald-500 px-3.5 py-2 text-xs font-semibold text-slate-950 hover:bg-emerald-400 disabled:opacity-50"
                >
                  Resume
                </button>
              )}
              {schedule.status !== "Archived" && (
                <button
                  type="button"
                  disabled={isMutating}
                  onClick={() => void runLifecycleAction("archive")}
                  className="rounded-lg border border-rose-500/40 bg-rose-500/10 px-3.5 py-2 text-xs font-semibold text-rose-200 hover:bg-rose-500/20 disabled:opacity-50"
                >
                  Archive
                </button>
              )}
            </div>
          )}
        </div>

        {statusMessage && (
          <div className="rounded-lg border border-emerald-500/40 bg-emerald-500/10 px-4 py-3 text-sm text-emerald-200">
            {statusMessage}
          </div>
        )}

        {errorMessage && (
          <div className="rounded-lg border border-rose-500/40 bg-rose-500/10 px-4 py-3 text-sm text-rose-200">
            {errorMessage}
          </div>
        )}

        {isLoading && !schedule && (
          <div className="rounded-xl border border-slate-800 bg-slate-900/50 p-6 text-sm text-slate-400">
            Loading schedule details...
          </div>
        )}

        {schedule && (
          <>
            <div className="grid gap-4 rounded-xl border border-slate-800 bg-slate-900/60 p-5 sm:grid-cols-3">
              <div>
                <div className="text-xs uppercase text-slate-400">Status</div>
                <div className="mt-1 font-semibold text-white">{schedule.status}</div>
              </div>
              <div>
                <div className="text-xs uppercase text-slate-400">Recurrence</div>
                <div className="mt-1 font-semibold text-white">
                  {schedule.recurrenceType === "Calendar" && schedule.calendarRule
                    ? `${schedule.calendarRule.frequency} (every ${schedule.calendarRule.interval})`
                    : schedule.runtimeRule
                      ? `${schedule.runtimeRule.thresholdInterval} ${schedule.runtimeRule.meterUnit}`
                      : schedule.recurrenceType}
                </div>
              </div>
              <div>
                <div className="text-xs uppercase text-slate-400">
                  {schedule.recurrenceType === "Calendar" ? "Next Due (UTC)" : "Next Threshold"}
                </div>
                <div className="mt-1 font-semibold text-white">
                  {schedule.recurrenceType === "Calendar"
                    ? schedule.nextDueAtUtc
                      ? new Date(schedule.nextDueAtUtc).toLocaleString()
                      : "None"
                    : schedule.nextRuntimeThreshold !== null
                      ? `${schedule.nextRuntimeThreshold} (Epoch ${schedule.runtimeEpoch})`
                      : "None"}
                </div>
              </div>
              <div className="sm:col-span-3">
                <div className="text-xs uppercase text-slate-400">Description</div>
                <p className="mt-1 text-sm text-slate-200">{schedule.description}</p>
                {schedule.safetyGuidelines && (
                  <p className="mt-2 text-xs text-amber-300">Safety: {schedule.safetyGuidelines}</p>
                )}
              </div>
            </div>

            {previewDates.length > 0 && (
              <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-5">
                <h2 className="text-sm font-semibold uppercase tracking-wider text-slate-300">
                  Upcoming Occurrence Preview
                </h2>
                <ul className="mt-3 grid gap-2 sm:grid-cols-3">
                  {previewDates.map((iso) => (
                    <li
                      key={iso}
                      className="rounded-lg border border-slate-800 bg-slate-950/70 px-3 py-2 text-xs text-slate-200"
                    >
                      {new Date(iso).toLocaleString()}
                    </li>
                  ))}
                </ul>
              </div>
            )}

            {schedule.assetId && (
              <div className="space-y-4 rounded-xl border border-slate-800 bg-slate-900/60 p-5">
                <h2 className="text-sm font-semibold uppercase tracking-wider text-slate-300">
                  Equipment Meter Readings
                </h2>
                {canRecordMeters && (
                  <form onSubmit={handleRecordMeter} className="grid gap-3 sm:grid-cols-4">
                    <select
                      aria-label="Meter unit"
                      value={meterUnit}
                      onChange={(e) => setMeterUnit(e.target.value as EquipmentMeterUnit)}
                      className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                    >
                      <option value="OperatingHours">OperatingHours</option>
                      <option value="Cycles">Cycles</option>
                      <option value="Miles">Miles</option>
                      <option value="Kilometers">Kilometers</option>
                      <option value="UnitsProduced">UnitsProduced</option>
                    </select>
                    <select
                      aria-label="Reading kind"
                      value={readingKind}
                      onChange={(e) => setReadingKind(e.target.value as EquipmentMeterReadingKind)}
                      className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                    >
                      <option value="Cumulative">Cumulative</option>
                      <option value="Incremental">Incremental</option>
                      <option value="Reset">Reset</option>
                    </select>
                    <input
                      type="number"
                      step="0.01"
                      required
                      placeholder="Reading value"
                      value={readingValue}
                      onChange={(e) => setReadingValue(e.target.value)}
                      className="rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                    />
                    <div className="flex gap-2">
                      <input
                        type="text"
                        placeholder="Notes (optional)"
                        value={readingNotes}
                        onChange={(e) => setReadingNotes(e.target.value)}
                        className="w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-white"
                      />
                      <button
                        type="submit"
                        disabled={isMutating}
                        className="shrink-0 rounded-lg bg-cyan-500 px-3.5 py-2 text-xs font-semibold text-slate-950 hover:bg-cyan-400 disabled:opacity-50"
                      >
                        Record
                      </button>
                    </div>
                  </form>
                )}

                {meterReadings.length === 0 ? (
                  <p className="text-xs text-slate-400">No meter readings recorded for this asset yet.</p>
                ) : (
                  <div className="divide-y divide-slate-800 rounded-lg border border-slate-800 bg-slate-950/50">
                    {meterReadings.map((r) => (
                      <div key={r.id} className="flex flex-wrap justify-between gap-2 px-3 py-2 text-xs">
                        <span>
                          <strong>{r.readingKind}</strong> {r.rawValue} ({r.unit}) &rarr; Cumulative:{" "}
                          <strong>{r.cumulativeTotal}</strong> (Epoch {r.epoch})
                        </span>
                        <span className="text-slate-400">{new Date(r.recordedAtUtc).toLocaleString()}</span>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            )}

            <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-5">
              <h2 className="text-sm font-semibold uppercase tracking-wider text-slate-300">
                Generated Occurrence History
              </h2>
              {occurrences.length === 0 ? (
                <p className="mt-3 text-sm text-slate-400">No occurrences generated yet.</p>
              ) : (
                <div className="mt-3 divide-y divide-slate-800">
                  {occurrences.map((occ) => (
                    <div key={occ.id} className="flex flex-wrap items-center justify-between gap-3 py-2.5 text-sm">
                      <div>
                        <span className="font-mono text-xs text-slate-400">#{occ.sequenceNumber}</span>{" "}
                        <span className="font-medium text-white">{occ.occurrenceKey}</span>{" "}
                        <span className="rounded border border-slate-700 bg-slate-800 px-2 py-0.5 text-xs text-slate-300">
                          {occ.status}
                        </span>
                        {occ.failureReason && (
                          <div className="mt-1 text-xs text-rose-300">{occ.failureReason}</div>
                        )}
                      </div>
                      <div className="flex items-center gap-3 text-xs">
                        <span className="text-slate-400">
                          Due: {new Date(occ.scheduledDueAtUtc).toLocaleString()}
                        </span>
                        {occ.generatedWorkOrderId && (
                          <Link
                            href={`/work-orders/${occ.generatedWorkOrderId}`}
                            className="rounded border border-cyan-500/40 bg-cyan-500/10 px-2.5 py-1 font-medium text-cyan-300 hover:bg-cyan-500/20"
                          >
                            View Work Order
                          </Link>
                        )}
                      </div>
                    </div>
                  ))}
                </div>
              )}
            </div>
          </>
        )}
      </div>
    </AuthGuard>
  );
}
