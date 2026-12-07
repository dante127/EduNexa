"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { apiFetch, apiJson, formatApiError } from "@/lib/api-client";
import type {
  AuditEntry,
  AuditFilterOptions,
  ReportFilters,
  ReportKey,
  ReportTable
} from "@/lib/reports-types";
import type { AcademicTerm, ClassSection } from "@/lib/structure-types";
import {
  Button,
  CheckboxField,
  ErrorBanner,
  LoadingBlock,
  PageHeader,
  SelectField,
  TextField
} from "@/components/ui";

type Tab = ReportKey | "audit";

const TAB_KEYS: Tab[] = [
  "enrollment",
  "attendance",
  "academic-performance",
  "class-results",
  "fee-collection",
  "outstanding-balances",
  "teacher-workload",
  "transfers-withdrawals",
  "audit"
];

const today = () => new Date().toISOString().slice(0, 10);

const monthStart = () => {
  const now = new Date();
  return new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), 1)).toISOString().slice(0, 10);
};

const PAGE_SIZE = 25;

export default function ReportsPage() {
  const t = useTranslations("reports");
  const locale = useLocale();

  const [tab, setTab] = useState<Tab>("enrollment");
  const [options, setOptions] = useState<ReportFilters | null>(null);
  const [terms, setTerms] = useState<AcademicTerm[]>([]);
  const [loadingOptions, setLoadingOptions] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const [academicYearId, setAcademicYearId] = useState("");
  const [academicTermId, setAcademicTermId] = useState("");
  const [gradeLevelId, setGradeLevelId] = useState("");
  const [sectionId, setSectionId] = useState("");
  const [subjectId, setSubjectId] = useState("");
  const [status, setStatus] = useState("");
  const [search, setSearch] = useState("");
  const [from, setFrom] = useState(monthStart);
  const [to, setTo] = useState(today);
  const [method, setMethod] = useState("");
  const [onlyOutstanding, setOnlyOutstanding] = useState(false);

  const [table, setTable] = useState<ReportTable | null>(null);
  const [page, setPage] = useState(1);
  const [loadingTable, setLoadingTable] = useState(false);
  const [exporting, setExporting] = useState(false);

  // Audit explorer state
  const [auditOptions, setAuditOptions] = useState<AuditFilterOptions | null>(null);
  const [auditEntries, setAuditEntries] = useState<AuditEntry[]>([]);
  const [auditTotal, setAuditTotal] = useState(0);
  const [auditPage, setAuditPage] = useState(1);
  const [auditActor, setAuditActor] = useState("");
  const [auditModule, setAuditModule] = useState("");
  const [auditEntityType, setAuditEntityType] = useState("");
  const [auditEntityId, setAuditEntityId] = useState("");
  const [auditAction, setAuditAction] = useState("");
  const [auditFrom, setAuditFrom] = useState("");
  const [auditTo, setAuditTo] = useState("");
  const [loadingAudit, setLoadingAudit] = useState(false);

  const label = useCallback(
    (english: string, arabic: string) => (locale === "ar" ? arabic : english),
    [locale]
  );

  const loadOptions = useCallback(async () => {
    setLoadError(null);
    try {
      const [filters, audit] = await Promise.all([
        apiJson<ReportFilters>("/api/reports/filters"),
        apiJson<AuditFilterOptions>("/api/audit/filters")
      ]);
      setOptions(filters);
      setAuditOptions(audit);

      const firstYear = filters.academicYears[0];
      if (firstYear) {
        setAcademicYearId((current) => current || firstYear.id);
      }
    } catch (error) {
      setLoadError(formatApiError(t, error));
    } finally {
      setLoadingOptions(false);
    }
  }, [t]);

  useEffect(() => {
    void loadOptions();
  }, [loadOptions]);

  // Terms belong to a year; the filter list alone cannot tell which, so load the year's terms.
  useEffect(() => {
    if (!academicYearId) {
      setTerms([]);
      return;
    }

    let cancelled = false;
    (async () => {
      try {
        const list = await apiJson<AcademicTerm[]>(`/api/academic-years/${academicYearId}/terms`);
        if (cancelled) return;
        setTerms(list);
        setAcademicTermId((current) =>
          current && list.some((term) => term.id === current) ? current : list[0]?.id ?? ""
        );
      } catch (error) {
        if (!cancelled) {
          setActionError(formatApiError(t, error));
        }
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [academicYearId, t]);

  // Sections carry their grade and year, and the filter list DTOs do not, so the select is
  // driven by /api/sections and narrowed client-side to the selected grade/year.
  const [sectionRows, setSectionRows] = useState<ClassSection[]>([]);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const list = await apiJson<ClassSection[]>("/api/sections");
        if (!cancelled) setSectionRows(list);
      } catch (error) {
        if (!cancelled) setActionError(formatApiError(t, error));
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [t]);

  const sections = useMemo(
    () =>
      sectionRows.filter((section) => {
        if (gradeLevelId && section.gradeLevelId !== gradeLevelId) return false;
        if (tab !== "transfers-withdrawals" && academicYearId && section.academicYearId !== academicYearId) {
          return false;
        }
        return true;
      }),
    [academicYearId, gradeLevelId, sectionRows, tab]
  );

  const reportQuery = useCallback(
    (targetPage: number) => {
      const params = new URLSearchParams({ page: String(targetPage), pageSize: String(PAGE_SIZE) });
      const set = (key: string, value: string) => {
        if (value) params.set(key, value);
      };

      switch (tab) {
        case "enrollment":
          set("academicYearId", academicYearId);
          set("gradeLevelId", gradeLevelId);
          set("sectionId", sectionId);
          set("status", status);
          set("search", search);
          break;
        case "attendance":
          params.set("from", from);
          params.set("to", to);
          set("gradeLevelId", gradeLevelId);
          set("sectionId", sectionId);
          set("subjectId", subjectId);
          break;
        case "academic-performance":
        case "class-results":
          set("academicTermId", academicTermId);
          set("gradeLevelId", gradeLevelId);
          set("sectionId", sectionId);
          break;
        case "fee-collection":
          set("academicYearId", academicYearId);
          params.set("from", from);
          params.set("to", to);
          set("method", method);
          break;
        case "outstanding-balances":
          set("academicYearId", academicYearId);
          set("gradeLevelId", gradeLevelId);
          set("sectionId", sectionId);
          if (onlyOutstanding) params.set("onlyOutstanding", "true");
          break;
        case "teacher-workload":
          set("academicYearId", academicYearId);
          break;
        case "transfers-withdrawals":
          set("academicYearId", academicYearId);
          set("from", from);
          set("to", to);
          set("status", status);
          break;
        default:
          break;
      }

      return params;
    },
    [
      academicTermId,
      academicYearId,
      from,
      gradeLevelId,
      method,
      onlyOutstanding,
      search,
      sectionId,
      status,
      subjectId,
      tab,
      to
    ]
  );

  const loadTable = useCallback(
    async (targetPage: number) => {
      if (tab === "audit") {
        return;
      }

      const needsTerm = tab === "academic-performance" || tab === "class-results";
      if (needsTerm && !academicTermId) {
        setTable(null);
        return;
      }

      setLoadingTable(true);
      setActionError(null);
      try {
        const result = await apiJson<ReportTable>(
          `/api/reports/${tab}?${reportQuery(targetPage).toString()}`
        );
        setTable(result);
        setPage(targetPage);
      } catch (error) {
        setActionError(formatApiError(t, error));
      } finally {
        setLoadingTable(false);
      }
    },
    [academicTermId, reportQuery, t, tab]
  );

  useEffect(() => {
    if (tab === "audit") {
      return;
    }
    void loadTable(1);
  }, [tab, loadTable]);

  const auditQuery = useCallback(
    (targetPage: number) => {
      const params = new URLSearchParams({
        page: String(targetPage),
        pageSize: String(PAGE_SIZE)
      });
      const set = (key: string, value: string) => {
        if (value) params.set(key, value);
      };
      set("actor", auditActor);
      set("module", auditModule);
      set("entityType", auditEntityType);
      set("entityId", auditEntityId);
      set("action", auditAction);
      if (auditFrom) params.set("from", `${auditFrom}T00:00:00Z`);
      if (auditTo) params.set("to", `${auditTo}T23:59:59Z`);
      return params;
    },
    [auditAction, auditActor, auditEntityId, auditEntityType, auditFrom, auditModule, auditTo]
  );

  const loadAudit = useCallback(
    async (targetPage: number) => {
      setLoadingAudit(true);
      setActionError(null);
      try {
        const result = await apiJson<{ items: AuditEntry[]; page: number; pageSize: number; total: number }>(
          `/api/audit?${auditQuery(targetPage).toString()}`
        );
        setAuditEntries(result.items);
        setAuditTotal(result.total);
        setAuditPage(targetPage);
      } catch (error) {
        setActionError(formatApiError(t, error));
      } finally {
        setLoadingAudit(false);
      }
    },
    [auditQuery, t]
  );

  useEffect(() => {
    if (tab === "audit") {
      void loadAudit(1);
    }
  }, [tab, loadAudit]);

  const exportReport = async (format: "xlsx" | "html") => {
    if (tab === "audit") {
      await exportAudit();
      return;
    }

    setExporting(true);
    setActionError(null);
    setNotice(null);
    try {
      const params = reportQuery(1);
      params.delete("page");
      params.delete("pageSize");
      params.set("format", format);
      params.set("locale", locale);

      const response = await apiFetch(`/api/reports/${tab}/export?${params.toString()}`);
      if (!response.ok) {
        const problem = (await response.json().catch(() => null)) as { code?: string; title?: string } | null;
        throw Object.assign(new Error(problem?.title ?? "export_failed"), {
          code: problem?.code ?? "unknown"
        });
      }

      if (format === "xlsx") {
        const blob = await response.blob();
        const url = URL.createObjectURL(blob);
        const anchor = window.document.createElement("a");
        anchor.href = url;
        anchor.download = `${tab}-${today()}.xlsx`;
        window.document.body.appendChild(anchor);
        anchor.click();
        anchor.remove();
        URL.revokeObjectURL(url);
        setNotice(t("export.done"));
        return;
      }

      const html = await response.text();
      const printWindow = window.open("", "_blank");
      if (!printWindow) {
        setNotice(t("export.printBlocked"));
        return;
      }
      printWindow.document.open();
      printWindow.document.write(html);
      printWindow.document.close();
      printWindow.focus();
      printWindow.print();
    } catch (error) {
      const code = (error as { code?: string }).code;
      if (code && t.has(`errors.${code}`)) {
        setActionError(t(`errors.${code}`));
      } else {
        setActionError(formatApiError(t, error));
      }
    } finally {
      setExporting(false);
    }
  };

  const exportAudit = async () => {
    setExporting(true);
    setActionError(null);
    setNotice(null);
    try {
      const params = auditQuery(1);
      params.delete("page");
      params.delete("pageSize");
      params.set("locale", locale);

      const response = await apiFetch(`/api/audit/export?${params.toString()}`);
      if (!response.ok) {
        const problem = (await response.json().catch(() => null)) as { code?: string; title?: string } | null;
        throw Object.assign(new Error(problem?.title ?? "export_failed"), {
          code: problem?.code ?? "unknown"
        });
      }

      const blob = await response.blob();
      const url = URL.createObjectURL(blob);
      const anchor = window.document.createElement("a");
      anchor.href = url;
      anchor.download = `audit-trail-${today()}.xlsx`;
      window.document.body.appendChild(anchor);
      anchor.click();
      anchor.remove();
      URL.revokeObjectURL(url);
      setNotice(t("export.done"));
    } catch (error) {
      const code = (error as { code?: string }).code;
      setActionError(code && t.has(`errors.${code}`) ? t(`errors.${code}`) : formatApiError(t, error));
    } finally {
      setExporting(false);
    }
  };

  const resetFilters = () => {
    setGradeLevelId("");
    setSectionId("");
    setSubjectId("");
    setStatus("");
    setSearch("");
    setMethod("");
    setOnlyOutstanding(false);
    setFrom(monthStart());
    setTo(today());
  };

  const needsDates = ["attendance", "fee-collection", "transfers-withdrawals"].includes(tab);
  const needsTerm = tab === "academic-performance" || tab === "class-results";
  const showsGrade = tab !== "fee-collection" && tab !== "teacher-workload";
  const showsStatus = tab === "enrollment" || tab === "transfers-withdrawals";

  if (loadingOptions) {
    return <LoadingBlock message={t("loading")} />;
  }

  if (loadError) {
    return <ErrorBanner message={loadError} />;
  }

  const columns = table?.columns ?? [];
  const rows = table?.rows.items ?? [];
  const totalPages = table ? Math.max(1, Math.ceil(table.rows.total / table.rows.pageSize)) : 1;

  return (
    <div>
      <PageHeader title={t("title")} description={t("description")} />

      <div className="mb-4 flex flex-wrap gap-2" role="tablist" aria-label={t("title")}>
        {TAB_KEYS.map((key) => (
          <button
            key={key}
            type="button"
            role="tab"
            aria-selected={tab === key}
            onClick={() => {
              setTable(null);
              setTab(key);
              setNotice(null);
              setActionError(null);
            }}
            className={`rounded-full px-3 py-1.5 text-sm font-medium focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-slate-900 ${
              tab === key
                ? "bg-slate-900 text-white"
                : "border border-slate-300 bg-white text-slate-700 hover:bg-slate-100"
            }`}
          >
            {t(`tabs.${key}`)}
          </button>
        ))}
      </div>

      {actionError ? <div className="mb-4"><ErrorBanner message={actionError} /></div> : null}
      {notice ? (
        <div
          role="status"
          aria-live="polite"
          className="mb-4 rounded-lg border border-emerald-200 bg-emerald-50 px-3 py-2 text-sm text-emerald-800"
        >
          {notice}
        </div>
      ) : null}

      {tab === "audit" ? (
        <>
          <div className="mb-4 grid gap-3 rounded-xl border border-slate-200 bg-white p-4 md:grid-cols-4">
            <TextField
              label={t("audit.actor")}
              value={auditActor}
              onChange={(event) => setAuditActor(event.target.value)}
              placeholder={t("audit.actorPlaceholder")}
            />
            <SelectField
              label={t("audit.module")}
              value={auditModule}
              onChange={(event) => setAuditModule(event.target.value)}
            >
              <option value="">{t("filters.all")}</option>
              {auditOptions?.modules.map((module) => (
                <option key={module} value={module}>{module}</option>
              ))}
            </SelectField>
            <SelectField
              label={t("audit.entityType")}
              value={auditEntityType}
              onChange={(event) => setAuditEntityType(event.target.value)}
            >
              <option value="">{t("filters.all")}</option>
              {auditOptions?.entityTypes.map((type) => (
                <option key={type} value={type}>{type}</option>
              ))}
            </SelectField>
            <SelectField
              label={t("audit.action")}
              value={auditAction}
              onChange={(event) => setAuditAction(event.target.value)}
            >
              <option value="">{t("filters.all")}</option>
              {auditOptions?.actions.map((action) => (
                <option key={action} value={action}>{action}</option>
              ))}
            </SelectField>
            <TextField
              label={t("audit.entityId")}
              value={auditEntityId}
              onChange={(event) => setAuditEntityId(event.target.value)}
            />
            <TextField
              label={t("filters.from")}
              type="date"
              value={auditFrom}
              onChange={(event) => setAuditFrom(event.target.value)}
            />
            <TextField
              label={t("filters.to")}
              type="date"
              value={auditTo}
              onChange={(event) => setAuditTo(event.target.value)}
            />
            <div className="flex items-end gap-2">
              <Button type="button" onClick={() => void loadAudit(1)} disabled={loadingAudit}>
                {loadingAudit ? t("filters.applying") : t("filters.apply")}
              </Button>
              <Button
                type="button"
                variant="secondary"
                onClick={() => {
                  setAuditActor("");
                  setAuditModule("");
                  setAuditEntityType("");
                  setAuditEntityId("");
                  setAuditAction("");
                  setAuditFrom("");
                  setAuditTo("");
                }}
              >
                {t("filters.reset")}
              </Button>
            </div>
          </div>

          <div className="mb-3 flex items-center justify-between">
            <span className="text-sm text-slate-500">
              {t("table.total", { count: auditTotal })}
            </span>
            <Button type="button" variant="secondary" onClick={() => void exportAudit()} disabled={exporting}>
              {exporting ? t("export.exporting") : t("export.xlsx")}
            </Button>
          </div>

          <div className="overflow-x-auto rounded-xl border border-slate-200 bg-white">
            <table className="min-w-full text-sm">
              <caption className="sr-only">{t("tabs.audit")}</caption>
              <thead className="bg-slate-50 text-slate-600">
                <tr>
                  <th scope="col" className="px-3 py-2 text-start font-medium">{t("audit.when")}</th>
                  <th scope="col" className="px-3 py-2 text-start font-medium">{t("audit.actor")}</th>
                  <th scope="col" className="px-3 py-2 text-start font-medium">{t("audit.action")}</th>
                  <th scope="col" className="px-3 py-2 text-start font-medium">{t("audit.module")}</th>
                  <th scope="col" className="px-3 py-2 text-start font-medium">{t("audit.entityType")}</th>
                  <th scope="col" className="px-3 py-2 text-start font-medium">{t("audit.entityId")}</th>
                  <th scope="col" className="px-3 py-2 text-start font-medium">{t("audit.changes")}</th>
                  <th scope="col" className="px-3 py-2 text-start font-medium">{t("audit.ip")}</th>
                </tr>
              </thead>
              <tbody>
                {auditEntries.length === 0 ? (
                  <tr>
                    <td colSpan={8} className="px-3 py-6 text-center text-slate-500">
                      {t("audit.empty")}
                    </td>
                  </tr>
                ) : (
                  auditEntries.map((entry) => (
                    <tr key={entry.id} className="border-t border-slate-100 align-top">
                      <td className="whitespace-nowrap px-3 py-2 text-slate-600">
                        {new Date(entry.createdAt).toLocaleString(locale)}
                      </td>
                      <td className="px-3 py-2">{entry.actorDisplay ?? entry.actorUserId ?? t("audit.system")}</td>
                      <td className="px-3 py-2">{entry.action}</td>
                      <td className="px-3 py-2">{entry.module}</td>
                      <td className="px-3 py-2">{entry.entityType}</td>
                      <td className="max-w-40 truncate px-3 py-2 font-mono text-xs" title={entry.entityId}>
                        {entry.entityId}
                      </td>
                      <td className="max-w-72 truncate px-3 py-2 font-mono text-xs" title={entry.changes}>
                        {entry.changes}
                      </td>
                      <td className="px-3 py-2 text-xs text-slate-500">{entry.ipAddress ?? "—"}</td>
                    </tr>
                  ))
                )}
              </tbody>
            </table>
          </div>

          <div className="mt-3 flex items-center justify-between">
            <Button
              type="button"
              variant="secondary"
              disabled={auditPage <= 1 || loadingAudit}
              onClick={() => void loadAudit(auditPage - 1)}
            >
              {t("table.prev")}
            </Button>
            <span className="text-sm text-slate-500">
              {t("table.pageOf", { page: auditPage, pages: Math.max(1, Math.ceil(auditTotal / PAGE_SIZE)) })}
            </span>
            <Button
              type="button"
              variant="secondary"
              disabled={auditPage >= Math.ceil(auditTotal / PAGE_SIZE) || loadingAudit}
              onClick={() => void loadAudit(auditPage + 1)}
            >
              {t("table.next")}
            </Button>
          </div>
        </>
      ) : (
        <>
          <div className="mb-4 grid gap-3 rounded-xl border border-slate-200 bg-white p-4 md:grid-cols-4">
            <SelectField
              label={t("filters.academicYear")}
              value={academicYearId}
              onChange={(event) => setAcademicYearId(event.target.value)}
            >
              <option value="">{t("filters.all")}</option>
              {options?.academicYears.map((year) => (
                <option key={year.id} value={year.id}>
                  {label(year.name, year.nameAr)}
                </option>
              ))}
            </SelectField>

            {needsTerm ? (
              <SelectField
                label={t("filters.term")}
                value={academicTermId}
                onChange={(event) => setAcademicTermId(event.target.value)}
              >
                {(terms.length === 0 ? options?.terms ?? [] : terms).map((term) => (
                  <option key={term.id} value={term.id}>
                    {term.name}
                  </option>
                ))}
              </SelectField>
            ) : null}

            {showsGrade ? (
              <SelectField
                label={t("filters.gradeLevel")}
                value={gradeLevelId}
                onChange={(event) => {
                  setGradeLevelId(event.target.value);
                  setSectionId("");
                }}
              >
                <option value="">{t("filters.all")}</option>
                {options?.gradeLevels.map((level) => (
                  <option key={level.id} value={level.id}>
                    {label(level.name, level.nameAr)}
                  </option>
                ))}
              </SelectField>
            ) : null}

            {showsGrade ? (
              <SelectField
                label={t("filters.section")}
                value={sectionId}
                onChange={(event) => setSectionId(event.target.value)}
              >
                <option value="">{t("filters.all")}</option>
                {sections.map((section) => (
                  <option key={section.id} value={section.id}>
                    {section.name}
                  </option>
                ))}
              </SelectField>
            ) : null}

            {tab === "attendance" ? (
              <SelectField
                label={t("filters.subject")}
                value={subjectId}
                onChange={(event) => setSubjectId(event.target.value)}
              >
                <option value="">{t("filters.all")}</option>
                {options?.subjects.map((subject) => (
                  <option key={subject.id} value={subject.id}>
                    {label(subject.name, subject.nameAr)}
                  </option>
                ))}
              </SelectField>
            ) : null}

            {needsDates ? (
              <>
                <TextField
                  label={t("filters.from")}
                  type="date"
                  value={from}
                  onChange={(event) => setFrom(event.target.value)}
                />
                <TextField
                  label={t("filters.to")}
                  type="date"
                  value={to}
                  onChange={(event) => setTo(event.target.value)}
                />
              </>
            ) : null}

            {showsStatus ? (
              <SelectField
                label={t("filters.status")}
                value={status}
                onChange={(event) => setStatus(event.target.value)}
              >
                <option value="">{t("filters.all")}</option>
                {tab === "enrollment" ? (
                  <>
                    <option value="Enrolled">Enrolled</option>
                    <option value="Completed">Completed</option>
                    <option value="Transferred">Transferred</option>
                    <option value="Withdrawn">Withdrawn</option>
                    <option value="Graduated">Graduated</option>
                  </>
                ) : (
                  <>
                    <option value="Withdrawn">Withdrawn</option>
                    <option value="Transferred">Transferred</option>
                    <option value="Graduated">Graduated</option>
                  </>
                )}
              </SelectField>
            ) : null}

            {tab === "enrollment" ? (
              <TextField
                label={t("filters.search")}
                value={search}
                onChange={(event) => setSearch(event.target.value)}
                placeholder={t("filters.searchPlaceholder")}
              />
            ) : null}

            {tab === "fee-collection" ? (
              <SelectField
                label={t("filters.method")}
                value={method}
                onChange={(event) => setMethod(event.target.value)}
              >
                <option value="">{t("filters.all")}</option>
                {["Cash", "BankTransfer", "Cheque", "Card", "Other"].map((option) => (
                  <option key={option} value={option}>{option}</option>
                ))}
              </SelectField>
            ) : null}

            {tab === "outstanding-balances" ? (
              <div className="flex items-end pb-2">
                <CheckboxField
                  label={t("filters.onlyOutstanding")}
                  checked={onlyOutstanding}
                  onChange={(event) => setOnlyOutstanding(event.target.checked)}
                />
              </div>
            ) : null}

            <div className="flex items-end gap-2">
              <Button type="button" onClick={() => void loadTable(1)} disabled={loadingTable}>
                {loadingTable ? t("filters.applying") : t("filters.apply")}
              </Button>
              <Button type="button" variant="secondary" onClick={resetFilters}>
                {t("filters.reset")}
              </Button>
            </div>
          </div>

          <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
            <span className="text-sm text-slate-500">
              {table ? t("table.total", { count: table.rows.total }) : ""}
            </span>
            <div className="flex gap-2">
              <Button
                type="button"
                variant="secondary"
                onClick={() => void exportReport("html")}
                disabled={exporting || !table || table.rows.total === 0}
              >
                {t("export.print")}
              </Button>
              <Button
                type="button"
                onClick={() => void exportReport("xlsx")}
                disabled={exporting || !table || table.rows.total === 0}
              >
                {exporting ? t("export.exporting") : t("export.xlsx")}
              </Button>
            </div>
          </div>

          {loadingTable ? (
            <LoadingBlock message={t("loadingTable")} />
          ) : !table ? (
            <div className="rounded-xl border border-slate-200 bg-white px-4 py-10 text-center text-sm text-slate-500">
              {needsTerm ? t("selectTerm") : t("loadingTable")}
            </div>
          ) : (
            <>
              <div className="mb-2 text-xs text-slate-500">
                {label(table.titleEn, table.titleAr)}
                {table.subtitleEn || table.subtitleAr
                  ? ` · ${label(table.subtitleEn ?? "", table.subtitleAr ?? "")}`
                  : ""}
              </div>
              <div className="overflow-x-auto rounded-xl border border-slate-200 bg-white">
                <table className="min-w-full text-sm">
                  <caption className="sr-only">
                    {label(table.titleEn, table.titleAr)}
                  </caption>
                  <thead className="bg-slate-50 text-slate-600">
                    <tr>
                      {columns.map((column) => (
                        <th
                          key={column.key}
                          scope="col"
                          className={`whitespace-nowrap px-3 py-2 font-medium ${
                            column.numeric ? "text-end" : "text-start"
                          }`}
                        >
                          {label(column.labelEn, column.labelAr)}
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {rows.length === 0 ? (
                      <tr>
                        <td colSpan={columns.length} className="px-3 py-6 text-center text-slate-500">
                          {t("table.noRows")}
                        </td>
                      </tr>
                    ) : (
                      rows.map((row, index) => (
                        <tr key={index} className="border-t border-slate-100">
                          {columns.map((column) => (
                            <td
                              key={column.key}
                              className={`px-3 py-2 ${
                                column.numeric ? "text-end tabular-nums" : "text-start"
                              }`}
                              dir={column.key === "nameAr" ? "rtl" : undefined}
                            >
                              {row[column.key] ?? ""}
                            </td>
                          ))}
                        </tr>
                      ))
                    )}
                  </tbody>
                </table>
              </div>

              <div className="mt-3 flex items-center justify-between">
                <Button
                  type="button"
                  variant="secondary"
                  disabled={page <= 1 || loadingTable}
                  onClick={() => void loadTable(page - 1)}
                >
                  {t("table.prev")}
                </Button>
                <span className="text-sm text-slate-500">
                  {t("table.pageOf", { page, pages: totalPages })}
                </span>
                <Button
                  type="button"
                  variant="secondary"
                  disabled={page >= totalPages || loadingTable}
                  onClick={() => void loadTable(page + 1)}
                >
                  {t("table.next")}
                </Button>
              </div>
            </>
          )}
        </>
      )}
    </div>
  );
}
