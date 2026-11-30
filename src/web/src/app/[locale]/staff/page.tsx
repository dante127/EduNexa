"use client";

import { useCallback, useEffect, useState } from "react";
import { zodResolver } from "@hookform/resolvers/zod";
import { useTranslations } from "next-intl";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { apiJson, formatApiError } from "@/lib/api-client";
import type { StaffMember } from "@/lib/staff-types";
import {
  Button,
  EmptyState,
  ErrorBanner,
  LoadingBlock,
  Modal,
  PageHeader,
  SelectField,
  StatusBadge,
  TextField,
  statusTone
} from "@/components/ui";

const staffSchema = z.object({
  firstNameEn: z.string().min(1).max(100),
  lastNameEn: z.string().min(1).max(100),
  firstNameAr: z.string().min(1).max(100),
  lastNameAr: z.string().min(1).max(100),
  position: z.string().min(1).max(100),
  department: z.string().max(100).optional(),
  hireDate: z.string().min(1),
  contractType: z.enum(["FullTime", "PartTime", "Contract"]),
  status: z.enum(["Active", "OnLeave", "Terminated"]),
  phone: z.string().max(30).optional(),
  email: z.string().max(200).optional(),
  emergencyContact: z.string().max(200).optional(),
  notes: z.string().max(500).optional()
});

type StaffFormValues = z.infer<typeof staffSchema>;

