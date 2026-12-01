"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import { useTranslations } from "next-intl";
import { apiJson, formatApiError } from "@/lib/api-client";
import type { AttendanceRecord, AttendanceSession, AttendanceSummary, StaffAttendanceRecord } from "@/lib/attendance-types";
import type { StaffMember } from "@/lib/staff-types";
import type { ClassSection, GradeLevel, Subject } from "@/lib/structure-types";
import type { Paged, StudentSummary } from "@/lib/students-types";
import { Button, ErrorBanner, LoadingBlock, PageHeader, SelectField, TextField } from "@/components/ui";

type Status = "Present" | "Absent" | "Late" | "Excused";
const STATUSES: Status[] = ["Present", "Absent", "Late", "Excused"];

type RosterRow = {
  studentId: string;
  name: string;
  status: Status;
  minutesLate: string;
  reason: string;
  note: string;
  correctionReason: string;
  existingRecordId?: string;
  existingStatus?: Status;
};

export default function AttendancePage() {
  const t = useTranslations("attendance");
  const tc = useTranslations("structure.common");
  const ts = useTranslations("students.common");
  const [sections, setSections] = useState<ClassSection[]>([]);
  const [gradeLevels, setGradeLevels] = useState<GradeLevel[]>([]);
  const [subjects, setSubjects] = useState<Subject[]>([]);
  const [staff, setStaff] = useState<StaffMember[]>([]);
  const [sessions, setSessions] = useState<AttendanceSession[]>([]);
  const [selectedSectionId, setSelectedSectionId] = useState("");
  const [date, setDate] = useState(() => new Date().toISOString().slice(0, 10));
  const [sessionType, setSessionType] = useState<"Daily" | "Period">("Daily");
  const [periodNumber, setPeriodNumber] = useState("1");
  const [subjectId, setSubjectId] = useState("");
  const [takenByStaffId, setTakenByStaffId] = useState("");
  const [activeSessionId, setActiveSessionId] = useState<string | null>(null);
  const [roster, setRoster] = useState<RosterRow[]>([]);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [summaryStudentId, setSummaryStudentId] = useState("");
  const [summaryFrom, setSummaryFrom] = useState(() => new Date(Date.now() - 30 * 86400000).toISOString().slice(0, 10));
  const [summaryTo, setSummaryTo] = useState(() => new Date().toISOString().slice(0, 10));
  const [summary, setSummary] = useState<AttendanceSummary | null>(null);
  const [staffDate, setStaffDate] = useState(() => new Date().toISOString().slice(0, 10));
  const [staffRows, setStaffRows] = useState<Array<{ staffMemberId: string; name: string; status: Status; note: string }>>([]);
  const [staffList, setStaffList] = useState<StaffAttendanceRecord[]>([]);

  const gradeName = useCallback((id: string) => {
    const g = gradeLevels.find((x) => x.id === id);
    return g ? `${g.nameEn} / ${g.nameAr}` : id.slice(0, 8);
  }, [gradeLevels]);

  const sectionLabel = useCallback((s: ClassSection) => `${gradeName(s.gradeLevelId)} - ${s.name}`, [gradeName]);

  const loadRefs = useCallback(async () => {
    setLoadError(null);
    try {
      const [sec, grades, subs, staffListRes] = await Promise.all([
        apiJson<ClassSection[]>("/api/sections"),
        apiJson<GradeLevel[]>("/api/grade-levels"),
        apiJson<Subject[]>("/api/subjects"),
        apiJson<Paged<StaffMember>>("/api/staff?page=1&pageSize=100")
      ]);
      setSections(sec);
      setGradeLevels(grades);
      setSubjects(subs.filter((s) => s.isActive));
      setStaff(staffListRes.items);
      if (!selectedSectionId && sec.length > 0) setSelectedSectionId(sec[0].id);
      if (!takenByStaffId && staffListRes.items.length > 0) setTakenByStaffId(staffListRes.items[0].id);
      if (!subjectId && subs.length > 0) setSubjectId(subs.find((s) => s.isActive)?.id ?? "");
      setStaffRows(staffListRes.items.map((m) => ({
        staffMemberId: m.id,
        name: `${m.firstNameEn} ${m.lastNameEn}`,
        status: "Present" as Status,
        note: ""
      })));
    } catch (e) {
      setLoadError(formatApiError(t, e));
    } finally {
      setLoading(false);
    }
  }, [selectedSectionId, subjectId, t, takenByStaffId]);

  const loadSessions = useCallback(async () => {
    if (!selectedSectionId) { setSessions([]); return; }
    try {
      const list = await apiJson<AttendanceSession[]>(
        `/api/attendance/sessions?classSectionId=${selectedSectionId}&from=${date}&to=${date}`
      );
      setSessions(list);
    } catch (e) {
      setActionError(formatApiError(t, e));
    }
  }, [date, selectedSectionId, t]);

  useEffect(() => { void loadRefs(); }, [loadRefs]);
  useEffect(() => { void loadSessions(); }, [loadSessions]);

  const openSession = async (session: AttendanceSession) => {
    setActionError(null);
    setMessage(null);
    setActiveSessionId(session.id);
    try {
      const [records, students] = await Promise.all([
        apiJson<AttendanceRecord[]>(`/api/attendance/sessions/${session.id}/records`),
        apiJson<Paged<StudentSummary>>(`/api/students?sectionId=${session.classSectionId}&page=1&pageSize=200`)
      ]);
      const byStudent = new Map(records.map((r) => [r.studentId, r]));
      setRoster(students.items.map((s) => {
        const r = byStudent.get(s.id);
        return {
          studentId: s.id,
          name: `${s.firstNameEn} ${s.lastNameEn} (${s.studentNumber})`,
          status: (r?.status as Status) ?? "Present",
          minutesLate: r?.minutesLate?.toString() ?? "",
          reason: r?.reason ?? "",
          note: "",
          correctionReason: "",
          existingRecordId: r?.id,
          existingStatus: r?.status as Status | undefined
        };
      }));
      if (!summaryStudentId && students.items.length > 0) setSummaryStudentId(students.items[0].id);
    } catch (e) {
      setActionError(formatApiError(t, e));
    }
  };

  const createSession = async () => {
    setActionError(null);
    setMessage(null);
    try {
      const session = await apiJson<AttendanceSession>("/api/attendance/sessions", {
        method: "POST",
        body: JSON.stringify({
          classSectionId: selectedSectionId,
          attendanceDate: date,
          sessionType,
          periodNumber: sessionType === "Period" ? Number(periodNumber) : null,
          subjectId: sessionType === "Period" ? subjectId : null,
          takenByStaffId
        })
      });
      setMessage(t("sessionCreated"));
      await loadSessions();
      await openSession(session);
    } catch (e) {
      setActionError(formatApiError(t, e));
    }
  };

  const submitRoster = async () => {
    if (!activeSessionId) return;
    setSaving(true);
    setActionError(null);
    setMessage(null);
    try {
      await apiJson<number>(`/api/attendance/sessions/${activeSessionId}/records`, {
        method: "POST",
        body: JSON.stringify({
          entries: roster.map((r) => ({
            studentId: r.studentId,
            status: r.status,
            minutesLate: r.minutesLate ? Number(r.minutesLate) : null,
            reason: r.reason || null,
            note: r.note || null,
            correctionReason: r.existingRecordId && r.existingStatus !== r.status ? (r.correctionReason || r.reason || "Updated") : null
          }))
        })
      });
      setMessage(t("attendanceSaved"));
      const active = sessions.find((s) => s.id === activeSessionId);
      if (active) await openSession(active);
    } catch (e) {
      setActionError(formatApiError(t, e));
    } finally {
      setSaving(false);
    }
  };

  const correctRecord = async (row: RosterRow) => {
    if (!row.existingRecordId) return;
    setActionError(null);
    setMessage(null);
    try {
      await apiJson<AttendanceRecord>(`/api/attendance/records/${row.existingRecordId}/correct`, {
        method: "POST",
        body: JSON.stringify({
          status: row.status,
          minutesLate: row.minutesLate ? Number(row.minutesLate) : null,
          reason: row.correctionReason || row.reason || "Corrected"
        })
      });
      setMessage(t("correctionSaved"));
      const active = sessions.find((s) => s.id === activeSessionId);
      if (active) await openSession(active);
    } catch (e) {
      setActionError(formatApiError(t, e));
    }
  };

  const loadSummary = async () => {
    if (!summaryStudentId) return;
    setActionError(null);
    try {
      const s = await apiJson<AttendanceSummary>(
        `/api/attendance/students/${summaryStudentId}/summary?from=${summaryFrom}&to=${summaryTo}`
      );
      setSummary(s);
    } catch (e) {
      setActionError(formatApiError(t, e));
    }
  };

  const submitStaffAttendance = async () => {
    setActionError(null);
    setMessage(null);
    try {
      await apiJson<number>("/api/attendance/staff", {
        method: "POST",
        body: JSON.stringify({
          attendanceDate: staffDate,
          entries: staffRows.map((r) => ({ staffMemberId: r.staffMemberId, status: r.status, note: r.note || null }))
        })
      });
      setMessage(t("staffSaved"));
      const list = await apiJson<StaffAttendanceRecord[]>(`/api/attendance/staff?from=${staffDate}&to=${staffDate}`);
      setStaffList(list);
    } catch (e) {
      setActionError(formatApiError(t, e));
    }
  };

  const loadStaffAttendance = async () => {
    try {
      const list = await apiJson<StaffAttendanceRecord[]>(`/api/attendance/staff?from=${staffDate}&to=${staffDate}`);
      setStaffList(list);
    } catch (e) {
      setActionError(formatApiError(t, e));
    }
  };

  useEffect(() => { if (!loading) void loadStaffAttendance(); }, [loading, staffDate]); // eslint-disable-line react-hooks/exhaustive-deps

  const activeSession = useMemo(() => sessions.find((s) => s.id === activeSessionId) ?? null, [activeSessionId, sessions]);

  return (
    <div className="space-y-6">
      <PageHeader title={t("title")} description={t("description")} />
      {loadError ? <ErrorBanner message={loadError} /> : null}
      {actionError ? <ErrorBanner message={actionError} /> : null}
      {message ? <div className="rounded-lg border border-emerald-200 bg-emerald-50 px-3 py-2 text-sm text-emerald-700">{message}</div> : null}
      {loading ? <LoadingBlock message={tc("loading")} /> : (
        <>
          <section className="rounded-xl border border-slate-200 bg-white p-5 space-y-4">
            <h2 className="text-lg font-semibold">{t("createSession")}</h2>
            <div className="grid grid-cols-1 gap-3 md:grid-cols-3">
              <SelectField label={t("selectSection")} value={selectedSectionId} onChange={(e) => setSelectedSectionId(e.target.value)}>
                {sections.map((s) => <option key={s.id} value={s.id}>{sectionLabel(s)}</option>)}
              </SelectField>
              <TextField label={t("date")} type="date" value={date} onChange={(e) => setDate(e.target.value)} />
              <SelectField label={t("sessionType")} value={sessionType} onChange={(e) => setSessionType(e.target.value as "Daily" | "Period")}>
                <option value="Daily">{t("daily")}</option>
                <option value="Period">{t("period")}</option>
              </SelectField>
              {sessionType === "Period" ? (
                <>
                  <TextField label={t("periodNumber")} type="number" min={1} max={12} value={periodNumber} onChange={(e) => setPeriodNumber(e.target.value)} />
                  <SelectField label={t("subject")} value={subjectId} onChange={(e) => setSubjectId(e.target.value)}>
                    {subjects.map((s) => <option key={s.id} value={s.id}>{s.nameEn}</option>)}
                  </SelectField>
                </>
              ) : <div />}
              <SelectField label={t("teacher")} value={takenByStaffId} onChange={(e) => setTakenByStaffId(e.target.value)}>
                {staff.map((s) => <option key={s.id} value={s.id}>{s.firstNameEn} {s.lastNameEn}</option>)}
              </SelectField>
            </div>
            <div className="flex justify-end"><Button type="button" onClick={() => void createSession()}>{t("createSession")}</Button></div>

            <h3 className="font-medium text-slate-700">{t("sessions")}</h3>
            {sessions.length === 0 ? <p className="text-sm text-slate-500">{t("noSessions")}</p> : (
              <div className="flex flex-wrap gap-2">
                {sessions.map((s) => (
                  <button key={s.id} type="button" onClick={() => void openSession(s)}
                    className={`rounded-lg border px-3 py-2 text-sm ${activeSessionId === s.id ? "border-slate-900 bg-slate-900 text-white" : "border-slate-200 bg-slate-50 hover:border-slate-400"}`}>
                    {s.sessionType === "Daily" ? t("daily") : `${t("period")} ${s.periodNumber ?? ""}`}
                  </button>
                ))}
              </div>
            )}
          </section>

          {activeSession ? (
            <section className="rounded-xl border border-slate-200 bg-white p-5 space-y-4">
              <h2 className="text-lg font-semibold">{t("takeAttendance")}</h2>
              {roster.length === 0 ? <p className="text-sm text-slate-500">{t("noStudents")}</p> : (
                <div className="overflow-x-auto">
                  <table className="min-w-full text-sm">
                    <thead><tr className="border-b text-left text-slate-500">
                      <th className="py-2 pr-3">{t("student")}</th>
                      <th className="py-2 pr-3">{t("status")}</th>
                      <th className="py-2 pr-3">{t("minutesLate")}</th>
                      <th className="py-2 pr-3">{t("reason")}</th>
                      <th className="py-2 pr-3">{t("correctionReason")}</th>
                      <th className="py-2">{tc("actions")}</th>
                    </tr></thead>
                    <tbody>
                      {roster.map((row, i) => (
                        <tr key={row.studentId} className="border-b last:border-0 align-top">
                          <td className="py-2 pr-3 font-medium text-slate-800">{row.name}</td>
                          <td className="py-2 pr-3">
                            <select className="rounded-md border border-slate-300 px-2 py-1" value={row.status}
                              onChange={(e) => setRoster((prev) => prev.map((r, idx) => idx === i ? { ...r, status: e.target.value as Status } : r))}>
                              {STATUSES.map((s) => <option key={s} value={s}>{t(s === "Present" ? "present" : s === "Absent" ? "absent" : s === "Late" ? "late" : "excused")}</option>)}
                            </select>
                          </td>
                          <td className="py-2 pr-3"><input className="w-24 rounded-md border border-slate-300 px-2 py-1" type="number" min={0} value={row.minutesLate}
                            onChange={(e) => setRoster((prev) => prev.map((r, idx) => idx === i ? { ...r, minutesLate: e.target.value } : r))} /></td>
                          <td className="py-2 pr-3"><input className="w-40 rounded-md border border-slate-300 px-2 py-1" value={row.reason}
                            onChange={(e) => setRoster((prev) => prev.map((r, idx) => idx === i ? { ...r, reason: e.target.value } : r))} /></td>
                          <td className="py-2 pr-3"><input className="w-44 rounded-md border border-slate-300 px-2 py-1" value={row.correctionReason}
                            placeholder={row.existingRecordId ? t("correctionReason") : ""}
                            onChange={(e) => setRoster((prev) => prev.map((r, idx) => idx === i ? { ...r, correctionReason: e.target.value } : r))} /></td>
                          <td className="py-2">
                            {row.existingRecordId ? <Button type="button" variant="secondary" onClick={() => void correctRecord(row)}>{t("correct")}</Button> : null}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
              <div className="flex justify-end"><Button type="button" disabled={saving || roster.length === 0} onClick={() => void submitRoster()}>{t("submitAttendance")}</Button></div>
            </section>
          ) : null}

          <section className="rounded-xl border border-slate-200 bg-white p-5 space-y-4">
            <h2 className="text-lg font-semibold">{t("summary")}</h2>
            <div className="grid grid-cols-1 gap-3 md:grid-cols-4">
              <SelectField label={t("student")} value={summaryStudentId} onChange={(e) => setSummaryStudentId(e.target.value)}>
                <option value="">--</option>
                {roster.map((r) => <option key={r.studentId} value={r.studentId}>{r.name}</option>)}
              </SelectField>
              <TextField label={t("summaryFrom")} type="date" value={summaryFrom} onChange={(e) => setSummaryFrom(e.target.value)} />
              <TextField label={t("summaryTo")} type="date" value={summaryTo} onChange={(e) => setSummaryTo(e.target.value)} />
              <div className="flex items-end"><Button type="button" onClick={() => void loadSummary()}>{t("loadSummary")}</Button></div>
            </div>
            {summary ? (
              <div className="grid grid-cols-2 gap-3 sm:grid-cols-5 text-sm">
                <div className="rounded-lg bg-emerald-50 p-3"><div className="text-emerald-700">{t("present")}</div><div className="text-xl font-semibold">{summary.present}</div></div>
                <div className="rounded-lg bg-rose-50 p-3"><div className="text-rose-700">{t("absent")}</div><div className="text-xl font-semibold">{summary.absent}</div></div>
                <div className="rounded-lg bg-amber-50 p-3"><div className="text-amber-700">{t("late")}</div><div className="text-xl font-semibold">{summary.late}</div></div>
                <div className="rounded-lg bg-sky-50 p-3"><div className="text-sky-700">{t("excused")}</div><div className="text-xl font-semibold">{summary.excused}</div></div>
                <div className="rounded-lg bg-slate-100 p-3"><div className="text-slate-700">{t("total")}</div><div className="text-xl font-semibold">{summary.total}</div></div>
              </div>
            ) : null}
          </section>

          <section className="rounded-xl border border-slate-200 bg-white p-5 space-y-4">
            <h2 className="text-lg font-semibold">{t("staffAttendance")}</h2>
            <div className="grid grid-cols-1 gap-3 md:grid-cols-3">
              <TextField label={t("date")} type="date" value={staffDate} onChange={(e) => setStaffDate(e.target.value)} />
              <div className="flex items-end"><Button type="button" variant="secondary" onClick={() => void loadStaffAttendance()}>{tc("refresh")}</Button></div>
            </div>
            <div className="overflow-x-auto">
              <table className="min-w-full text-sm">
                <thead><tr className="border-b text-left text-slate-500"><th className="py-2 pr-3">{t("teacher")}</th><th className="py-2 pr-3">{t("status")}</th><th className="py-2">{t("note")}</th></tr></thead>
                <tbody>
                  {staffRows.map((row, i) => (
                    <tr key={row.staffMemberId} className="border-b last:border-0">
                      <td className="py-2 pr-3 font-medium text-slate-800">{row.name}</td>
                      <td className="py-2 pr-3">
                        <select className="rounded-md border border-slate-300 px-2 py-1" value={row.status}
                          onChange={(e) => setStaffRows((prev) => prev.map((r, idx) => idx === i ? { ...r, status: e.target.value as Status } : r))}>
                          {STATUSES.map((s) => <option key={s} value={s}>{t(s === "Present" ? "present" : s === "Absent" ? "absent" : s === "Late" ? "late" : "excused")}</option>)}
                        </select>
                      </td>
                      <td className="py-2"><input className="w-full rounded-md border border-slate-300 px-2 py-1" value={row.note}
                        onChange={(e) => setStaffRows((prev) => prev.map((r, idx) => idx === i ? { ...r, note: e.target.value } : r))} /></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <div className="flex justify-end"><Button type="button" onClick={() => void submitStaffAttendance()}>{t("saveStaffAttendance")}</Button></div>
            {staffList.length > 0 ? (
              <div className="text-xs text-slate-500">{staffList.map((r) => `${r.displayName}: ${r.status}`).join(" · ")}</div>
            ) : null}
          </section>
        </>
      )}
    </div>
  );
}
