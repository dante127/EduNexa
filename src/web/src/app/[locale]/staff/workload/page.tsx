"use client";

import { useCallback, useEffect, useState } from "react";
import { useTranslations } from "next-intl";
import { apiJson, formatApiError } from "@/lib/api-client";
import type { AcademicYear } from "@/lib/structure-types";
import type { StaffWorkload } from "@/lib/staff-types";
import {
  EmptyState,
  ErrorBanner,
  LoadingBlock,
  PageHeader,
  SelectField
} from "@/components/ui";

export default function WorkloadPage() {
  const t = useTranslations("staff");
  const [years, setYears] = useState<AcademicYear[]>([]);
  const [yearId, setYearId] = useState("");
  const [rows, setRows] = useState<StaffWorkload[] | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);

  useEffect(() => {
    void apiJson<AcademicYear[]>("/api/academic-years")
      .then((data) => {
        setYears(data);
        setYearId((current) => current || data.find((year) => year.status === "Active")?.id || data[0]?.id || "");
      })
      .catch((error) => setLoadError(formatApiError(t, error)));
  }, [t]);

  const load = useCallback(async () => {
    if (!yearId) {
      setRows([]);
      return;
    }
    setLoadError(null);
    try {
      setRows(await apiJson<StaffWorkload[]>(`/api/timetable/workload?academicYearId=${yearId}`));
    } catch (error) {
      setLoadError(formatApiError(t, error));
    }
  }, [yearId, t]);

  useEffect(() => { void load(); }, [load]);

  return (
    <div>
      <PageHeader title={t("workload.title")} description={t("workload.description")} />
      {loadError ? <ErrorBanner message={loadError} /> : null}
      <div className="mb-4 max-w-sm">
        <SelectField label={t("common.academicYear")} value={yearId} onChange={(event) => setYearId(event.target.value)}>
          {years.map((year) => <option key={year.id} value={year.id}>{year.name}</option>)}
        </SelectField>
      </div>
      {rows === null ? (
        <LoadingBlock message={t("common.loading")} />
      ) : rows.length === 0 ? (
        <EmptyState message={t("workload.empty")} />
      ) : (
        <div className="overflow-hidden rounded-xl border border-slate-200 bg-white">
          <table className="w-full text-sm">
            <thead className="bg-slate-50 text-xs uppercase text-slate-500">
              <tr>
                <th className="px-4 py-3 text-start">{t("common.employeeNumber")}</th>
                <th className="px-4 py-3 text-start">{t("common.teacher")}</th>
                <th className="px-4 py-3 text-start">{t("workload.assignments")}</th>
                <th className="px-4 py-3 text-start">{t("workload.periods")}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {rows.map((row) => (
                <tr key={row.staffMemberId}>
                  <td className="px-4 py-3 font-medium">{row.employeeNumber}</td>
                  <td className="px-4 py-3">{row.displayName}</td>
                  <td className="px-4 py-3">{row.assignmentCount}</td>
                  <td className="px-4 py-3">{row.periodsPerWeek}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}
