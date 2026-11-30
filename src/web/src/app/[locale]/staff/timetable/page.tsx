"use client";

import { useCallback, useEffect, useState } from "react";
import { zodResolver } from "@hookform/resolvers/zod";
import { useTranslations } from "next-intl";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { apiJson, formatApiError } from "@/lib/api-client";
import type { AcademicTerm, AcademicYear, ClassSection, Classroom, Subject } from "@/lib/structure-types";
import type { StaffMember, TimetableSlot } from "@/lib/staff-types";
import {
  Button,
  ConfirmDialog,
  EmptyState,
  ErrorBanner,
  LoadingBlock,
  Modal,
  PageHeader,
  SelectField,
  TextField
} from "@/components/ui";

const slotSchema = z.object({
  academicTermId: z.string().min(1),
  classSectionId: z.string().min(1),
  subjectId: z.string().min(1),
  staffMemberId: z.string().min(1),
  classroomId: z.string().min(1),
  dayOfWeek: z.string().min(1),
  startTime: z.string().min(1),
  endTime: z.string().min(1)
});

type SlotFormValues = z.infer<typeof slotSchema>;

export default function TimetablePage() {
  const t = useTranslations("staff");
  const [items, setItems] = useState<TimetableSlot[] | null>(null);
  const [years, setYears] = useState<AcademicYear[]>([]);
  const [terms, setTerms] = useState<AcademicTerm[]>([]);
  const [sections, setSections] = useState<ClassSection[]>([]);
  const [subjects, setSubjects] = useState<Subject[]>([]);
  const [classrooms, setClassrooms] = useState<Classroom[]>([]);
  const [staff, setStaff] = useState<StaffMember[]>([]);
  const [yearId, setYearId] = useState("");
  const [termId, setTermId] = useState("");
  const [formOpen, setFormOpen] = useState(false);
  const [deleting, setDeleting] = useState<TimetableSlot | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [serverError, setServerError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoadError(null);
    try {
      const [yearsData, subjectsData, roomsData, staffData] = await Promise.all([
        apiJson<AcademicYear[]>("/api/academic-years"),
        apiJson<Subject[]>("/api/subjects"),
        apiJson<Classroom[]>("/api/classrooms"),
        apiJson<{ items: StaffMember[] }>("/api/staff?status=Active&pageSize=100")
      ]);
      setYears(yearsData);
      setSubjects(subjectsData);
      setClassrooms(roomsData);
      setStaff(staffData.items);
      setYearId((current) => current || yearsData.find((year) => year.status === "Active")?.id || yearsData[0]?.id || "");
    } catch (error) {
      setLoadError(formatApiError(t, error));
    }
  }, [t]);

  useEffect(() => { void load(); }, [load]);

  useEffect(() => {
    if (!yearId) {
      setTerms([]);
      setSections([]);
      setTermId("");
      return;
    }
    Promise.all([
      apiJson<AcademicTerm[]>(`/api/academic-years/${yearId}/terms`),
      apiJson<ClassSection[]>(`/api/sections?academicYearId=${yearId}`)
    ])
      .then(([termsData, sectionsData]) => {
        setTerms(termsData);
        setSections(sectionsData);
        setTermId((current) => current || termsData.find((term) => term.status === "Active")?.id || "");
      })
      .catch((error) => setLoadError(formatApiError(t, error)));
  }, [yearId, t]);

  const loadSlots = useCallback(async () => {
    if (!yearId) {
      setItems([]);
      return;
    }
    try {
      const query = new URLSearchParams({ academicYearId: yearId });
      if (termId) query.set("academicTermId", termId);
      setItems(await apiJson<TimetableSlot[]>(`/api/timetable/slots?${query}`));
    } catch (error) {
      setLoadError(formatApiError(t, error));
    }
  }, [yearId, termId, t]);

  useEffect(() => { void loadSlots(); }, [loadSlots]);

  const nameFor = (collection: { id: string }[], id: string, fallback: string) => {
    const found = collection.find((item) => item.id === id) as Record<string, unknown> | undefined;
    if (!found) return id;
    return ((found.firstNameEn && found.lastNameEn
      ? `${found.firstNameEn} ${found.lastNameEn}`
      : found.nameEn || found.name || fallback) as string);
  };

  const remove = async () => {
    if (!deleting) return;
    try {
      await apiJson(`/api/timetable/slots/${deleting.id}`, { method: "DELETE" });
      setDeleting(null);
      await loadSlots();
    } catch (error) {
      setServerError(formatApiError(t, error));
    }
  };

  return (
    <div>
      <PageHeader
        title={t("timetable.title")}
        description={t("timetable.description")}
        actions={
          <Button onClick={() => { setFormOpen(true); }} disabled={!yearId || !termId}>
            {t("timetable.create")}
          </Button>
        }
      />

      {loadError ? <ErrorBanner message={loadError} /> : null}
      {serverError ? <ErrorBanner message={serverError} /> : null}

      <div className="mb-4 flex flex-wrap gap-3">
        <div className="w-56">
          <SelectField label={t("common.academicYear")} value={yearId} onChange={(event) => { setYearId(event.target.value); setTermId(""); }}>
            {years.map((year) => <option key={year.id} value={year.id}>{year.name}</option>)}
          </SelectField>
        </div>
        <div className="w-56">
          <SelectField label={t("common.term")} value={termId} onChange={(event) => setTermId(event.target.value)}>
            <option value="">{t("common.all")}</option>
            {terms.map((term) => <option key={term.id} value={term.id}>{term.name}</option>)}
          </SelectField>
        </div>
      </div>

      {items === null ? (
        <LoadingBlock message={t("common.loading")} />
      ) : items.length === 0 ? (
        <EmptyState message={t("timetable.empty")} />
      ) : (
        <div className="overflow-hidden rounded-xl border border-slate-200 bg-white">
          <table className="w-full text-sm">
            <thead className="bg-slate-50 text-xs uppercase text-slate-500">
              <tr>
                <th className="px-4 py-3 text-start">{t("common.day")}</th>
                <th className="px-4 py-3 text-start">{t("common.time")}</th>
                <th className="px-4 py-3 text-start">{t("common.teacher")}</th>
                <th className="px-4 py-3 text-start">{t("common.subject")}</th>
                <th className="px-4 py-3 text-start">{t("common.section")}</th>
                <th className="px-4 py-3 text-start">{t("common.classroom")}</th>
                <th className="px-4 py-3 text-end">{t("common.actions")}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {items.map((slot) => (
                <tr key={slot.id}>
                  <td className="px-4 py-3 font-medium">{t(`timetable.days.${slot.dayOfWeek}`)}</td>
                  <td className="px-4 py-3">{slot.startTime.slice(0, 5)}–{slot.endTime.slice(0, 5)}</td>
                  <td className="px-4 py-3">{nameFor(staff, slot.staffMemberId, t("common.teacher"))}</td>
                  <td className="px-4 py-3">{nameFor(subjects, slot.subjectId, t("common.subject"))}</td>
                  <td className="px-4 py-3">{nameFor(sections, slot.classSectionId, t("common.section"))}</td>
                  <td className="px-4 py-3">{nameFor(classrooms, slot.classroomId, t("common.classroom"))}</td>
                  <td className="px-4 py-3">
                    <div className="flex justify-end">
                      <Button variant="secondary" onClick={() => setDeleting(slot)}>{t("common.delete")}</Button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <SlotFormModal
        open={formOpen}
        yearId={yearId}
        terms={terms}
        sections={sections}
        subjects={subjects}
        classrooms={classrooms}
        staff={staff}
        onClose={() => setFormOpen(false)}
        onSaved={async () => {
          setFormOpen(false);
          await loadSlots();
        }}
      />

      <ConfirmDialog
        open={deleting !== null}
        title={t("timetable.deleteTitle")}
        message={t("timetable.deleteMessage")}
        confirmLabel={t("common.delete")}
        cancelLabel={t("common.cancel")}
        danger
        onConfirm={() => void remove()}
        onCancel={() => setDeleting(null)}
      />
    </div>
  );
}

function SlotFormModal({
  open,
  yearId,
  terms,
  sections,
  subjects,
  classrooms,
  staff,
  onClose,
  onSaved
}: {
  open: boolean;
  yearId: string;
  terms: AcademicTerm[];
  sections: ClassSection[];
  subjects: Subject[];
  classrooms: Classroom[];
  staff: StaffMember[];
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
  } = useForm<SlotFormValues>({
    resolver: zodResolver(slotSchema),
    defaultValues: {
      academicTermId: "",
      classSectionId: "",
      subjectId: "",
      staffMemberId: "",
      classroomId: "",
      dayOfWeek: "0",
      startTime: "08:00",
      endTime: "09:00"
    }
  });

  useEffect(() => {
    if (open) {
      reset({
        academicTermId: terms[0]?.id ?? "",
        classSectionId: "",
        subjectId: "",
        staffMemberId: "",
        classroomId: "",
        dayOfWeek: "0",
        startTime: "08:00",
        endTime: "09:00"
      });
      setServerError(null);
    }
  }, [open, terms, reset]);

  const onSubmit = async (values: SlotFormValues) => {
    setServerError(null);
    try {
      await apiJson("/api/timetable/slots", {
        method: "POST",
        body: JSON.stringify({
          academicYearId: yearId,
          academicTermId: values.academicTermId,
          classSectionId: values.classSectionId,
          subjectId: values.subjectId,
          staffMemberId: values.staffMemberId,
          classroomId: values.classroomId,
          dayOfWeek: Number(values.dayOfWeek),
          startTime: values.startTime,
          endTime: values.endTime
        })
      });
      await onSaved();
    } catch (error) {
      setServerError(formatApiError(t, error));
    }
  };

  return (
    <Modal open={open} title={t("timetable.createTitle")} onClose={onClose}>
      <form className="space-y-4" onSubmit={handleSubmit(onSubmit)} noValidate>
        <SelectField label={t("common.term")} error={errors.academicTermId ? t("common.required") : undefined} {...register("academicTermId")}>
          <option value="">{t("common.select")}</option>
          {terms.map((term) => <option key={term.id} value={term.id}>{term.name}</option>)}
        </SelectField>
        <div className="grid grid-cols-2 gap-3">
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
            {sections.map((section) => <option key={section.id} value={section.id}>{section.name}</option>)}
          </SelectField>
          <SelectField label={t("common.classroom")} error={errors.classroomId ? t("common.required") : undefined} {...register("classroomId")}>
            <option value="">{t("common.select")}</option>
            {classrooms.filter((room) => room.isActive).map((room) => <option key={room.id} value={room.id}>{room.name}</option>)}
          </SelectField>
        </div>
        <div className="grid grid-cols-3 gap-3">
          <SelectField label={t("common.day")} {...register("dayOfWeek")}>
            {[0, 1, 2, 3, 4, 5, 6].map((day) => (
              <option key={day} value={day}>{t(`timetable.days.${day}`)}</option>
            ))}
          </SelectField>
          <TextField type="time" label={t("timetable.startTime")} {...register("startTime")} />
          <TextField type="time" label={t("timetable.endTime")} {...register("endTime")} />
        </div>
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