export default function StaffPage() {
  const t = useTranslations("staff");
  const [items, setItems] = useState<StaffMember[] | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [formOpen, setFormOpen] = useState(false);
  const [editing, setEditing] = useState<StaffMember | null>(null);
  const [search, setSearch] = useState("");
  const [status, setStatus] = useState("");

  const load = useCallback(async () => {
    setLoadError(null);
    try {
      const query = new URLSearchParams();
      if (search) query.set("search", search);
      if (status) query.set("status", status);
      const suffix = query.toString() ? `?${query}` : "";
      const result = await apiJson<{ items: StaffMember[]; total: number }>(`/api/staff${suffix}`);
      setItems(result.items);
    } catch (error) {
      setLoadError(formatApiError(t, error));
    }
  }, [search, status, t]);

  useEffect(() => {
    void load();
  }, [load]);

  return (
    <div>
      <PageHeader
        title={t("list.title")}
        description={t("list.description")}
        actions={
          <Button onClick={() => { setEditing(null); setFormOpen(true); }}>
            {t("list.create")}
          </Button>
        }
      />

      <div className="mb-4 flex flex-wrap gap-2">
        <TextField
          label={t("list.search")}
          value={search}
          onChange={(event) => setSearch(event.target.value)}
        />
        <SelectField label={t("list.status")} value={status} onChange={(event) => setStatus(event.target.value)}>
          <option value="">{t("common.all")}</option>
          <option value="Active">{t("common.active")}</option>
          <option value="OnLeave">{t("list.onLeave")}</option>
          <option value="Terminated">{t("list.terminated")}</option>
        </SelectField>
      </div>

      {loadError ? <ErrorBanner message={loadError} /> : null}

      {items === null ? (
        <LoadingBlock message={t("common.loading")} />
      ) : items.length === 0 ? (
        <EmptyState message={t("list.empty")} />
      ) : (
        <div className="overflow-hidden rounded-xl border border-slate-200 bg-white">
          <table className="w-full text-sm">
            <thead className="bg-slate-50 text-xs uppercase text-slate-500">
              <tr>
                <th className="px-4 py-3 text-start">{t("list.employeeNumber")}</th>
                <th className="px-4 py-3 text-start">{t("list.name")}</th>
                <th className="px-4 py-3 text-start">{t("list.position")}</th>
                <th className="px-4 py-3 text-start">{t("list.status")}</th>
                <th className="px-4 py-3 text-end">{t("common.actions")}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {items.map((member) => (
                <tr key={member.id}>
                  <td className="px-4 py-3 font-medium">{member.employeeNumber}</td>
                  <td className="px-4 py-3">
                    {member.firstNameEn} {member.lastNameEn}
                  </td>
                  <td className="px-4 py-3 text-slate-600">{member.position}</td>
                  <td className="px-4 py-3">
                    <StatusBadge tone={statusTone(member.status)} label={t(`list.statuses.${member.status}`)} />
                  </td>
                  <td className="px-4 py-3">
                    <div className="flex justify-end">
                      <Button
                        variant="secondary"
                        onClick={() => { setEditing(member); setFormOpen(true); }}
                      >
                        {t("common.edit")}
                      </Button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <StaffFormModal
        open={formOpen}
        editing={editing}
        onClose={() => setFormOpen(false)}
        onSaved={async () => {
          setFormOpen(false);
          await load();
        }}
      />
    </div>
  );
}

function StaffFormModal({
  open,
  editing,
  onClose,
  onSaved
}: {
  open: boolean;
  editing: StaffMember | null;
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
  } = useForm<StaffFormValues>({
    resolver: zodResolver(staffSchema),
    defaultValues: {
      firstNameEn: "",
      lastNameEn: "",
      firstNameAr: "",
      lastNameAr: "",
      position: "",
      department: "",
      hireDate: "",
      contractType: "FullTime",
      status: "Active",
      phone: "",
      email: "",
      emergencyContact: "",
      notes: ""
    }
  });

  useEffect(() => {
    if (open) {
      reset(
        editing
          ? {
              firstNameEn: editing.firstNameEn,
              lastNameEn: editing.lastNameEn,
              firstNameAr: editing.firstNameAr,
              lastNameAr: editing.lastNameAr,
              position: editing.position,
              department: editing.department ?? "",
              hireDate: editing.hireDate,
              contractType: editing.contractType as StaffFormValues["contractType"],
              status: editing.status as StaffFormValues["status"],
              phone: editing.phone ?? "",
              email: editing.email ?? "",
              emergencyContact: editing.emergencyContact ?? "",
              notes: editing.notes ?? ""
            }
          : {
              firstNameEn: "",
              lastNameEn: "",
              firstNameAr: "",
              lastNameAr: "",
              position: "",
              department: "",
              hireDate: "",
              contractType: "FullTime",
              status: "Active",
              phone: "",
              email: "",
              emergencyContact: "",
              notes: ""
            }
      );
      setServerError(null);
    }
  }, [open, editing, reset]);

  const onSubmit = async (values: StaffFormValues) => {
    setServerError(null);
    try {
      const payload = {
        ...values,
        department: values.department || null,
        phone: values.phone || null,
        email: values.email || null,
        emergencyContact: values.emergencyContact || null,
        notes: values.notes || null
      };
      if (editing) {
        await apiJson(`/api/staff/${editing.id}`, {
          method: "PUT",
          body: JSON.stringify({ id: editing.id, ...payload })
        });
      } else {
        await apiJson("/api/staff", { method: "POST", body: JSON.stringify(payload) });
      }
      await onSaved();
    } catch (error) {
      setServerError(formatApiError(t, error));
    }
  };

  return (
    <Modal
      open={open}
      title={editing ? t("list.editTitle") : t("list.createTitle")}
      onClose={onClose}
    >
      <form className="space-y-4" onSubmit={handleSubmit(onSubmit)} noValidate>
        <div className="grid grid-cols-2 gap-3">
          <TextField label={t("list.firstNameEn")} error={errors.firstNameEn ? t("common.required") : undefined} {...register("firstNameEn")} />
          <TextField label={t("list.lastNameEn")} error={errors.lastNameEn ? t("common.required") : undefined} {...register("lastNameEn")} />
          <TextField label={t("list.firstNameAr")} error={errors.firstNameAr ? t("common.required") : undefined} {...register("firstNameAr")} />
          <TextField label={t("list.lastNameAr")} error={errors.lastNameAr ? t("common.required") : undefined} {...register("lastNameAr")} />
        </div>
        <TextField label={t("list.position")} error={errors.position ? t("common.required") : undefined} {...register("position")} />
        <TextField label={t("list.department")} {...register("department")} />
        <TextField type="date" label={t("list.hireDate")} error={errors.hireDate ? t("common.required") : undefined} {...register("hireDate")} />
        <div className="grid grid-cols-2 gap-3">
          <SelectField label={t("list.contractType")} {...register("contractType")}>
            <option value="FullTime">{t("list.contractTypes.FullTime")}</option>
            <option value="PartTime">{t("list.contractTypes.PartTime")}</option>
            <option value="Contract">{t("list.contractTypes.Contract")}</option>
          </SelectField>
          <SelectField label={t("list.status")} {...register("status")}>
            <option value="Active">{t("common.active")}</option>
            <option value="OnLeave">{t("list.onLeave")}</option>
            <option value="Terminated">{t("list.terminated")}</option>
          </SelectField>
        </div>
        <TextField label={t("list.phone")} {...register("phone")} />
        <TextField type="email" label={t("list.email")} error={errors.email ? t("common.invalidEmail") : undefined} {...register("email")} />
        <TextField label={t("list.emergencyContact")} {...register("emergencyContact")} />
        <TextField label={t("list.notes")} {...register("notes")} />
        {serverError ? <ErrorBanner message={serverError} /> : null}
        <div className="flex justify-end gap-2">
          <Button type="button" variant="secondary" onClick={onClose}>
            {t("common.cancel")}
          </Button>
          <Button type="submit" disabled={isSubmitting}>
            {isSubmitting ? t("common.saving") : t("common.save")}
          </Button>
        </div>
      </form>
    </Modal>
  );
}
