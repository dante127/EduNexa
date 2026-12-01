"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import { useTranslations } from "next-intl";
import { apiJson, formatApiError } from "@/lib/api-client";
import type {
  Assessment,
  Grade,
  GradingPolicy,
  ReportCard
} from "@/lib/academics-types";
import type { AcademicTerm, ClassSection, GradeLevel, Subject } from "@/lib/structure-types";
import type { Paged, StudentSummary } from "@/lib/students-types";
import type { StaffMember } from "@/lib/staff-types";
import { Button, ErrorBanner, LoadingBlock, PageHeader, SelectField, TextField } from "@/components/ui";

type Tab = "assessments" | "policies" | "results";

type ComponentDraft = {
  title: string;
  maxMarks: string;
  weightPercent: string;
};

type GradeRow = {
  studentId: string;
  name: string;
  scores: Record<string, string>;
  existing: Record<string, Grade>;
};

export default function AcademicsPage() {
  const t = useTranslations("academics");
  const tc = useTranslations("structure.common");
  const [tab, setTab] = useState<Tab>("assessments");

  const [sections, setSections] = useState<ClassSection[]>([]);
  const [gradeLevels, setGradeLevels] = useState<GradeLevel[]>([]);
  const [subjects, setSubjects] = useState<Subject[]>([]);
  const [staff, setStaff] = useState<StaffMember[]>([]);
  const [terms, setTerms] = useState<AcademicTerm[]>([]);
  const [students, setStudents] = useState<StudentSummary[]>([]);
  const [assessments, setAssessments] = useState<Assessment[]>([]);
  const [policies, setPolicies] = useState<GradingPolicy[]>([]);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);

  // Assessment filters + creation
  const [filterSectionId, setFilterSectionId] = useState("");
  const [filterTermId, setFilterTermId] = useState("");
  const [filterSubjectId, setFilterSubjectId] = useState("");
  const [newSectionId, setNewSectionId] = useState("");
  const [newTermId, setNewTermId] = useState("");
  const [newSubjectId, setNewSubjectId] = useState("");
  const [newStaffId, setNewStaffId] = useState("");
  const [newType, setNewType] = useState("Exam");
  const [newTitle, setNewTitle] = useState("");
  const [newMaxMarks, setNewMaxMarks] = useState("100");
  const [newWeight, setNewWeight] = useState("100");
  const [newDate, setNewDate] = useState(() => new Date().toISOString().slice(0, 10));
  const [components, setComponents] = useState<ComponentDraft[]>([{ title: "Main", maxMarks: "100", weightPercent: "100" }]);
  const [creating, setCreating] = useState(false);

  // Grade entry
  const [selectedAssessmentId, setSelectedAssessmentId] = useState("");
  const [gradeRows, setGradeRows] = useState<GradeRow[]>([]);
  const [savingGrades, setSavingGrades] = useState(false);
  const [correctionGrade, setCorrectionGrade] = useState<{ gradeId: string; studentName: string; current: string } | null>(null);
  const [correctionScore, setCorrectionScore] = useState("");
  const [correctionReason, setCorrectionReason] = useState("");

  // Policy form
  const [policyGradeLevelId, setPolicyGradeLevelId] = useState("");
  const [policyNameEn, setPolicyNameEn] = useState("Default");
  const [policyNameAr, setPolicyNameAr] = useState("افتراضي");
  const [policyPassMark, setPolicyPassMark] = useState("50");
  const [policyRounding, setPolicyRounding] = useState<"HalfUp" | "HalfEven" | "Floor">("HalfUp");
  const [policyDecimals, setPolicyDecimals] = useState("2");
  const [savingPolicy, setSavingPolicy] = useState(false);

  // Results
  const [resultTermId, setResultTermId] = useState("");
  const [resultStudentId, setResultStudentId] = useState("");
  const [reportCard, setReportCard] = useState<ReportCard | null>(null);
  const [resultsError, setResultsError] = useState<string | null>(null);

  const selectedAssessment = useMemo(
    () => assessments.find((assessment) => assessment.id === selectedAssessmentId) ?? null,
    [assessments, selectedAssessmentId]
  );

  const gradeName = useCallback((id: string) => {
    const g = gradeLevels.find((x) => x.id === id);
    return g ? `${g.nameEn} / ${g.nameAr}` : id.slice(0, 8);
  }, [gradeLevels]);

  const sectionLabel = useCallback((s: ClassSection) => `${gradeName(s.gradeLevelId)} - ${s.name}`, [gradeName]);
  const studentName = useCallback((s: StudentSummary) => `${s.firstNameEn} ${s.lastNameEn} (${s.studentNumber})`, []);

  const loadRefs = useCallback(async () => {
    setLoadError(null);
    try {
      const [sec, grades, subs, staffRes, studentRes] = await Promise.all([
        apiJson<ClassSection[]>("/api/sections"),
        apiJson<GradeLevel[]>("/api/grade-levels"),
        apiJson<Subject[]>("/api/subjects"),
        apiJson<Paged<StaffMember>>("/api/staff?page=1&pageSize=100"),
        apiJson<Paged<StudentSummary>>("/api/students?page=1&pageSize=100")
      ]);
      setSections(sec);
      setGradeLevels(grades);
      setSubjects(subs.filter((s) => s.isActive));
      setStaff(staffRes.items);
      setStudents(studentRes.items);

      const yearIds = Array.from(new Set(sec.map((s) => s.academicYearId)));
      const termLists = await Promise.all(
        yearIds.map((id) => apiJson<AcademicTerm[]>(`/api/academic-years/${id}/terms`))
      );
      const allTerms = termLists.flat();
      setTerms(allTerms);

      if (sec.length > 0) {
        setFilterSectionId((current) => current || sec[0].id);
        setNewSectionId((current) => current || sec[0].id);
      }
      if (allTerms.length > 0) {
        setFilterTermId((current) => current || allTerms[0].id);
        setNewTermId((current) => current || allTerms[0].id);
        setResultTermId((current) => current || allTerms[0].id);
      }
      if (subs.length > 0) {
        const active = subs.find((s) => s.isActive) ?? subs[0];
        setFilterSubjectId((current) => current || active.id);
        setNewSubjectId((current) => current || active.id);
      }
      if (staffRes.items.length > 0) {
        setNewStaffId((current) => current || staffRes.items[0].id);
      }
      if (studentRes.items.length > 0) {
        setResultStudentId((current) => current || studentRes.items[0].id);
      }
      setLoading(false);
    } catch (error) {
      setLoadError(formatApiError(t, error));
      setLoading(false);
    }
  }, [t]);

  useEffect(() => {
    void loadRefs();
  }, [loadRefs]);

  const loadAssessments = useCallback(async () => {
    const params = new URLSearchParams();
    if (filterSectionId) params.set("classSectionId", filterSectionId);
    if (filterTermId) params.set("academicTermId", filterTermId);
    if (filterSubjectId) params.set("subjectId", filterSubjectId);
    try {
      const list = await apiJson<Assessment[]>(`/api/assessments?${params.toString()}`);
      setAssessments(list);
      if (list.length > 0 && !list.some((a) => a.id === selectedAssessmentId)) {
        setSelectedAssessmentId(list[0].id);
      }
      if (list.length === 0) {
        setSelectedAssessmentId("");
        setGradeRows([]);
      }
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  }, [filterSectionId, filterTermId, filterSubjectId, selectedAssessmentId, t]);

  const loadPolicies = useCallback(async () => {
    try {
      setPolicies(await apiJson<GradingPolicy[]>("/api/grading-policies"));
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  }, [t]);

  useEffect(() => {
    void loadAssessments();
  }, [loadAssessments]);

  useEffect(() => {
    void loadPolicies();
  }, [loadPolicies]);

  const loadGrades = useCallback(async (assessment: Assessment) => {
    try {
      const [grades, roster] = await Promise.all([
        apiJson<Grade[]>(`/api/assessments/${assessment.id}/grades`),
        apiJson<Array<{ studentId: string; studentNumber: string; firstNameEn: string; lastNameEn: string; firstNameAr: string; lastNameAr: string }>>(
          `/api/sections/${assessment.classSectionId}/students`
        )
      ]);

      const byComponent = new Map<string, Grade>();
      for (const grade of grades) byComponent.set(`${grade.studentId}:${grade.componentId}`, grade);

      const rows: GradeRow[] = roster.map((student) => {
        const scores: Record<string, string> = {};
        const existing: Record<string, Grade> = {};
        for (const component of assessment.components) {
          const grade = byComponent.get(`${student.studentId}:${component.id}`);
          if (grade) existing[component.id] = grade;
          scores[component.id] = grade ? String(grade.score) : "";
        }
        return {
          studentId: student.studentId,
          name: `${student.firstNameEn} ${student.lastNameEn} (${student.studentNumber})`,
          scores,
          existing
        };
      });
      setGradeRows(rows);
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  }, [t]);

  useEffect(() => {
    if (selectedAssessment) {
      void loadGrades(selectedAssessment);
    } else {
      setGradeRows([]);
    }
  }, [selectedAssessment, loadGrades]);

  const createAssessment = async () => {
    setActionError(null);
    setMessage(null);
    setCreating(true);
    try {
      await apiJson<Assessment>("/api/assessments", {
        method: "POST",
        body: JSON.stringify({
          academicTermId: newTermId,
          classSectionId: newSectionId,
          subjectId: newSubjectId,
          staffMemberId: newStaffId,
          type: newType,
          title: newTitle,
          maxMarks: Number(newMaxMarks),
          weightPercent: Number(newWeight),
          assessmentDate: newDate,
          components: components.map((c, index) => ({
            title: c.title,
            maxMarks: Number(c.maxMarks),
            weightPercent: Number(c.weightPercent),
            sequence: index + 1
          }))
        })
      });
      setMessage(t("assessment.created"));
      setNewTitle("");
      await loadAssessments();
    } catch (error) {
      setActionError(formatApiError(t, error));
    } finally {
      setCreating(false);
    }
  };

  const saveGrades = async () => {
    if (!selectedAssessment) return;
    setActionError(null);
    setMessage(null);
    setSavingGrades(true);
    try {
      const entries: Array<{ studentId: string; componentId: string; score: number }> = [];
      for (const row of gradeRows) {
        for (const component of selectedAssessment.components) {
          const raw = row.scores[component.id];
          if (raw === undefined || raw === "") continue;
          entries.push({ studentId: row.studentId, componentId: component.id, score: Number(raw) });
        }
      }
      await apiJson<number>(`/api/assessments/${selectedAssessment.id}/grades`, {
        method: "POST",
        body: JSON.stringify({ entries })
      });
      setMessage(t("assessment.savedEntry"));
      await loadGrades(selectedAssessment);
    } catch (error) {
      setActionError(formatApiError(t, error));
    } finally {
      setSavingGrades(false);
    }
  };

  const workflow = async (action: "submit" | "approve" | "publish") => {
    if (!selectedAssessment) return;
    setActionError(null);
    setMessage(null);
    try {
      await apiJson<Assessment>(`/api/assessments/${selectedAssessment.id}/${action}`, { method: "POST" });
      setMessage(
        action === "submit" ? t("assessment.submitted")
          : action === "approve" ? t("assessment.approved")
            : t("assessment.published")
      );
      await loadAssessments();
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  };

  const saveCorrection = async () => {
    if (!correctionGrade) return;
    setActionError(null);
    setMessage(null);
    try {
      await apiJson(`/api/grades/${correctionGrade.gradeId}/correct`, {
        method: "POST",
        body: JSON.stringify({ newScore: Number(correctionScore), reason: correctionReason })
      });
      setMessage(t("grade.saved"));
      setCorrectionGrade(null);
      setCorrectionScore("");
      setCorrectionReason("");
      if (selectedAssessment) await loadGrades(selectedAssessment);
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  };

  const savePolicy = async () => {
    setActionError(null);
    setMessage(null);
    setSavingPolicy(true);
    try {
      await apiJson<GradingPolicy>("/api/grading-policies", {
        method: "POST",
        body: JSON.stringify({
          gradeLevelId: policyGradeLevelId || null,
          nameEn: policyNameEn,
          nameAr: policyNameAr,
          passMark: Number(policyPassMark),
          roundingMode: policyRounding,
          displayDecimals: Number(policyDecimals)
        })
      });
      setMessage(t("policy.saved"));
      await loadPolicies();
    } catch (error) {
      setActionError(formatApiError(t, error));
    } finally {
      setSavingPolicy(false);
    }
  };

  const deletePolicy = async (id: string) => {
    setActionError(null);
    try {
      await apiJson(`/api/grading-policies/${id}`, { method: "DELETE" });
      setMessage(t("policy.deleted"));
      await loadPolicies();
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  };

  const loadReportCard = async () => {
    setResultsError(null);
    setReportCard(null);
    try {
      const card = await apiJson<ReportCard>(`/api/terms/${resultTermId}/students/${resultStudentId}/report-card`);
      setReportCard(card);
    } catch (error) {
      setResultsError(formatApiError(t, error));
    }
  };

  const addComponent = () =>
    setComponents((current) => [...current, { title: "", maxMarks: "100", weightPercent: "0" }]);

  const removeComponent = (index: number) =>
    setComponents((current) => current.filter((_, i) => i !== index));

  const updateComponent = (index: number, patch: Partial<ComponentDraft>) =>
    setComponents((current) => current.map((c, i) => (i === index ? { ...c, ...patch } : c)));

  const componentWeightTotal = components.reduce((sum, c) => sum + (Number(c.weightPercent) || 0), 0);

  return (
    <div>
      <PageHeader title={t("title")} description={t("description")} />

      <div className="mb-4 flex gap-2">
        {(["assessments", "policies", "results"] as Tab[]).map((key) => (
          <button
            key={key}
            type="button"
            onClick={() => setTab(key)}
            className={`rounded-lg px-3 py-1.5 text-sm font-medium ${
              tab === key ? "bg-slate-900 text-white" : "border border-slate-300 bg-white text-slate-700 hover:bg-slate-100"
            }`}
          >
            {t(`tabs.${key}`)}
          </button>
        ))}
      </div>

      {loadError ? <ErrorBanner message={loadError} /> : null}
      {actionError ? <ErrorBanner message={actionError} /> : null}
      {message ? (
        <div className="mb-4 rounded-lg border border-emerald-200 bg-emerald-50 px-3 py-2 text-sm text-emerald-700">
          {message}
        </div>
      ) : null}

      {loading ? <LoadingBlock message={tc("loading")} /> : null}

      {!loading && tab === "assessments" ? (
        <div className="space-y-6">
          <section className="rounded-xl border border-slate-200 bg-white p-5">
            <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">{t("assessment.title")}</h2>

            <div className="mt-3 grid grid-cols-1 gap-3 sm:grid-cols-3">
              <SelectField label={t("assessment.section")} value={filterSectionId} onChange={(e) => setFilterSectionId(e.target.value)}>
                {sections.map((section) => (
                  <option key={section.id} value={section.id}>{sectionLabel(section)}</option>
                ))}
              </SelectField>
              <SelectField label={t("assessment.term")} value={filterTermId} onChange={(e) => setFilterTermId(e.target.value)}>
                {terms.map((term) => (
                  <option key={term.id} value={term.id}>{term.name}</option>
                ))}
              </SelectField>
              <SelectField label={t("assessment.subject")} value={filterSubjectId} onChange={(e) => setFilterSubjectId(e.target.value)}>
                {subjects.map((subject) => (
                  <option key={subject.id} value={subject.id}>{subject.nameEn}</option>
                ))}
              </SelectField>
            </div>

            <div className="mt-4 overflow-x-auto">
              {assessments.length === 0 ? (
                <p className="text-sm text-slate-500">{t("assessment.empty")}</p>
              ) : (
                <table className="w-full text-left text-sm">
                  <thead className="text-xs uppercase tracking-wide text-slate-500">
                    <tr>
                      <th className="py-2">#</th>
                      <th className="py-2">{t("assessment.titleField")}</th>
                      <th className="py-2">{t("assessment.type")}</th>
                      <th className="py-2">{t("assessment.weight")}</th>
                      <th className="py-2">{t("assessment.date")}</th>
                      <th className="py-2">{t("grade.status")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {assessments.map((assessment) => (
                      <tr
                        key={assessment.id}
                        onClick={() => setSelectedAssessmentId(assessment.id)}
                        className={`cursor-pointer border-t border-slate-100 hover:bg-slate-50 ${
                          selectedAssessmentId === assessment.id ? "bg-slate-50" : ""
                        }`}
                      >
                        <td className="py-2">{assessment.components.length}</td>
                        <td className="py-2 font-medium">{assessment.title}</td>
                        <td className="py-2">{assessment.type}</td>
                        <td className="py-2">{assessment.weightPercent}%</td>
                        <td className="py-2">{assessment.assessmentDate}</td>
                        <td className="py-2">{assessment.status}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>
          </section>

          <section className="rounded-xl border border-slate-200 bg-white p-5">
            <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">{t("assessment.create")}</h2>
            <div className="mt-3 grid grid-cols-1 gap-3 sm:grid-cols-3">
              <SelectField label={t("assessment.section")} value={newSectionId} onChange={(e) => setNewSectionId(e.target.value)}>
                {sections.map((section) => (
                  <option key={section.id} value={section.id}>{sectionLabel(section)}</option>
                ))}
              </SelectField>
              <SelectField label={t("assessment.term")} value={newTermId} onChange={(e) => setNewTermId(e.target.value)}>
                {terms.map((term) => (
                  <option key={term.id} value={term.id}>{term.name}</option>
                ))}
              </SelectField>
              <SelectField label={t("assessment.subject")} value={newSubjectId} onChange={(e) => setNewSubjectId(e.target.value)}>
                {subjects.map((subject) => (
                  <option key={subject.id} value={subject.id}>{subject.nameEn}</option>
                ))}
              </SelectField>
              <SelectField label={t("assessment.teacher")} value={newStaffId} onChange={(e) => setNewStaffId(e.target.value)}>
                {staff.map((member) => (
                  <option key={member.id} value={member.id}>{member.firstNameEn} {member.lastNameEn}</option>
                ))}
              </SelectField>
              <TextField label={t("assessment.type")} value={newType} onChange={(e) => setNewType(e.target.value)} />
              <TextField label={t("assessment.titleField")} value={newTitle} onChange={(e) => setNewTitle(e.target.value)} />
              <TextField label={t("assessment.maxMarks")} type="number" value={newMaxMarks} onChange={(e) => setNewMaxMarks(e.target.value)} />
              <TextField label={t("assessment.weight")} type="number" value={newWeight} onChange={(e) => setNewWeight(e.target.value)} />
              <TextField label={t("assessment.date")} type="date" value={newDate} onChange={(e) => setNewDate(e.target.value)} />
            </div>

            <div className="mt-4">
              <div className="flex items-center justify-between">
                <h3 className="text-xs font-semibold uppercase tracking-wide text-slate-500">{t("assessment.components")}</h3>
                <Button type="button" variant="secondary" onClick={addComponent}>{t("assessment.addComponent")}</Button>
              </div>
              <div className="mt-2 space-y-2">
                {components.map((component, index) => (
                  <div key={index} className="grid grid-cols-1 gap-2 sm:grid-cols-4">
                    <TextField
                      label={t("assessment.componentTitle")}
                      value={component.title}
                      onChange={(e) => updateComponent(index, { title: e.target.value })}
                    />
                    <TextField
                      label={t("assessment.componentMax")}
                      type="number"
                      value={component.maxMarks}
                      onChange={(e) => updateComponent(index, { maxMarks: e.target.value })}
                    />
                    <TextField
                      label={t("assessment.componentWeight")}
                      type="number"
                      value={component.weightPercent}
                      onChange={(e) => updateComponent(index, { weightPercent: e.target.value })}
                    />
                    <div className="flex items-end">
                      <Button type="button" variant="danger" onClick={() => removeComponent(index)}>
                        {t("assessment.removeComponent")}
                      </Button>
                    </div>
                  </div>
                ))}
              </div>
              <p className={`mt-2 text-xs ${Math.abs(componentWeightTotal - 100) > 0.01 ? "text-red-600" : "text-slate-500"}`}>
                {t("assessment.componentWeight")}: {componentWeightTotal}
              </p>
            </div>

            <div className="mt-4 flex justify-end">
              <Button type="button" disabled={creating} onClick={createAssessment}>
                {creating ? tc("saving") : t("assessment.create")}
              </Button>
            </div>
          </section>

          <section className="rounded-xl border border-slate-200 bg-white p-5">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">
                {selectedAssessment ? selectedAssessment.title : t("assessment.selectPrompt")}
              </h2>
              {selectedAssessment ? (
                <div className="flex gap-2">
                  <Button type="button" variant="secondary" disabled={savingGrades} onClick={saveGrades}>
                    {t("assessment.saveEntry")}
                  </Button>
                  <Button
                    type="button"
                    variant="secondary"
                    disabled={selectedAssessment.status === "Approved" || selectedAssessment.status === "Published"}
                    onClick={() => void workflow("submit")}
                  >
                    {t("assessment.submit")}
                  </Button>
                  <Button
                    type="button"
                    variant="secondary"
                    disabled={selectedAssessment.status !== "Closed"}
                    onClick={() => void workflow("approve")}
                  >
                    {t("assessment.approve")}
                  </Button>
                  <Button
                    type="button"
                    disabled={selectedAssessment.status !== "Approved"}
                    onClick={() => void workflow("publish")}
                  >
                    {t("assessment.publish")}
                  </Button>
                </div>
              ) : null}
            </div>

            {selectedAssessment ? (
              <div className="mt-4 overflow-x-auto">
                <table className="w-full text-left text-sm">
                  <thead className="text-xs uppercase tracking-wide text-slate-500">
                    <tr>
                      <th className="py-2">{t("assessment.student")}</th>
                      {selectedAssessment.components.map((component) => (
                        <th key={component.id} className="py-2">
                          {component.title} / {component.maxMarks}
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {gradeRows.map((row) => (
                      <tr key={row.studentId} className="border-t border-slate-100">
                        <td className="py-2">{row.name}</td>
                        {selectedAssessment.components.map((component) => {
                          const existing = row.existing[component.id];
                          const locked = existing && (existing.status === "Approved" || existing.status === "Published");
                          return (
                            <td key={component.id} className="py-2">
                              {locked ? (
                                <button
                                  type="button"
                                  className="text-sm text-slate-700 underline decoration-dotted"
                                  onClick={() => {
                                    setCorrectionGrade({
                                      gradeId: existing.id,
                                      studentName: row.name,
                                      current: String(existing.score)
                                    });
                                    setCorrectionScore(String(existing.score));
                                    setCorrectionReason("");
                                  }}
                                >
                                  {existing.score}
                                </button>
                              ) : (
                                <input
                                  type="number"
                                  min={0}
                                  max={component.maxMarks}
                                  value={row.scores[component.id] ?? ""}
                                  onChange={(e) =>
                                    setGradeRows((current) =>
                                      current.map((candidate) =>
                                        candidate.studentId === row.studentId
                                          ? { ...candidate, scores: { ...candidate.scores, [component.id]: e.target.value } }
                                          : candidate
                                      )
                                    )
                                  }
                                  className="w-24 rounded-lg border border-slate-300 px-2 py-1 text-sm"
                                />
                              )}
                            </td>
                          );
                        })}
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : null}

            {correctionGrade ? (
              <div className="mt-4 rounded-lg border border-amber-200 bg-amber-50 p-4">
                <h3 className="text-sm font-semibold text-amber-900">
                  {t("grade.correct")} — {correctionGrade.studentName}
                </h3>
                <div className="mt-2 grid grid-cols-1 gap-2 sm:grid-cols-2">
                  <TextField
                    label={t("grade.newScore")}
                    type="number"
                    value={correctionScore}
                    onChange={(e) => setCorrectionScore(e.target.value)}
                  />
                  <TextField
                    label={t("grade.reason")}
                    value={correctionReason}
                    onChange={(e) => setCorrectionReason(e.target.value)}
                  />
                </div>
                <div className="mt-3 flex gap-2">
                  <Button type="button" onClick={saveCorrection}>{t("grade.correct")}</Button>
                  <Button type="button" variant="secondary" onClick={() => setCorrectionGrade(null)}>
                    {t("assessment.removeComponent")}
                  </Button>
                </div>
              </div>
            ) : null}
          </section>
        </div>
      ) : null}

      {!loading && tab === "policies" ? (
        <div className="space-y-6">
          <section className="rounded-xl border border-slate-200 bg-white p-5">
            <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">{t("policy.title")}</h2>
            <p className="mt-1 text-xs text-slate-500">{t("policy.description")}</p>

            <div className="mt-4 overflow-x-auto">
              {policies.length === 0 ? (
                <p className="text-sm text-slate-500">{t("policy.empty")}</p>
              ) : (
                <table className="w-full text-left text-sm">
                  <thead className="text-xs uppercase tracking-wide text-slate-500">
                    <tr>
                      <th className="py-2">{t("policy.nameEn")}</th>
                      <th className="py-2">{t("policy.nameAr")}</th>
                      <th className="py-2">{t("policy.gradeLevel")}</th>
                      <th className="py-2">{t("policy.passMark")}</th>
                      <th className="py-2">{t("policy.roundingMode")}</th>
                      <th className="py-2">{t("policy.displayDecimals")}</th>
                      <th className="py-2" />
                    </tr>
                  </thead>
                  <tbody>
                    {policies.map((policy) => (
                      <tr key={policy.id} className="border-t border-slate-100">
                        <td className="py-2">{policy.nameEn}</td>
                        <td className="py-2">{policy.nameAr}</td>
                        <td className="py-2">{policy.gradeLevelId ? gradeName(policy.gradeLevelId) : "—"}</td>
                        <td className="py-2">{policy.passMark}</td>
                        <td className="py-2">{policy.roundingMode}</td>
                        <td className="py-2">{policy.displayDecimals}</td>
                        <td className="py-2 text-right">
                          <Button type="button" variant="danger" onClick={() => void deletePolicy(policy.id)}>
                            {t("policy.delete")}
                          </Button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>
          </section>

          <section className="rounded-xl border border-slate-200 bg-white p-5">
            <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">{t("policy.save")}</h2>
            <div className="mt-3 grid grid-cols-1 gap-3 sm:grid-cols-3">
              <TextField label={t("policy.nameEn")} value={policyNameEn} onChange={(e) => setPolicyNameEn(e.target.value)} />
              <TextField label={t("policy.nameAr")} value={policyNameAr} onChange={(e) => setPolicyNameAr(e.target.value)} />
              <SelectField
                label={t("policy.gradeLevel")}
                value={policyGradeLevelId}
                onChange={(e) => setPolicyGradeLevelId(e.target.value)}
              >
                <option value="">—</option>
                {gradeLevels.map((level) => (
                  <option key={level.id} value={level.id}>{level.nameEn} / {level.nameAr}</option>
                ))}
              </SelectField>
              <TextField
                label={t("policy.passMark")}
                type="number"
                value={policyPassMark}
                onChange={(e) => setPolicyPassMark(e.target.value)}
              />
              <SelectField
                label={t("policy.roundingMode")}
                value={policyRounding}
                onChange={(e) => setPolicyRounding(e.target.value as "HalfUp" | "HalfEven" | "Floor")}
              >
                <option value="HalfUp">{t("policy.halfUp")}</option>
                <option value="HalfEven">{t("policy.halfEven")}</option>
                <option value="Floor">{t("policy.floor")}</option>
              </SelectField>
              <TextField
                label={t("policy.displayDecimals")}
                type="number"
                min={0}
                max={2}
                value={policyDecimals}
                onChange={(e) => setPolicyDecimals(e.target.value)}
              />
            </div>
            <div className="mt-4 flex justify-end">
              <Button type="button" disabled={savingPolicy} onClick={savePolicy}>
                {savingPolicy ? tc("saving") : t("policy.save")}
              </Button>
            </div>
          </section>
        </div>
      ) : null}

      {!loading && tab === "results" ? (
        <section className="rounded-xl border border-slate-200 bg-white p-5">
          <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">{t("results.title")}</h2>
          <p className="mt-1 text-xs text-slate-500">{t("results.description")}</p>

          <div className="mt-3 grid grid-cols-1 gap-3 sm:grid-cols-3">
            <SelectField label={t("assessment.term")} value={resultTermId} onChange={(e) => setResultTermId(e.target.value)}>
              {terms.map((term) => (
                <option key={term.id} value={term.id}>{term.name}</option>
              ))}
            </SelectField>
            <SelectField label={t("results.student")} value={resultStudentId} onChange={(e) => setResultStudentId(e.target.value)}>
              {students.map((student) => (
                <option key={student.id} value={student.id}>{studentName(student)}</option>
              ))}
            </SelectField>
            <div className="flex items-end">
              <Button type="button" onClick={loadReportCard}>{t("results.load")}</Button>
            </div>
          </div>

          {resultsError ? <ErrorBanner message={resultsError} /> : null}

          {reportCard ? (
            <div className="mt-5">
              <div className="flex flex-wrap items-center justify-between gap-2 rounded-lg bg-slate-50 px-4 py-3">
                <div className="text-sm text-slate-700">
                  {t("results.overall")}: <span className="font-semibold">{reportCard.overallAverage}</span>
                  <span className="mx-2 text-slate-300">|</span>
                  {t("results.version")}: {reportCard.version}
                  <span className="mx-2 text-slate-300">|</span>
                  {t("results.publishedAt")}: {new Date(reportCard.publishedAt).toLocaleDateString()}
                </div>
                <Button type="button" variant="secondary" onClick={() => window.print()}>{t("results.print")}</Button>
              </div>

              <table className="mt-3 w-full text-left text-sm">
                <thead className="text-xs uppercase tracking-wide text-slate-500">
                  <tr>
                    <th className="py-2">{t("results.subject")}</th>
                    <th className="py-2">{t("results.average")}</th>
                    <th className="py-2">{t("results.outcome")}</th>
                    <th className="py-2">{t("results.version")}</th>
                  </tr>
                </thead>
                <tbody>
                  {reportCard.subjects.map((subject) => (
                    <tr key={subject.id} className="border-t border-slate-100">
                      <td className="py-2">{subject.subjectNameEn} / {subject.subjectNameAr}</td>
                      <td className="py-2">{subject.average}</td>
                      <td className="py-2">
                        <span className={`rounded-full px-2 py-0.5 text-xs font-medium ${
                          subject.outcome === "Pass"
                            ? "bg-emerald-100 text-emerald-800"
                            : "bg-red-100 text-red-700"
                        }`}>
                          {subject.outcome === "Pass" ? t("results.pass") : t("results.fail")}
                        </span>
                      </td>
                      <td className="py-2">{subject.version}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : null}
        </section>
      ) : null}
    </div>
  );
}
