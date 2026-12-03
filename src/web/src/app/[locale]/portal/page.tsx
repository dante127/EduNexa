"use client";

import { useEffect, useMemo, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { apiJson, formatApiError } from "@/lib/api-client";
import {
  Button,
  CheckboxField,
  EmptyState,
  ErrorBanner,
  LoadingBlock,
  PageHeader,
  StatusBadge,
  statusTone
} from "@/components/ui";

type Tab = "overview" | "attendance" | "grades" | "timetable" | "homework" | "finance" | "announcements";

type Child = {
  studentId: string;
  studentNumber: string;
  firstNameEn: string;
  lastNameEn: string;
  firstNameAr: string;
  lastNameAr: string;
  photoPath: string | null;
  academicYearId: string | null;
  gradeLevelId: string | null;
  classSectionId: string | null;
  gradeNameEn: string | null;
  gradeNameAr: string | null;
  sectionName: string | null;
};

type AttendanceRow = {
  date: string;
  status: string;
  minutesLate: number | null;
  reason: string | null;
  note: string | null;
};

type AttendancePayload = {
  studentId: string;
  from: string;
  to: string;
  present: number;
  absent: number;
  late: number;
  excused: number;
  total: number;
  rows: AttendanceRow[];
};

type GradeRow = {
  academicTermId: string;
  termName: string;
  subjectId: string;
  subjectCode: string;
  subjectNameEn: string;
  subjectNameAr: string;
  average: number;
  outcome: string;
  version: number;
};

type TimetableRow = {
  dayOfWeek: number;
  startTime: string;
  endTime: string;
  subjectCode: string;
  subjectNameEn: string;
  subjectNameAr: string;
  teacherNameEn: string;
  teacherNameAr: string;
  classroomName: string;
};

type HomeworkRow = {
  id: string;
  subjectNameEn: string;
  subjectNameAr: string;
  titleEn: string;
  titleAr: string;
  instructionsEn: string;
  instructionsAr: string;
  assignedOn: string;
  dueOn: string;
  submissionStatus: string | null;
  feedback: string | null;
  score: number | null;
};

type InvoiceRow = {
  id: string;
  number: string;
  issueDate: string;
  dueDate: string;
  status: string;
  total: number;
  paidAmount: number;
  balance: number;
};

type PaymentRow = {
  reference: string;
  amount: number;
  method: string;
  receivedDate: string;
  status: string;
  unallocatedAmount: number;
};

type FinancePayload = {
  studentId: string;
  totalCharged: number;
  totalDiscounts: number;
  totalPaid: number;
  creditBalance: number;
  balance: number;
  invoices: InvoiceRow[];
  payments: PaymentRow[];
};

type AnnouncementRow = {
  id: string;
  titleEn: string;
  titleAr: string;
  bodyEn: string;
  bodyAr: string;
  publishAt: string | null;
  createdAt: string;
};

type NotificationRow = {
  id: string;
  kind: string;
  titleEn: string;
  titleAr: string;
  bodyEn: string;
  bodyAr: string;
  linkPath: string | null;
  createdAt: string;
  isRead: boolean;
};

type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

type Preferences = {
  preferredLocale: string;
  emailEnabled: boolean;
  inAppEnabled: boolean;
  absenceAlerts: boolean;
  gradeAlerts: boolean;
  financeAlerts: boolean;
  announcementAlerts: boolean;
};

const DAYS_AR = ["الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت"];
const DAYS_EN = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

export default function PortalPage() {
  const t = useTranslations("portal");
  const tCommon = useTranslations("portal.common");
  const locale = useLocale();
  const isArabic = locale === "ar";

  const [tab, setTab] = useState<Tab>("overview");
  const [children, setChildren] = useState<Child[]>([]);
  const [childId, setChildId] = useState<string>("");
  const [status, setStatus] = useState<"loading" | "ready" | "error">("loading");
  const [error, setError] = useState<string | null>(null);

  const [attendance, setAttendance] = useState<AttendancePayload | null>(null);
  const [grades, setGrades] = useState<GradeRow[]>([]);
  const [timetable, setTimetable] = useState<TimetableRow[]>([]);
  const [homework, setHomework] = useState<HomeworkRow[]>([]);
  const [finance, setFinance] = useState<FinancePayload | null>(null);
  const [announcements, setAnnouncements] = useState<AnnouncementRow[]>([]);
  const [notifications, setNotifications] = useState<NotificationRow[]>([]);
  const [preferences, setPreferences] = useState<Preferences | null>(null);

  useEffect(() => {
    let cancelled = false;

    (async () => {
      try {
        const list = await apiJson<Child[]>("/api/portal/children");
        if (cancelled) return;
        setChildren(list);
        setChildId(list[0]?.studentId ?? "");
        setStatus("ready");
      } catch (caught) {
        if (cancelled) return;
        setError(formatApiError(t, caught));
        setStatus("error");
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [t]);

  useEffect(() => {
    let cancelled = false;

    (async () => {
      try {
        const [announcementList, notificationPage, preferencePayload] = await Promise.all([
          apiJson<AnnouncementRow[]>("/api/announcements/mine"),
          apiJson<Paged<NotificationRow>>("/api/notifications?page=1&pageSize=50"),
          apiJson<Preferences>("/api/notification-preferences")
        ]);
        if (cancelled) return;
        setAnnouncements(announcementList);
        setNotifications(notificationPage.items);
        setPreferences(preferencePayload);
      } catch (caught) {
        if (!cancelled) setError(formatApiError(t, caught));
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [t]);

  useEffect(() => {
    if (!childId) return;
    let cancelled = false;

    (async () => {
      try {
        const [attendancePayload, gradeRows, timetablePayload, homeworkPayload, financePayload] =
          await Promise.all([
            apiJson<AttendancePayload>(`/api/portal/students/${childId}/attendance`),
            apiJson<GradeRow[]>(`/api/portal/students/${childId}/grades`),
            apiJson<TimetableRow[]>(`/api/portal/students/${childId}/timetable`),
            apiJson<HomeworkRow[]>(`/api/portal/students/${childId}/homework?includePast=true`),
            apiJson<FinancePayload>(`/api/portal/students/${childId}/finance`)
          ]);
        if (cancelled) return;
        setAttendance(attendancePayload);
        setGrades(gradeRows);
        setTimetable(timetablePayload);
        setHomework(homeworkPayload);
        setFinance(financePayload);
      } catch (caught) {
        if (!cancelled) setError(formatApiError(t, caught));
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [childId, t]);

  const child = useMemo(() => children.find((item) => item.studentId === childId) ?? null, [children, childId]);

  // The API returns one row per subject; the term card is assembled here so the portal can
  // show a per-term average without a second round trip.
  const termGroups = useMemo(() => {
    const map = new Map<string, { termId: string; termName: string; rows: GradeRow[] }>();
    for (const row of grades) {
      const existing = map.get(row.academicTermId);
      if (existing) {
        existing.rows.push(row);
      } else {
        map.set(row.academicTermId, {
          termId: row.academicTermId,
          termName: row.termName,
          rows: [row]
        });
      }
    }

    return [...map.values()].map((group) => ({
      ...group,
      overall:
        group.rows.length === 0
          ? 0
          : group.rows.reduce((sum, row) => sum + row.average, 0) / group.rows.length
    }));
  }, [grades]);

  const unreadCount = notifications.filter((item) => !item.isRead).length;
  const pendingHomework = homework.filter(
    (item) => !item.submissionStatus || item.submissionStatus === "Missing"
  ).length;

  const markRead = async (id: string) => {
    try {
      await apiJson(`/api/notifications/${id}/read`, { method: "POST" });
      setNotifications((current) =>
        current.map((item) => (item.id === id ? { ...item, isRead: true } : item))
      );
    } catch (caught) {
      setError(formatApiError(t, caught));
    }
  };

  const markAllRead = async () => {
    try {
      await apiJson("/api/notifications/read-all", { method: "POST" });
      setNotifications((current) => current.map((item) => ({ ...item, isRead: true })));
    } catch (caught) {
      setError(formatApiError(t, caught));
    }
  };

  const savePreferences = async () => {
    if (!preferences) return;
    try {
      const saved = await apiJson<Preferences>("/api/notification-preferences", {
        method: "PUT",
        body: JSON.stringify(preferences)
      });
      setPreferences(saved);
    } catch (caught) {
      setError(formatApiError(t, caught));
    }
  };

  if (status === "loading") {
    return (
      <main className="mx-auto max-w-5xl px-4 py-10">
        <LoadingBlock message={tCommon("loading")} />
      </main>
    );
  }

  if (status === "error") {
    return (
      <main className="mx-auto max-w-5xl px-4 py-10">
        <ErrorBanner message={error ?? tCommon("error")} />
      </main>
    );
  }

  if (children.length === 0) {
    return (
      <main className="mx-auto max-w-5xl px-4 py-10">
        <PageHeader title={t("title")} description={t("description")} />
        <EmptyState message={t("noChildren")} />
      </main>
    );
  }

  return (
    <main className="mx-auto max-w-5xl px-4 py-10">
      <PageHeader
        title={t("title")}
        description={t("description")}
        actions={
          <div className="flex items-center gap-2">
            {unreadCount > 0 ? (
              <span className="rounded-full bg-emerald-100 px-2.5 py-1 text-xs font-medium text-emerald-800">
                {t("unreadCount", { count: unreadCount })}
              </span>
            ) : null}
            <Button variant="secondary" onClick={markAllRead}>
              {t("markAllRead")}
            </Button>
          </div>
        }
      />

      {error ? <ErrorBanner message={error} /> : null}

      <div className="mt-4 flex flex-wrap items-end gap-4">
        <label className="block">
          <span className="mb-1 block text-sm font-medium text-slate-700">{t("child")}</span>
          <select
            value={childId}
            onChange={(event) => setChildId(event.target.value)}
            className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm"
          >
            {children.map((item) => (
              <option key={item.studentId} value={item.studentId}>
                {isArabic
                  ? `${item.firstNameAr} ${item.lastNameAr} — ${item.gradeNameAr ?? ""} ${item.sectionName ?? ""}`
                  : `${item.firstNameEn} ${item.lastNameEn} — ${item.gradeNameEn ?? ""} ${item.sectionName ?? ""}`}
              </option>
            ))}
          </select>
        </label>

        {child ? (
          <div className="text-sm text-slate-600">
            <span className="font-medium">{t("studentNumber")}:</span> {child.studentNumber}
          </div>
        ) : null}
      </div>

      <nav className="mt-6 flex flex-wrap gap-2 border-b border-slate-200 pb-2">
        {(
          [
            ["overview", t("tabs.overview")],
            ["attendance", t("tabs.attendance")],
            ["grades", t("tabs.grades")],
            ["timetable", t("tabs.timetable")],
            ["homework", t("tabs.homework")],
            ["finance", t("tabs.finance")],
            ["announcements", t("tabs.announcements")]
          ] as [Tab, string][]
        ).map(([key, label]) => (
          <button
            key={key}
            onClick={() => setTab(key)}
            className={`rounded-lg px-3 py-1.5 text-sm font-medium ${
              tab === key ? "bg-slate-900 text-white" : "text-slate-600 hover:bg-slate-100"
            }`}
          >
            {label}
          </button>
        ))}
      </nav>

      <div className="mt-6">
        {tab === "overview" ? (
          <div className="grid gap-4 sm:grid-cols-3">
            <SummaryCard
              label={t("summary.attendance")}
              value={attendance ? `${attendance.present}/${attendance.total}` : "—"}
              hint={attendance ? t("summary.absences", { count: attendance.absent }) : ""}
            />
            <SummaryCard
              label={t("summary.balance")}
              value={finance ? finance.balance.toFixed(2) : "—"}
              hint={finance ? t("summary.credit", { amount: finance.creditBalance.toFixed(2) }) : ""}
            />
            <SummaryCard
              label={t("summary.homework")}
              value={`${pendingHomework}`}
              hint={t("summary.pending")}
            />
          </div>
        ) : null}

        {tab === "attendance" ? (
          <section>
            {!attendance ? (
              <LoadingBlock message={tCommon("loading")} />
            ) : (
              <>
                <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
                  <Counter label={t("attendance.present")} value={attendance.present} />
                  <Counter label={t("attendance.absent")} value={attendance.absent} tone="danger" />
                  <Counter label={t("attendance.late")} value={attendance.late} tone="planned" />
                  <Counter label={t("attendance.excused")} value={attendance.excused} />
                </div>
                <div className="mt-4 overflow-hidden rounded-xl border border-slate-200 bg-white">
                  <table className="w-full text-sm">
                    <thead className="bg-slate-50 text-slate-600">
                      <tr>
                        <th className="px-4 py-2 text-start font-medium">{t("attendance.date")}</th>
                        <th className="px-4 py-2 text-start font-medium">{t("attendance.status")}</th>
                        <th className="px-4 py-2 text-start font-medium">{t("attendance.reason")}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {attendance.rows.length === 0 ? (
                        <tr>
                          <td colSpan={3} className="px-4 py-6 text-center text-slate-500">
                            {t("attendance.empty")}
                          </td>
                        </tr>
                      ) : (
                        attendance.rows.map((row, index) => (
                          <tr key={`${row.date}-${index}`} className="border-t border-slate-100">
                            <td className="px-4 py-2">{row.date}</td>
                            <td className="px-4 py-2">
                              <StatusBadge
                                tone={row.status === "Absent" ? "danger" : statusTone(row.status)}
                                label={t(`attendance.statuses.${row.status}`)}
                              />
                            </td>
                            <td className="px-4 py-2 text-slate-600">{row.reason ?? "—"}</td>
                          </tr>
                        ))
                      )}
                    </tbody>
                  </table>
                </div>
              </>
            )}
          </section>
        ) : null}

        {tab === "grades" ? (
          <section>
            {termGroups.length === 0 ? (
              <EmptyState message={t("grades.empty")} />
            ) : (
              <div className="space-y-6">
                {termGroups.map((term) => (
                  <div key={term.termId} className="rounded-xl border border-slate-200 bg-white p-5">
                    <div className="flex items-center justify-between">
                      <h3 className="font-semibold">{term.termName}</h3>
                      <div className="text-sm text-slate-600">
                        {t("grades.average")}:{" "}
                        <span className="font-semibold">{term.overall.toFixed(2)}</span>
                      </div>
                    </div>
                    <table className="mt-3 w-full text-sm">
                      <thead className="text-slate-500">
                        <tr>
                          <th className="py-1 text-start font-medium">{t("grades.subject")}</th>
                          <th className="py-1 text-start font-medium">{t("grades.average")}</th>
                          <th className="py-1 text-start font-medium">{t("grades.outcome")}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {term.rows.map((subject) => (
                          <tr key={`${subject.subjectId}-${subject.version}`} className="border-t border-slate-100">
                            <td className="py-2">
                              {isArabic ? subject.subjectNameAr : subject.subjectNameEn}
                            </td>
                            <td className="py-2">{subject.average.toFixed(2)}</td>
                            <td className="py-2">
                              <StatusBadge
                                tone={subject.outcome === "Pass" ? "active" : "danger"}
                                label={t(`grades.outcomes.${subject.outcome}`)}
                              />
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                ))}
              </div>
            )}
          </section>
        ) : null}

        {tab === "timetable" ? (
          <section>
            {timetable.length === 0 ? (
              <EmptyState message={t("timetable.empty")} />
            ) : (
              <div className="overflow-hidden rounded-xl border border-slate-200 bg-white">
                <table className="w-full text-sm">
                  <thead className="bg-slate-50 text-slate-600">
                    <tr>
                      <th className="px-4 py-2 text-start font-medium">{t("timetable.day")}</th>
                      <th className="px-4 py-2 text-start font-medium">{t("timetable.time")}</th>
                      <th className="px-4 py-2 text-start font-medium">{t("timetable.subject")}</th>
                      <th className="px-4 py-2 text-start font-medium">{t("timetable.teacher")}</th>
                      <th className="px-4 py-2 text-start font-medium">{t("timetable.room")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {[...timetable]
                      .sort((a, b) => a.dayOfWeek - b.dayOfWeek || a.startTime.localeCompare(b.startTime))
                      .map((row, index) => (
                        <tr key={`${row.dayOfWeek}-${row.startTime}-${index}`} className="border-t border-slate-100">
                          <td className="px-4 py-2">
                            {isArabic ? DAYS_AR[row.dayOfWeek] : DAYS_EN[row.dayOfWeek]}
                          </td>
                          <td className="px-4 py-2">
                            {row.startTime} – {row.endTime}
                          </td>
                          <td className="px-4 py-2">{isArabic ? row.subjectNameAr : row.subjectNameEn}</td>
                          <td className="px-4 py-2">{isArabic ? row.teacherNameAr : row.teacherNameEn}</td>
                          <td className="px-4 py-2">{row.classroomName}</td>
                        </tr>
                      ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>
        ) : null}

        {tab === "homework" ? (
          <section>
            {homework.length === 0 ? (
              <EmptyState message={t("homework.empty")} />
            ) : (
              <div className="space-y-3">
                {homework.map((item) => (
                  <article key={item.id} className="rounded-xl border border-slate-200 bg-white p-4">
                    <div className="flex flex-wrap items-start justify-between gap-2">
                      <div>
                        <h3 className="font-medium">{isArabic ? item.titleAr : item.titleEn}</h3>
                        <p className="text-xs text-slate-500">
                          {isArabic ? item.subjectNameAr : item.subjectNameEn} · {t("homework.due")}{" "}
                          {item.dueOn}
                        </p>
                      </div>
                      <StatusBadge
                        tone={
                          item.submissionStatus === "Graded"
                            ? "active"
                            : !item.submissionStatus || item.submissionStatus === "Missing"
                              ? "danger"
                              : "planned"
                        }
                        label={t(`homework.statuses.${item.submissionStatus ?? "Pending"}`)}
                      />
                    </div>
                    <p className="mt-2 whitespace-pre-line text-sm text-slate-700">
                      {isArabic ? item.instructionsAr : item.instructionsEn}
                    </p>
                    {item.feedback ? (
                      <p className="mt-2 rounded-lg bg-slate-50 p-2 text-sm text-slate-700">
                        {t("homework.feedback")}: {item.feedback}
                        {item.score !== null ? ` · ${t("homework.score")}: ${item.score}` : ""}
                      </p>
                    ) : null}
                  </article>
                ))}
              </div>
            )}
          </section>
        ) : null}

        {tab === "finance" ? (
          <section>
            {!finance ? (
              <LoadingBlock message={tCommon("loading")} />
            ) : (
              <>
                <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
                  <MoneyStat label={t("finance.charged")} value={finance.totalCharged} />
                  <MoneyStat label={t("finance.discounts")} value={finance.totalDiscounts} />
                  <MoneyStat label={t("finance.paid")} value={finance.totalPaid} />
                  <MoneyStat
                    label={t("finance.balance")}
                    value={finance.balance}
                    tone={finance.balance > 0 ? "danger" : undefined}
                  />
                </div>

                <h3 className="mt-6 text-sm font-semibold uppercase tracking-wide text-slate-500">
                  {t("finance.invoices")}
                </h3>
                <div className="mt-2 overflow-hidden rounded-xl border border-slate-200 bg-white">
                  <table className="w-full text-sm">
                    <thead className="bg-slate-50 text-slate-600">
                      <tr>
                        <th className="px-4 py-2 text-start font-medium">{t("finance.number")}</th>
                        <th className="px-4 py-2 text-start font-medium">{t("finance.dueDate")}</th>
                        <th className="px-4 py-2 text-start font-medium">{t("finance.total")}</th>
                        <th className="px-4 py-2 text-start font-medium">{t("finance.balance")}</th>
                        <th className="px-4 py-2 text-start font-medium">{t("finance.status")}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {finance.invoices.length === 0 ? (
                        <tr>
                          <td colSpan={5} className="px-4 py-6 text-center text-slate-500">
                            {t("finance.empty")}
                          </td>
                        </tr>
                      ) : (
                        finance.invoices.map((invoice) => (
                          <tr key={invoice.id} className="border-t border-slate-100">
                            <td className="px-4 py-2 font-medium">{invoice.number}</td>
                            <td className="px-4 py-2">{invoice.dueDate}</td>
                            <td className="px-4 py-2">{invoice.total.toFixed(2)}</td>
                            <td className="px-4 py-2">{invoice.balance.toFixed(2)}</td>
                            <td className="px-4 py-2">
                              <StatusBadge
                                tone={
                                  invoice.status === "Paid"
                                    ? "active"
                                    : invoice.status === "Void"
                                      ? "closed"
                                      : "planned"
                                }
                                label={t(`finance.statuses.${invoice.status}`)}
                              />
                            </td>
                          </tr>
                        ))
                      )}
                    </tbody>
                  </table>
                </div>

                <h3 className="mt-6 text-sm font-semibold uppercase tracking-wide text-slate-500">
                  {t("finance.payments")}
                </h3>
                <div className="mt-2 overflow-hidden rounded-xl border border-slate-200 bg-white">
                  <table className="w-full text-sm">
                    <thead className="bg-slate-50 text-slate-600">
                      <tr>
                        <th className="px-4 py-2 text-start font-medium">{t("finance.reference")}</th>
                        <th className="px-4 py-2 text-start font-medium">{t("finance.receivedDate")}</th>
                        <th className="px-4 py-2 text-start font-medium">{t("finance.amount")}</th>
                        <th className="px-4 py-2 text-start font-medium">{t("finance.method")}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {finance.payments.length === 0 ? (
                        <tr>
                          <td colSpan={4} className="px-4 py-6 text-center text-slate-500">
                            {t("finance.noPayments")}
                          </td>
                        </tr>
                      ) : (
                        finance.payments.map((payment) => (
                          <tr key={payment.reference} className="border-t border-slate-100">
                            <td className="px-4 py-2 font-medium">{payment.reference}</td>
                            <td className="px-4 py-2">{payment.receivedDate}</td>
                            <td className="px-4 py-2">{payment.amount.toFixed(2)}</td>
                            <td className="px-4 py-2">{t(`finance.methods.${payment.method}`)}</td>
                          </tr>
                        ))
                      )}
                    </tbody>
                  </table>
                </div>
              </>
            )}
          </section>
        ) : null}

        {tab === "announcements" ? (
          <section className="space-y-6">
            <div>
              <h3 className="text-sm font-semibold uppercase tracking-wide text-slate-500">
                {t("notifications.title")}
              </h3>
              <div className="mt-2 space-y-2">
                {notifications.length === 0 ? (
                  <EmptyState message={t("notifications.empty")} />
                ) : (
                  notifications.map((item) => (
                    <article
                      key={item.id}
                      className={`rounded-xl border p-4 ${
                        item.isRead ? "border-slate-200 bg-white" : "border-emerald-200 bg-emerald-50/40"
                      }`}
                    >
                      <div className="flex items-start justify-between gap-3">
                        <div>
                          <p className="text-sm font-medium">{isArabic ? item.titleAr : item.titleEn}</p>
                          <p className="mt-1 text-sm text-slate-600">
                            {isArabic ? item.bodyAr : item.bodyEn}
                          </p>
                          <p className="mt-1 text-xs text-slate-400">
                            {new Date(item.createdAt).toLocaleString(isArabic ? "ar" : "en")}
                          </p>
                        </div>
                        {!item.isRead ? (
                          <Button variant="secondary" onClick={() => markRead(item.id)}>
                            {t("notifications.markRead")}
                          </Button>
                        ) : null}
                      </div>
                    </article>
                  ))
                )}
              </div>
            </div>

            <div>
              <h3 className="text-sm font-semibold uppercase tracking-wide text-slate-500">
                {t("announcements.title")}
              </h3>
              <div className="mt-2 space-y-2">
                {announcements.length === 0 ? (
                  <EmptyState message={t("announcements.empty")} />
                ) : (
                  announcements.map((item) => (
                    <article key={item.id} className="rounded-xl border border-slate-200 bg-white p-4">
                      <p className="text-sm font-medium">{isArabic ? item.titleAr : item.titleEn}</p>
                      <p className="mt-1 whitespace-pre-line text-sm text-slate-600">
                        {isArabic ? item.bodyAr : item.bodyEn}
                      </p>
                    </article>
                  ))
                )}
              </div>
            </div>

            {preferences ? (
              <div>
                <h3 className="text-sm font-semibold uppercase tracking-wide text-slate-500">
                  {t("preferences.title")}
                </h3>
                <div className="mt-2 space-y-2 rounded-xl border border-slate-200 bg-white p-4">
                  <label className="block">
                    <span className="mb-1 block text-sm font-medium text-slate-700">
                      {t("preferences.language")}
                    </span>
                    <select
                      value={preferences.preferredLocale}
                      onChange={(event) =>
                        setPreferences({ ...preferences, preferredLocale: event.target.value })
                      }
                      className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm"
                    >
                      <option value="en">{t("preferences.languages.en")}</option>
                      <option value="ar">{t("preferences.languages.ar")}</option>
                    </select>
                  </label>
                  <CheckboxField
                    label={t("preferences.email")}
                    checked={preferences.emailEnabled}
                    onChange={(event) =>
                      setPreferences({ ...preferences, emailEnabled: event.target.checked })
                    }
                  />
                  <CheckboxField
                    label={t("preferences.inApp")}
                    checked={preferences.inAppEnabled}
                    onChange={(event) =>
                      setPreferences({ ...preferences, inAppEnabled: event.target.checked })
                    }
                  />
                  <CheckboxField
                    label={t("preferences.absence")}
                    checked={preferences.absenceAlerts}
                    onChange={(event) =>
                      setPreferences({ ...preferences, absenceAlerts: event.target.checked })
                    }
                  />
                  <CheckboxField
                    label={t("preferences.grades")}
                    checked={preferences.gradeAlerts}
                    onChange={(event) =>
                      setPreferences({ ...preferences, gradeAlerts: event.target.checked })
                    }
                  />
                  <CheckboxField
                    label={t("preferences.finance")}
                    checked={preferences.financeAlerts}
                    onChange={(event) =>
                      setPreferences({ ...preferences, financeAlerts: event.target.checked })
                    }
                  />
                  <CheckboxField
                    label={t("preferences.announcements")}
                    checked={preferences.announcementAlerts}
                    onChange={(event) =>
                      setPreferences({ ...preferences, announcementAlerts: event.target.checked })
                    }
                  />
                  <div className="pt-2">
                    <Button onClick={savePreferences}>{t("preferences.save")}</Button>
                  </div>
                </div>
              </div>
            ) : null}
          </section>
        ) : null}
      </div>
    </main>
  );
}

function Counter({
  label,
  value,
  tone
}: {
  label: string;
  value: number;
  tone?: "danger" | "planned";
}) {
  return (
    <div className="rounded-xl border border-slate-200 bg-white p-4">
      <p className="text-xs uppercase tracking-wide text-slate-500">{label}</p>
      <p
        className={`mt-1 text-xl font-semibold ${
          tone === "danger" ? "text-red-600" : tone === "planned" ? "text-amber-600" : "text-slate-900"
        }`}
      >
        {value}
      </p>
    </div>
  );
}

function MoneyStat({
  label,
  value,
  tone
}: {
  label: string;
  value: number;
  tone?: "danger" | "planned";
}) {
  return (
    <div className="rounded-xl border border-slate-200 bg-white p-4">
      <p className="text-xs uppercase tracking-wide text-slate-500">{label}</p>
      <p
        className={`mt-1 text-xl font-semibold ${
          tone === "danger" ? "text-red-600" : tone === "planned" ? "text-amber-600" : "text-slate-900"
        }`}
      >
        {value.toFixed(2)}
      </p>
    </div>
  );
}

function SummaryCard({ label, value, hint }: { label: string; value: string; hint: string }) {
  return (
    <div className="rounded-xl border border-slate-200 bg-white p-5">
      <p className="text-xs uppercase tracking-wide text-slate-500">{label}</p>
      <p className="mt-2 text-2xl font-semibold text-slate-900">{value}</p>
      <p className="mt-1 text-xs text-slate-500">{hint}</p>
    </div>
  );
}
