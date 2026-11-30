"use client";

import { useCallback, useEffect, useState } from "react";
import { zodResolver } from "@hookform/resolvers/zod";
import { useTranslations } from "next-intl";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { apiJson, formatApiError } from "@/lib/api-client";
import type { AcademicYear, ClassSection, Subject } from "@/lib/structure-types";
import type { StaffMember, TeacherAssignment } from "@/lib/staff-types";
import {
  Button,
  ConfirmDialog,
  EmptyState,
  ErrorBanner,
  LoadingBlock,
  Modal,
  PageHeader,
  SelectField
} from "@/components/ui";

const assignmentSchema = z.object({
  academicYearId: z.string().min(1),
  staffMemberId: z.string().min(1),
  subjectId: z.string().min(1),
  classSectionId: z.string().min(1)
});

type AssignmentFormValues = z.infer<typeof assignmentSchema>;

export default function AssignmentsPage() {
  const t = useTranslations("staff");
  const [items, setItems] = useState<TeacherAssignment[] | null>(null);
  const [years, setYears] = useState<AcademicYear[]>([]);
  const [staff, setStaff] = useState<StaffMember[]>([]);
  const [subjects, setSubjects] = useState<Subject[]>([]);
  const [sections, setSections] = useState<ClassSection[]>([]);
  const [yearId, setYearId] = useState("");
  const [formOpen, setFormOpen] = useState(false);
  const [deleting, setDeleting] = useState<TeacherAssignment | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [serverError, setServerError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoadError(null);
    try {
      const [yearsData, staffData, subjectsData] = await Promise.all([
        apiJson<AcademicYear[]>("/api/academic-years"),
        apiJson<{ items: StaffMember[] }>("/api/staff?status=Active&pageSize=100"),
        apiJson<Subject[]>("/api/subjects")
      ]);
      setYears(yearsData);
      setStaff(staffData.items);
      setSubjects(subjectsData);
      setYearId((current) => current || yearsData.find((year) => year.status === "Active")?.id || yearsData[0]?.id || "");
    } catch (error) {
      setLoadError(formatApiError(t, error));
    }
  }, [t]);

  const loadAssignments = useCallback(async () => {
    if (!yearId) {
      setItems([]);
      return;
    }
    try {
      setItems(await apiJson<TeacherAssignment[]>(`/api/teacher-assignments?academicYearId=${yearId}`));
    } catch (error) {
      setLoadError(formatApiError(t, error));
    }
  }, [yearId, t]);

  useEffect(() => { void load(); }, [load]);
  useEffect(() => { void loadAssignments(); }, [loadAssignments]);

  useEffect(() => {
    if (!yearId) {
      setSections([]);
      return;
    }
    void apiJson<ClassSection[]>(`/api/sections?academicYearId=${yearId}`)
      .then(setSections)
      .catch((error) => setLoadError(formatApiError(t, error)));
  }, [yearId, t]);

  const nameFor = (collection: { id: string }[], id: string, fallback: string) => {
    const found = collection.find((item) => item.id === id) as Record<string, unknown> | undefined;
    if (!found) return id;
    return (
      (found.firstNameEn && found.lastNameEn
        ? `${found.firstNameEn} ${found.lastNameEn}`
        : found.nameEn || found.name || fallback) as string
    );
  };

  const remove = async () => {
    if (!deleting) return;
    try {
      await apiJson(`/api/teacher-assignments/${deleting.id}`, { method: "DELETE" });
      setDeleting(null);
      await loadAssignments();
    } catch (error) {
      setServerError(formatApiError(t, error));
    }
  };

  return (
    <div>
      <PageHeader
        title={t("assignments.title")}
        description={t("assignments.description")}
        actions={
          <Button onClick={() => { setFormOpen(true); }} disabled={!yearId}>
            {t("assignments.create")}
          </Button>
        }
      />

      {loadError ? <ErrorBanner message={loadError} /> : null}

      <div className="mb-4 max-w-sm">
        <SelectField label={t("common.academicYear")} value={yearId} onChange={(event) => setYearId(event.target.value)}>
          {years.map((year) => (
            <option key={year.id} value={year.id}>{year.name}</option>
          ))}
        </SelectField>
      </div>

      {items === null ? (
        <LoadingBlock message={t("common.loading")} />
      ) : items.length === 0 ? (
        <EmptyState message={t("assignments.empty")} />
      ) : (
        <div className="overflow-hidden rounded-xl border border-slate-200 bg-white">
          <table className="w-full text-sm">
            <thead className="bg-slate-50 text-xs uppercase text-slate-500">
              <tr>
                <th className="px-4 py-3 text-start">{t("common.teacher")}</th>
                <th className="px-4 py-3 text-start">{t("common.subject")}</th>
                <th className="px-4 py-3 text-start">{t("common.section")}</th>
                <th className="px-4 py-3 text-end">{t("common.actions")}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {items.map((assignment) => (
                <tr key={assignment.id}>
                  <td className="px-4 py-3 font-medium">{nameFor(staff, assignment.staffMemberId, t("common.teacher"))}</td>
                  <td className="px-4 py-3">{nameFor(subjects, assignment.subjectId, t("common.subject"))}</td>
                  <td className="px-4 py-3">{nameFor(sections, assignment.classSectionId, t("common.section"))}</td>
                  <td className="px-4 py-3">
                    <div className="flex justify-end">
                      <Button variant="secondary" onClick={() => setDeleting(assignment)}>
                        {t("common.delete")}
                      </Button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <AssignmentFormModal
        open={formOpen}
        yearId={yearId}
        staff={staff}
        subjects={subjects}
        sections={sections}
        onClose={() => setFormOpen(false)}
        onSaved={async () => {
          setFormOpen(false);
          await loadAssignments();
        }}
      />

      {serverError ? <ErrorBanner message={serverError} /> : null}
      <ConfirmDialog
        open={deleting !== null}
        title={t("assignments.deleteTitle")}
        message={t("assignments.deleteMessage")}
        confirmLabel={t("common.delete")}
        cancelLabel={t("common.cancel")}
        danger
        onConfirm={() => void remove()}
        onCancel={() => setDeleting(null)}
      />
    </div>
  );
}

function AssignmentFormModal({
  open,
  yearId,
  staff,
  subjects,
  sections,
  onClose,
  onSaved
}: {
  open: boolean;
  yearId: string;
  staff: StaffMember[];
  subjects: Subject[];
  sections: ClassSection[];
  onClose: () => void;
  onSaved: () => void | Promise<void>;
}) {
  const t = useTranslations("staff");
  const [serverError, setServerError] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    reset,
    formState: { errors, isSubmitting }
  } = useForm<AssignmentFormValues>({
    resolver: zodResolver(assignmentSchema),
    defaultValues: { academicYearId: yearId, staffMemberId: "", subjectId: "", classSectionId: "" }
  });

  useEffect(() => {
    if (open) {
      reset({ academicYearId: yearId, staffMemberId: "", subjectId: "", classSectionId: "" });
      setServerError(null);
    }
  }, [open, yearId, reset]);

  const onSubmit = async (values: AssignmentFormValues) => {
    setServerError(null);
    try {
      await apiJson("/api/teacher-assignments", { method: "POST", body: JSON.stringify(values) });
      await onSaved();
    } catch (error) {
      setServerError(formatApiError(t, error));
    }
  };

  return (
    <Modal open={open} title={t("assignments.createTitle")} onClose={onClose}>
      <form className="space-y-4" onSubmit={handleSubmit(onSubmit)} noValidate>
        <SelectField label={t("common.teacher")} error={errors.staffMemberId ? t("common.required") : undefined} {...register("staffMemberId")}>
          <option value="">{t("common.select")}</option>
          {staff.map((member) => (
            <option key={member.id} value={member.id}>{member.firstNameEn} {member.lastNameEn}</option>
          ))}
        </SelectField>
        <SelectField label={t("common.subject")} error={errors.subjectId ? t("common.required") : undefined} {...register("subjectId")}>
          <option value="">{t("common.select")}</option>
          {subjects.filter((subject) => subject.isActive).map((subject) => (
            <option key={subject.id} value={subject.id}>{subject.nameEn}</option>
          ))}
        </SelectField>
        <SelectField label={t("common.section")} error={errors.classSectionId ? t("common.required") : undefined} {...register("classSectionId")}>
          <option value="">{t("common.select")}</option>
          {sections.map((section) => (
            <option key={section.id} value={section.id}>{section.name}</option>
          ))}
        </SelectField>
        {serverError ? <ErrorBanner message={serverError} /> : null}
        <div className="flex justify-end gap-2">
          <Button type="button" variant="secondary" onClick={onClose}>{t("common.cancel")}</Button>
          <Button type="submit" disabled={isSubmitting}>
            {isSubmitting ? t("common.saving") : t("common.save")}
          </Button>
        </div>
      </form>
    </Modal>
  );
}
