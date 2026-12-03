"use client";

import { useCallback, useEffect, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { apiJson, formatApiError } from "@/lib/api-client";
import {
  Button,
  CheckboxField,
  EmptyState,
  ErrorBanner,
  LoadingBlock,
  Modal,
  PageHeader,
  SelectField,
  StatusBadge,
  TextField
} from "@/components/ui";

type Tab = "announcements" | "homework" | "outbox";

type AnnouncementRow = {
  id: string;
  titleEn: string;
  titleAr: string;
  bodyEn: string;
  bodyAr: string;
  audience: string;
  gradeLevelId: string | null;
  classSectionId: string | null;
  publishAt: string | null;
  expiresAt: string | null;
  isPublished: boolean;
  createdAt: string;
};

type GradeOption = { id: string; nameEn: string; nameAr: string };
type SectionOption = { id: string; gradeLevelId: string; name: string; academicYearId: string };
type SubjectOption = { id: string; code: string; nameEn: string; nameAr: string };
type YearOption = { id: string; name: string };

type HomeworkRow = {
  id: string;
  classSectionId: string;
  subjectId: string;
  academicTermId: string;
  titleEn: string;
  titleAr: string;
  instructionsEn: string;
  instructionsAr: string;
  assignedOn: string;
  dueOn: string;
  isPublished: boolean;
  submissionCount: number;
  totalStudents: number;
};

type TermOption = { id: string; name: string; academicYearId: string };

type SubmissionRow = {
  studentId: string;
  studentNumber: string;
  firstNameEn: string;
  lastNameEn: string;
  firstNameAr: string;
  lastNameAr: string;
  status: string;
  submittedAt: string | null;
  note: string | null;
  feedback: string | null;
  score: number | null;
};

type OutboxRow = {
  id: string;
  channel: string;
  status: string;
  subjectEn: string;
  subjectAr: string;
  attempts: number;
  createdAt: string;
  nextAttemptAt: string;
  sentAt: string | null;
  lastError: string | null;
};

const AUDIENCES = ["All", "Staff", "Parents", "Students"] as const;
const STATUSES = ["Submitted", "Late", "Missing", "Graded"] as const;

export default function CommunicationPage() {
  const t = useTranslations("communication");
  const tCommon = useTranslations("common");
  const locale = useLocale();
  const isArabic = locale === "ar";

  const [tab, setTab] = useState<Tab>("announcements");
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);

  const [announcements, setAnnouncements] = useState<AnnouncementRow[]>([]);
  const [homework, setHomework] = useState<HomeworkRow[]>([]);
  const [outbox, setOutbox] = useState<OutboxRow[]>([]);

  const [grades, setGrades] = useState<GradeOption[]>([]);
  const [sections, setSections] = useState<SectionOption[]>([]);
  const [subjects, setSubjects] = useState<SubjectOption[]>([]);
  const [years, setYears] = useState<YearOption[]>([]);
  const [terms, setTerms] = useState<TermOption[]>([]);

  const [announcementOpen, setAnnouncementOpen] = useState(false);
  const [homeworkOpen, setHomeworkOpen] = useState(false);
  const [submissionsFor, setSubmissionsFor] = useState<HomeworkRow | null>(null);
  const [submissionRows, setSubmissionRows] = useState<SubmissionRow[]>([]);

  const load = useCallback(async () => {
    try {
      const [announcementList, homeworkList, outboxList, gradeList, sectionList, subjectList, yearList] =
        await Promise.all([
          apiJson<AnnouncementRow[]>("/api/announcements"),
          apiJson<HomeworkRow[]>("/api/homework"),
          apiJson<OutboxRow[]>("/api/outbox"),
          apiJson<GradeOption[]>("/api/grade-levels"),
          apiJson<SectionOption[]>("/api/sections"),
          apiJson<SubjectOption[]>("/api/subjects"),
          apiJson<YearOption[]>("/api/academic-years")
        ]);
      setAnnouncements(announcementList);
      setHomework(homeworkList);
      setOutbox(outboxList);
      setGrades(gradeList);
      setSections(sectionList);
      setSubjects(subjectList);
      setYears(yearList);

      if (yearList.length > 0) {
        const termList = await apiJson<TermOption[]>(`/api/academic-years/${yearList[0].id}/terms`);
        setTerms(termList);
      }
    } catch (caught) {
      setError(formatApiError(t, caught));
    } finally {
      setLoading(false);
    }
  }, [t]);

  useEffect(() => {
    void load();
  }, [load]);

  const createAnnouncement = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const sectionId = (form.get("classSectionId") as string) || null;
    // A section filter requires its grade; derive it so the server never has to widen scope.
    const gradeId =
      (form.get("gradeLevelId") as string) ||
      (sectionId ? (sections.find((section) => section.id === sectionId)?.gradeLevelId ?? null) : null);
    const expiresOn = (form.get("expiresAt") as string) || null;
    try {
      await apiJson<AnnouncementRow>("/api/announcements", {
        method: "POST",
        body: JSON.stringify({
          titleEn: form.get("titleEn"),
          titleAr: form.get("titleAr"),
          bodyEn: form.get("bodyEn"),
          bodyAr: form.get("bodyAr"),
          audience: form.get("audience"),
          gradeLevelId: gradeId,
          classSectionId: sectionId,
          publishAt: null,
          expiresAt: expiresOn ? `${expiresOn}T23:59:59Z` : null,
          publishNow: form.get("publishNow") === "on"
        })
      });
      setAnnouncementOpen(false);
      await load();
    } catch (caught) {
      setError(formatApiError(t, caught));
    }
  };

  const publishAnnouncement = async (id: string) => {
    try {
      await apiJson(`/api/announcements/${id}/publish`, { method: "POST" });
      await load();
    } catch (caught) {
      setError(formatApiError(t, caught));
    }
  };

  const createHomework = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    try {
      await apiJson<HomeworkRow>("/api/homework", {
        method: "POST",
        body: JSON.stringify({
          classSectionId: form.get("classSectionId"),
          subjectId: form.get("subjectId"),
          academicTermId: form.get("academicTermId"),
          titleEn: form.get("titleEn"),
          titleAr: form.get("titleAr"),
          instructionsEn: form.get("instructionsEn"),
          instructionsAr: form.get("instructionsAr"),
          assignedOn: form.get("assignedOn"),
          dueOn: form.get("dueOn"),
          publishNow: form.get("publishNow") === "on"
        })
      });
      setHomeworkOpen(false);
      await load();
    } catch (caught) {
      setError(formatApiError(t, caught));
    }
  };

  const publishHomework = async (id: string) => {
    try {
      await apiJson(`/api/homework/${id}/publish`, { method: "POST" });
      await load();
    } catch (caught) {
      setError(formatApiError(t, caught));
    }
  };

  const openSubmissions = async (row: HomeworkRow) => {
    try {
      const rows = await apiJson<SubmissionRow[]>(`/api/homework/${row.id}/submissions`);
      setSubmissionsFor(row);
      setSubmissionRows(rows);
    } catch (caught) {
      setError(formatApiError(t, caught));
    }
  };

  const saveSubmissions = async () => {
    if (!submissionsFor) return;
    try {
      await apiJson(`/api/homework/${submissionsFor.id}/submissions`, {
        method: "PUT",
        body: JSON.stringify({
          entries: submissionRows.map((row) => ({
            studentId: row.studentId,
            status: row.status,
            feedback: row.feedback,
            score: row.score
          }))
        })
      });
      setSubmissionsFor(null);
      await load();
    } catch (caught) {
      setError(formatApiError(t, caught));
    }
  };

  const dispatchOutbox = async () => {
    try {
      await apiJson("/api/outbox/dispatch?batchSize=50", { method: "POST" });
      await load();
    } catch (caught) {
      setError(formatApiError(t, caught));
    }
  };

  const retryOutbox = async (id: string) => {
    try {
      await apiJson(`/api/outbox/${id}/retry`, { method: "POST" });
      await load();
    } catch (caught) {
      setError(formatApiError(t, caught));
    }
  };

  if (loading) {
    return (
      <main className="mx-auto max-w-6xl px-4 py-10">
        <LoadingBlock message={tCommon("loading")} />
      </main>
    );
  }

  return (
    <main className="mx-auto max-w-6xl px-4 py-10">
      <PageHeader
        title={t("title")}
        description={t("description")}
        actions={
          tab === "announcements" ? (
            <Button onClick={() => setAnnouncementOpen(true)}>{t("announcements.create")}</Button>
          ) : tab === "homework" ? (
            <Button onClick={() => setHomeworkOpen(true)}>{t("homework.create")}</Button>
          ) : (
            <Button variant="secondary" onClick={dispatchOutbox}>
              {t("outbox.dispatchNow")}
            </Button>
          )
        }
      />

      {error ? <ErrorBanner message={error} /> : null}

      <nav className="mb-6 flex gap-2 border-b border-slate-200 pb-2">
        {(
          [
            ["announcements", t("tabs.announcements")],
            ["homework", t("tabs.homework")],
            ["outbox", t("tabs.outbox")]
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

      {tab === "announcements" ? (
        <section className="space-y-3">
          {announcements.length === 0 ? (
            <EmptyState message={t("announcements.empty")} />
          ) : (
            announcements.map((row: AnnouncementRow) => (
              <article key={row.id} className="rounded-xl border border-slate-200 bg-white p-4">
                <div className="flex flex-wrap items-start justify-between gap-2">
                  <div>
                    <h3 className="font-medium">{isArabic ? row.titleAr : row.titleEn}</h3>
                    <p className="mt-1 text-sm text-slate-600">{isArabic ? row.bodyAr : row.bodyEn}</p>
                    <p className="mt-1 text-xs text-slate-400">
                      {t("announcements.audience")}: {t(`audiences.${row.audience}`)} ·{" "}
                      {new Date(row.createdAt).toLocaleDateString(isArabic ? "ar" : "en")}
                    </p>
                  </div>
                  <div className="flex items-center gap-2">
                    <StatusBadge
                      tone={row.isPublished ? "active" : "planned"}
                      label={row.isPublished ? t("status.published") : t("status.draft")}
                    />
                    {!row.isPublished ? (
                      <Button variant="secondary" onClick={() => publishAnnouncement(row.id)}>
                        {t("announcements.publish")}
                      </Button>
                    ) : null}
                  </div>
                </div>
              </article>
            ))
          )}
        </section>
      ) : null}

      {tab === "homework" ? (
        <section className="overflow-hidden rounded-xl border border-slate-200 bg-white">
          {homework.length === 0 ? (
            <div className="p-6">
              <EmptyState message={t("homework.empty")} />
            </div>
          ) : (
            <table className="w-full text-sm">
              <thead className="bg-slate-50 text-slate-600">
                <tr>
                  <th className="px-4 py-2 text-start font-medium">{t("homework.title")}</th>
                  <th className="px-4 py-2 text-start font-medium">{t("homework.due")}</th>
                  <th className="px-4 py-2 text-start font-medium">{t("homework.submissions")}</th>
                  <th className="px-4 py-2 text-start font-medium">{t("homework.state")}</th>
                  <th className="px-4 py-2" />
                </tr>
              </thead>
              <tbody>
                {homework.map((row) => (
                  <tr key={row.id} className="border-t border-slate-100">
                    <td className="px-4 py-2">{isArabic ? row.titleAr : row.titleEn}</td>
                    <td className="px-4 py-2">{row.dueOn}</td>
                    <td className="px-4 py-2">
                      {row.submissionCount}/{row.totalStudents}
                    </td>
                    <td className="px-4 py-2">
                      <StatusBadge
                        tone={row.isPublished ? "active" : "planned"}
                        label={row.isPublished ? t("status.published") : t("status.draft")}
                      />
                    </td>
                    <td className="px-4 py-2 text-end">
                      <div className="flex justify-end gap-2">
                        {!row.isPublished ? (
                          <Button variant="secondary" onClick={() => publishHomework(row.id)}>
                            {t("homework.publish")}
                          </Button>
                        ) : null}
                        <Button variant="secondary" onClick={() => openSubmissions(row)}>
                          {t("homework.grade")}
                        </Button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
      ) : null}

      {tab === "outbox" ? (
        <section className="overflow-hidden rounded-xl border border-slate-200 bg-white">
          {outbox.length === 0 ? (
            <div className="p-6">
              <EmptyState message={t("outbox.empty")} />
            </div>
          ) : (
            <table className="w-full text-sm">
              <thead className="bg-slate-50 text-slate-600">
                <tr>
                  <th className="px-4 py-2 text-start font-medium">{t("outbox.subject")}</th>
                  <th className="px-4 py-2 text-start font-medium">{t("outbox.status")}</th>
                  <th className="px-4 py-2 text-start font-medium">{t("outbox.attempts")}</th>
                  <th className="px-4 py-2 text-start font-medium">{t("outbox.created")}</th>
                  <th className="px-4 py-2" />
                </tr>
              </thead>
              <tbody>
                {outbox.map((row) => (
                  <tr key={row.id} className="border-t border-slate-100">
                    <td className="px-4 py-2">{isArabic ? row.subjectAr : row.subjectEn}</td>
                    <td className="px-4 py-2">
                      <StatusBadge
                        tone={
                          row.status === "Sent"
                            ? "active"
                            : row.status === "DeadLettered"
                              ? "danger"
                              : row.status === "Failed"
                                ? "planned"
                                : "muted"
                        }
                        label={t(`outbox.statuses.${row.status}`)}
                      />
                    </td>
                    <td className="px-4 py-2">
                      {row.attempts}
                      {row.lastError ? (
                        <span className="ms-2 text-xs text-red-600">{row.lastError}</span>
                      ) : null}
                    </td>
                    <td className="px-4 py-2">
                      {new Date(row.createdAt).toLocaleString(isArabic ? "ar" : "en")}
                    </td>
                    <td className="px-4 py-2 text-end">
                      {row.status === "DeadLettered" || row.status === "Failed" ? (
                        <Button variant="secondary" onClick={() => retryOutbox(row.id)}>
                          {t("outbox.retry")}
                        </Button>
                      ) : null}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>
      ) : null}

      <Modal open={announcementOpen} title={t("announcements.create")} onClose={() => setAnnouncementOpen(false)}>
        <form onSubmit={createAnnouncement} className="space-y-3">
          <TextField label={t("announcements.titleEn")} name="titleEn" required maxLength={200} />
          <TextField label={t("announcements.titleAr")} name="titleAr" required maxLength={200} />
          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">{t("announcements.bodyEn")}</span>
            <textarea
              name="bodyEn"
              required
              maxLength={4000}
              rows={3}
              className="w-full rounded-lg border border-slate-300 px-3 py-2 text-sm"
            />
          </label>
          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">{t("announcements.bodyAr")}</span>
            <textarea
              name="bodyAr"
              required
              maxLength={4000}
              rows={3}
              className="w-full rounded-lg border border-slate-300 px-3 py-2 text-sm"
            />
          </label>
          <SelectField label={t("announcements.audience")} name="audience" defaultValue="All">
            {AUDIENCES.map((audience) => (
              <option key={audience} value={audience}>
                {t(`audiences.${audience}`)}
              </option>
            ))}
          </SelectField>
          <SelectField label={t("announcements.grade")} name="gradeLevelId" defaultValue="">
            <option value="">{t("announcements.allGrades")}</option>
            {grades.map((grade) => (
              <option key={grade.id} value={grade.id}>
                {isArabic ? grade.nameAr : grade.nameEn}
              </option>
            ))}
          </SelectField>
          <SelectField label={t("announcements.section")} name="classSectionId" defaultValue="">
            <option value="">{t("announcements.allSections")}</option>
            {sections.map((section) => (
              <option key={section.id} value={section.id}>
                {section.name}
              </option>
            ))}
          </SelectField>
          <TextField label={t("announcements.expiresAt")} name="expiresAt" type="date" />
          <CheckboxField label={t("announcements.publishNow")} name="publishNow" defaultChecked />
          <div className="flex justify-end gap-2 pt-2">
            <Button type="button" variant="secondary" onClick={() => setAnnouncementOpen(false)}>
              {tCommon("cancel")}
            </Button>
            <Button type="submit">{tCommon("save")}</Button>
          </div>
        </form>
      </Modal>

      <Modal open={homeworkOpen} title={t("homework.create")} onClose={() => setHomeworkOpen(false)}>
        <form onSubmit={createHomework} className="space-y-3">
          <SelectField label={t("homework.section")} name="classSectionId" required>
            {sections.map((section) => (
              <option key={section.id} value={section.id}>
                {section.name}
              </option>
            ))}
          </SelectField>
          <SelectField label={t("homework.subject")} name="subjectId" required>
            {subjects.map((subject) => (
              <option key={subject.id} value={subject.id}>
                {isArabic ? subject.nameAr : subject.nameEn}
              </option>
            ))}
          </SelectField>
          <SelectField label={t("homework.term")} name="academicTermId" required>
            {terms.map((term) => (
              <option key={term.id} value={term.id}>
                {term.name}
              </option>
            ))}
          </SelectField>
          <TextField label={t("homework.titleEn")} name="titleEn" required maxLength={200} />
          <TextField label={t("homework.titleAr")} name="titleAr" required maxLength={200} />
          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">
              {t("homework.instructionsEn")}
            </span>
            <textarea
              name="instructionsEn"
              required
              rows={3}
              className="w-full rounded-lg border border-slate-300 px-3 py-2 text-sm"
            />
          </label>
          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">
              {t("homework.instructionsAr")}
            </span>
            <textarea
              name="instructionsAr"
              required
              rows={3}
              className="w-full rounded-lg border border-slate-300 px-3 py-2 text-sm"
            />
          </label>
          <div className="grid grid-cols-2 gap-3">
            <TextField label={t("homework.assignedOn")} name="assignedOn" type="date" required />
            <TextField label={t("homework.due")} name="dueOn" type="date" required />
          </div>
          <CheckboxField label={t("homework.publishNow")} name="publishNow" defaultChecked />
          <div className="flex justify-end gap-2 pt-2">
            <Button type="button" variant="secondary" onClick={() => setHomeworkOpen(false)}>
              {tCommon("cancel")}
            </Button>
            <Button type="submit">{tCommon("save")}</Button>
          </div>
        </form>
      </Modal>

      <Modal
        open={submissionsFor !== null}
        title={t("homework.gradeTitle", { title: submissionsFor ? (isArabic ? submissionsFor.titleAr : submissionsFor.titleEn) : "" })}
        onClose={() => setSubmissionsFor(null)}
      >
        <div className="max-h-[60vh] space-y-2 overflow-y-auto">
          {submissionRows.map((row, index) => (
            <div key={row.studentId} className="rounded-lg border border-slate-200 p-3">
              <p className="text-sm font-medium">
                {row.studentNumber} — {isArabic ? `${row.firstNameAr} ${row.lastNameAr}` : `${row.firstNameEn} ${row.lastNameEn}`}
              </p>
              <div className="mt-2 grid grid-cols-3 gap-2">
                <select
                  value={row.status}
                  onChange={(event) => {
                    const next = [...submissionRows];
                    next[index] = { ...row, status: event.target.value };
                    setSubmissionRows(next);
                  }}
                  className="rounded-lg border border-slate-300 bg-white px-2 py-1 text-sm"
                >
                  {STATUSES.map((status) => (
                    <option key={status} value={status}>
                      {t(`homework.statuses.${status}`)}
                    </option>
                  ))}
                </select>
                <input
                  type="number"
                  min={0}
                  step="0.01"
                  value={row.score ?? ""}
                  placeholder={t("homework.score")}
                  onChange={(event) => {
                    const next = [...submissionRows];
                    next[index] = {
                      ...row,
                      score: event.target.value === "" ? null : Number(event.target.value)
                    };
                    setSubmissionRows(next);
                  }}
                  className="rounded-lg border border-slate-300 px-2 py-1 text-sm"
                />
                <input
                  value={row.feedback ?? ""}
                  placeholder={t("homework.feedback")}
                  onChange={(event) => {
                    const next = [...submissionRows];
                    next[index] = { ...row, feedback: event.target.value };
                    setSubmissionRows(next);
                  }}
                  className="rounded-lg border border-slate-300 px-2 py-1 text-sm"
                />
              </div>
            </div>
          ))}
        </div>
        <div className="flex justify-end gap-2 pt-3">
          <Button variant="secondary" onClick={() => setSubmissionsFor(null)}>
            {tCommon("cancel")}
          </Button>
          <Button onClick={saveSubmissions}>{tCommon("save")}</Button>
        </div>
      </Modal>
    </main>
  );
}
