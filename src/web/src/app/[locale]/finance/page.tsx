"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import { useTranslations } from "next-intl";
import { apiJson, formatApiError } from "@/lib/api-client";
import type {
  DiscountGrant,
  FeeStructure,
  FinanceSummary,
  Invoice,
  Payment,
  StudentBalance
} from "@/lib/finance-types";
import type { AcademicYear, ClassSection, GradeLevel } from "@/lib/structure-types";
import type { Paged, StudentSummary } from "@/lib/students-types";
import { Button, ErrorBanner, LoadingBlock, PageHeader, SelectField, TextField } from "@/components/ui";

type Tab = "invoices" | "payments" | "fees" | "summary";
type Method = "Cash" | "BankTransfer" | "Cheque" | "Card" | "Other";

const METHODS: Method[] = ["Cash", "BankTransfer", "Cheque", "Card", "Other"];

const today = () => new Date().toISOString().slice(0, 10);

const addDays = (days: number) => new Date(Date.now() + days * 86_400_000).toISOString().slice(0, 10);

export default function FinancePage() {
  const t = useTranslations("finance");
  const tc = useTranslations("finance.common");

  const [tab, setTab] = useState<Tab>("invoices");
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);

  const [years, setYears] = useState<AcademicYear[]>([]);
  const [gradeLevels, setGradeLevels] = useState<GradeLevel[]>([]);
  const [sections, setSections] = useState<ClassSection[]>([]);
  const [students, setStudents] = useState<StudentSummary[]>([]);

  const [yearId, setYearId] = useState("");
  const [gradeLevelId, setGradeLevelId] = useState("");
  const [sectionId, setSectionId] = useState("");

  // Invoices
  const [invoices, setInvoices] = useState<Invoice[]>([]);
  const [invoiceStatus, setInvoiceStatus] = useState("");
  const [selectedInvoice, setSelectedInvoice] = useState<Invoice | null>(null);
  const [issueDate, setIssueDate] = useState(today);
  const [dueDate, setDueDate] = useState(() => addDays(30));
  const [installmentCount, setInstallmentCount] = useState("3");
  const [generating, setGenerating] = useState(false);
  const [voidInvoiceReason, setVoidInvoiceReason] = useState("");
  const [voidingInvoice, setVoidingInvoice] = useState(false);

  // Payments
  const [payments, setPayments] = useState<Payment[]>([]);
  const [payStudentId, setPayStudentId] = useState("");
  const [payAmount, setPayAmount] = useState("");
  const [payMethod, setPayMethod] = useState<Method>("Cash");
  const [payDate, setPayDate] = useState(today);
  const [payNotes, setPayNotes] = useState("");
  const [payInvoiceId, setPayInvoiceId] = useState("");
  const [payAllocation, setPayAllocation] = useState("");
  const [posting, setPosting] = useState(false);
  const [voidPaymentReason, setVoidPaymentReason] = useState("");
  const [refundPaymentId, setRefundPaymentId] = useState<string | null>(null);
  const [refundAmount, setRefundAmount] = useState("");
  const [refundReason, setRefundReason] = useState("");
  const [refundMethod, setRefundMethod] = useState<Method>("Cash");

  // Fees & discounts
  const [fees, setFees] = useState<FeeStructure[]>([]);
  const [feeType, setFeeType] = useState("Tuition");
  const [feeName, setFeeName] = useState("");
  const [feeAmount, setFeeAmount] = useState("");
  const [savingFee, setSavingFee] = useState(false);
  const [grants, setGrants] = useState<DiscountGrant[]>([]);
  const [grantStudentId, setGrantStudentId] = useState("");
  const [grantKind, setGrantKind] = useState<DiscountGrant["kind"]>("Scholarship");
  const [grantValueType, setGrantValueType] = useState<"Percent" | "Amount">("Percent");
  const [grantValue, setGrantValue] = useState("");
  const [grantReason, setGrantReason] = useState("");
  const [grantStartsOn, setGrantStartsOn] = useState(today);
  const [grantEndsOn, setGrantEndsOn] = useState("");
  const [savingGrant, setSavingGrant] = useState(false);

  // Balance & summary
  const [balanceStudentId, setBalanceStudentId] = useState("");
  const [balance, setBalance] = useState<StudentBalance | null>(null);
  const [summaryFrom, setSummaryFrom] = useState(() => addDays(-30));
  const [summaryTo, setSummaryTo] = useState(today);
  const [summary, setSummary] = useState<FinanceSummary | null>(null);

  const gradeName = useCallback(
    (id: string) => {
      const level = gradeLevels.find((candidate) => candidate.id === id);
      return level ? `${level.nameEn} / ${level.nameAr}` : id.slice(0, 8);
    },
    [gradeLevels]
  );

  const sectionLabel = useCallback(
    (section: ClassSection) => `${gradeName(section.gradeLevelId)} - ${section.name}`,
    [gradeName]
  );

  const studentLabel = useCallback(
    (student: StudentSummary) => `${student.firstNameEn} ${student.lastNameEn} (${student.studentNumber})`,
    []
  );

  const loadRefs = useCallback(async () => {
    setLoadError(null);
    try {
      const [yearList, gradeList, sectionList, studentList] = await Promise.all([
        apiJson<AcademicYear[]>("/api/academic-years"),
        apiJson<GradeLevel[]>("/api/grade-levels"),
        apiJson<ClassSection[]>("/api/sections"),
        apiJson<Paged<StudentSummary>>("/api/students?page=1&pageSize=100")
      ]);
      setYears(yearList);
      setGradeLevels(gradeList);
      setSections(sectionList);
      setStudents(studentList.items);

      if (yearList.length > 0) setYearId((current) => current || yearList[0].id);
      if (gradeList.length > 0) setGradeLevelId((current) => current || gradeList[0].id);
      if (studentList.items.length > 0) {
        setPayStudentId((current) => current || studentList.items[0].id);
        setGrantStudentId((current) => current || studentList.items[0].id);
        setBalanceStudentId((current) => current || studentList.items[0].id);
      }
    } catch (error) {
      setLoadError(formatApiError(t, error));
    } finally {
      setLoading(false);
    }
  }, [t]);

  useEffect(() => {
    void loadRefs();
  }, [loadRefs]);

  const loadInvoices = useCallback(async () => {
    try {
      const params = new URLSearchParams({ page: "1", pageSize: "100" });
      if (yearId) params.set("academicYearId", yearId);
      if (invoiceStatus) params.set("status", invoiceStatus);
      const result = await apiJson<Paged<Invoice>>(`/api/invoices?${params.toString()}`);
      setInvoices(result.items);
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  }, [invoiceStatus, t, yearId]);

  const loadPayments = useCallback(async () => {
    try {
      const result = await apiJson<Paged<Payment>>("/api/payments?page=1&pageSize=100");
      setPayments(result.items);
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  }, [t]);

  const loadFees = useCallback(async () => {
    try {
      const params = new URLSearchParams();
      if (yearId) params.set("academicYearId", yearId);
      if (gradeLevelId) params.set("gradeLevelId", gradeLevelId);
      setFees(await apiJson<FeeStructure[]>(`/api/fee-structures?${params.toString()}`));
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  }, [gradeLevelId, t, yearId]);

  const loadGrants = useCallback(async () => {
    if (!grantStudentId || !yearId) {
      setGrants([]);
      return;
    }
    try {
      setGrants(
        await apiJson<DiscountGrant[]>(
          `/api/discount-grants?studentId=${grantStudentId}&academicYearId=${yearId}`
        )
      );
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  }, [grantStudentId, t, yearId]);

  useEffect(() => {
    void loadInvoices();
  }, [loadInvoices]);

  useEffect(() => {
    void loadPayments();
  }, [loadPayments]);

  useEffect(() => {
    void loadFees();
  }, [loadFees]);

  useEffect(() => {
    void loadGrants();
  }, [loadGrants]);

  const flash = (text: string) => {
    setActionError(null);
    setMessage(text);
  };

  const generateInvoices = async () => {
    setActionError(null);
    setMessage(null);
    setGenerating(true);
    try {
      await apiJson<Invoice[]>("/api/invoices/generate", {
        method: "POST",
        body: JSON.stringify({
          academicYearId: yearId,
          gradeLevelId,
          classSectionId: sectionId || null,
          issueDate,
          dueDate,
          installmentCount: Number(installmentCount)
        })
      });
      flash(t("invoice.generated"));
      await loadInvoices();
    } catch (error) {
      setActionError(formatApiError(t, error));
    } finally {
      setGenerating(false);
    }
  };

  const voidInvoice = async () => {
    if (!selectedInvoice) return;
    setActionError(null);
    setMessage(null);
    setVoidingInvoice(true);
    try {
      const updated = await apiJson<Invoice>(`/api/invoices/${selectedInvoice.id}/void`, {
        method: "POST",
        body: JSON.stringify({ reason: voidInvoiceReason })
      });
      setSelectedInvoice(updated);
      setVoidInvoiceReason("");
      flash(t("invoice.voided"));
      await loadInvoices();
    } catch (error) {
      setActionError(formatApiError(t, error));
    } finally {
      setVoidingInvoice(false);
    }
  };

  const postPayment = async () => {
    setActionError(null);
    setMessage(null);
    setPosting(true);
    try {
      const allocations =
        payInvoiceId && Number(payAllocation) > 0
          ? [{ studentInvoiceId: payInvoiceId, installmentId: null, amount: Number(payAllocation) }]
          : [];
      await apiJson<Payment>("/api/payments", {
        method: "POST",
        body: JSON.stringify({
          studentId: payStudentId,
          amount: Number(payAmount),
          method: payMethod,
          receivedDate: payDate,
          notes: payNotes || null,
          allocations
        })
      });
      flash(t("payment.posted"));
      setPayAmount("");
      setPayNotes("");
      setPayAllocation("");
      setPayInvoiceId("");
      await loadPayments();
      await loadInvoices();
    } catch (error) {
      setActionError(formatApiError(t, error));
    } finally {
      setPosting(false);
    }
  };

  const voidPayment = async (payment: Payment) => {
    setActionError(null);
    setMessage(null);
    try {
      await apiJson<Payment>(`/api/payments/${payment.id}/void`, {
        method: "POST",
        body: JSON.stringify({ reason: voidPaymentReason || "Voided" })
      });
      setVoidPaymentReason("");
      flash(t("payment.voided"));
      await loadPayments();
      await loadInvoices();
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  };

  const saveRefund = async () => {
    if (!refundPaymentId) return;
    setActionError(null);
    setMessage(null);
    try {
      await apiJson(`/api/payments/${refundPaymentId}/refunds`, {
        method: "POST",
        body: JSON.stringify({
          amount: Number(refundAmount),
          reason: refundReason,
          method: refundMethod,
          notes: null
        })
      });
      flash(t("payment.refunded"));
      setRefundPaymentId(null);
      setRefundAmount("");
      setRefundReason("");
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  };

  const addFee = async () => {
    setActionError(null);
    setMessage(null);
    setSavingFee(true);
    try {
      await apiJson<FeeStructure>("/api/fee-structures", {
        method: "POST",
        body: JSON.stringify({
          academicYearId: yearId,
          gradeLevelId,
          feeType,
          name: feeName,
          amount: Number(feeAmount)
        })
      });
      flash(t("fee.added"));
      setFeeName("");
      setFeeAmount("");
      await loadFees();
    } catch (error) {
      setActionError(formatApiError(t, error));
    } finally {
      setSavingFee(false);
    }
  };

  const toggleFee = async (fee: FeeStructure) => {
    setActionError(null);
    setMessage(null);
    try {
      await apiJson<FeeStructure>(`/api/fee-structures/${fee.id}`, {
        method: "PUT",
        body: JSON.stringify({
          id: fee.id,
          feeType: fee.feeType,
          name: fee.name,
          amount: fee.amount,
          isActive: !fee.isActive
        })
      });
      flash(t("fee.updated"));
      await loadFees();
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  };

  const deleteFee = async (fee: FeeStructure) => {
    setActionError(null);
    setMessage(null);
    try {
      await apiJson(`/api/fee-structures/${fee.id}`, { method: "DELETE" });
      flash(t("fee.deleted"));
      await loadFees();
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  };

  const requestDiscount = async () => {
    setActionError(null);
    setMessage(null);
    setSavingGrant(true);
    try {
      await apiJson<DiscountGrant>("/api/discount-grants", {
        method: "POST",
        body: JSON.stringify({
          studentId: grantStudentId,
          academicYearId: yearId,
          kind: grantKind,
          valueType: grantValueType,
          value: Number(grantValue),
          reason: grantReason,
          startsOn: grantStartsOn,
          endsOn: grantEndsOn || null
        })
      });
      flash(t("discount.requested"));
      setGrantValue("");
      setGrantReason("");
      await loadGrants();
    } catch (error) {
      setActionError(formatApiError(t, error));
    } finally {
      setSavingGrant(false);
    }
  };

  const approveDiscount = async (id: string) => {
    setActionError(null);
    try {
      await apiJson(`/api/discount-grants/${id}/approve`, { method: "POST" });
      flash(t("discount.approvedMessage"));
      await loadGrants();
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  };

  const loadBalance = async () => {
    setActionError(null);
    try {
      setBalance(
        await apiJson<StudentBalance>(
          `/api/finance/students/${balanceStudentId}/balance?academicYearId=${yearId}`
        )
      );
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  };

  const loadSummary = async () => {
    setActionError(null);
    try {
      setSummary(
        await apiJson<FinanceSummary>(
          `/api/finance/summary?academicYearId=${yearId}&from=${summaryFrom}&to=${summaryTo}`
        )
      );
    } catch (error) {
      setActionError(formatApiError(t, error));
    }
  };

  const openInvoice = (invoice: Invoice) => {
    setActionError(null);
    setSelectedInvoice(invoice);
  };

  const studentInvoices = useMemo(
    () => invoices.filter((invoice) => invoice.studentId === payStudentId && invoice.status !== "Void"),
    [invoices, payStudentId]
  );

  const selectedPayInvoice = useMemo(
    () => studentInvoices.find((invoice) => invoice.id === payInvoiceId) ?? null,
    [payInvoiceId, studentInvoices]
  );

  useEffect(() => {
    if (selectedPayInvoice) {
      setPayAllocation(String(selectedPayInvoice.balance));
    }
  }, [selectedPayInvoice]);

  return (
    <div>
      <PageHeader title={t("title")} description={t("description")} />

      <div className="mb-4 flex flex-wrap gap-2">
        {(["invoices", "payments", "fees", "summary"] as Tab[]).map((key) => (
          <button
            key={key}
            type="button"
            onClick={() => setTab(key)}
            className={`rounded-lg px-3 py-1.5 text-sm font-medium ${
              tab === key
                ? "bg-slate-900 text-white"
                : "border border-slate-300 bg-white text-slate-700 hover:bg-slate-100"
            }`}
          >
            {t(`tabs.${key}`)}
          </button>
        ))}
      </div>

      <div className="mb-4 grid grid-cols-1 gap-3 rounded-xl border border-slate-200 bg-white p-4 sm:grid-cols-3">
        <SelectField label={tc("year")} value={yearId} onChange={(event) => setYearId(event.target.value)}>
          {years.map((year) => (
            <option key={year.id} value={year.id}>
              {year.name}
            </option>
          ))}
        </SelectField>
        <SelectField
          label={tc("gradeLevel")}
          value={gradeLevelId}
          onChange={(event) => {
            setGradeLevelId(event.target.value);
            setSectionId("");
          }}
        >
          {gradeLevels.map((level) => (
            <option key={level.id} value={level.id}>
              {level.nameEn} / {level.nameAr}
            </option>
          ))}
        </SelectField>
        <SelectField label={tc("section")} value={sectionId} onChange={(event) => setSectionId(event.target.value)}>
          <option value="">—</option>
          {sections
            .filter((section) => !gradeLevelId || section.gradeLevelId === gradeLevelId)
            .map((section) => (
              <option key={section.id} value={section.id}>
                {sectionLabel(section)}
              </option>
            ))}
        </SelectField>
      </div>

      {loadError ? <ErrorBanner message={loadError} /> : null}
      {actionError ? <ErrorBanner message={actionError} /> : null}
      {message ? (
        <div className="mb-4 rounded-lg border border-emerald-200 bg-emerald-50 px-3 py-2 text-sm text-emerald-700">
          {message}
        </div>
      ) : null}

      {loading ? <LoadingBlock message={tc("loading")} /> : null}

      {!loading && tab === "invoices" ? (
        <div className="space-y-6">
          <section className="rounded-xl border border-slate-200 bg-white p-5">
            <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">
              {t("invoice.generate")}
            </h2>
            <div className="mt-3 grid grid-cols-1 gap-3 sm:grid-cols-4">
              <TextField
                label={t("invoice.issueDate")}
                type="date"
                value={issueDate}
                onChange={(event) => setIssueDate(event.target.value)}
              />
              <TextField
                label={t("invoice.dueDate")}
                type="date"
                value={dueDate}
                onChange={(event) => setDueDate(event.target.value)}
              />
              <TextField
                label={t("invoice.installments")}
                type="number"
                min={1}
                max={12}
                value={installmentCount}
                onChange={(event) => setInstallmentCount(event.target.value)}
              />
              <div className="flex items-end">
                <Button type="button" disabled={generating || !yearId || !gradeLevelId} onClick={generateInvoices}>
                  {generating ? tc("saving") : t("invoice.generate")}
                </Button>
              </div>
            </div>
          </section>

          <section className="rounded-xl border border-slate-200 bg-white p-5">
            <div className="flex flex-wrap items-end justify-between gap-3">
              <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">
                {t("invoice.title")}
              </h2>
              <SelectField
                label={tc("status")}
                value={invoiceStatus}
                onChange={(event) => setInvoiceStatus(event.target.value)}
              >
                <option value="">—</option>
                {(["Draft", "Issued", "PartiallyPaid", "Paid", "Void"] as const).map((status) => (
                  <option key={status} value={status}>
                    {t(`invoice.statuses.${status}`)}
                  </option>
                ))}
              </SelectField>
            </div>

            {invoices.length === 0 ? (
              <p className="mt-3 text-sm text-slate-500">{t("invoice.empty")}</p>
            ) : (
              <div className="mt-3 overflow-x-auto">
                <table className="w-full text-left text-sm">
                  <thead className="text-xs uppercase tracking-wide text-slate-500">
                    <tr>
                      <th className="py-2">{t("invoice.number")}</th>
                      <th className="py-2">{t("invoice.student")}</th>
                      <th className="py-2">{t("invoice.issued")}</th>
                      <th className="py-2">{t("invoice.due")}</th>
                      <th className="py-2">{tc("total")}</th>
                      <th className="py-2">{t("invoice.paid")}</th>
                      <th className="py-2">{tc("balance")}</th>
                      <th className="py-2">{tc("status")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {invoices.map((invoice) => (
                      <tr
                        key={invoice.id}
                        onClick={() => openInvoice(invoice)}
                        className={`cursor-pointer border-t border-slate-100 hover:bg-slate-50 ${
                          selectedInvoice?.id === invoice.id ? "bg-slate-50" : ""
                        }`}
                      >
                        <td className="py-2 font-medium">{invoice.number}</td>
                        <td className="py-2">
                          {invoice.studentName} ({invoice.studentNumber})
                        </td>
                        <td className="py-2">{invoice.issueDate}</td>
                        <td className="py-2">{invoice.dueDate}</td>
                        <td className="py-2">{invoice.total.toFixed(2)}</td>
                        <td className="py-2">{invoice.paidAmount.toFixed(2)}</td>
                        <td className="py-2">{invoice.balance.toFixed(2)}</td>
                        <td className="py-2">
                          <span
                            className={`rounded-full px-2 py-0.5 text-xs font-medium ${
                              invoice.status === "Paid"
                                ? "bg-emerald-100 text-emerald-800"
                                : invoice.status === "Void"
                                  ? "bg-slate-200 text-slate-600"
                                  : invoice.status === "PartiallyPaid"
                                    ? "bg-amber-100 text-amber-800"
                                    : "bg-sky-100 text-sky-800"
                            }`}
                          >
                            {t(`invoice.statuses.${invoice.status}`)}
                          </span>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}

            {selectedInvoice ? (
              <div className="mt-5 rounded-lg border border-slate-200 p-4">
                <h3 className="text-sm font-semibold text-slate-700">
                  {t("invoice.detail")} — {selectedInvoice.number}
                </h3>
                <div className="mt-3 grid grid-cols-1 gap-4 sm:grid-cols-2">
                  <div>
                    <h4 className="text-xs font-semibold uppercase tracking-wide text-slate-500">
                      {t("invoice.lines")}
                    </h4>
                    <ul className="mt-2 space-y-1 text-sm">
                      {selectedInvoice.lines.map((line) => (
                        <li key={line.id} className="flex justify-between">
                          <span className={line.amount < 0 ? "text-emerald-700" : ""}>{line.description}</span>
                          <span>{line.amount.toFixed(2)}</span>
                        </li>
                      ))}
                    </ul>
                    <dl className="mt-3 space-y-1 border-t border-slate-100 pt-2 text-sm">
                      <div className="flex justify-between">
                        <dt className="text-slate-500">{t("invoice.subtotal")}</dt>
                        <dd>{selectedInvoice.subtotal.toFixed(2)}</dd>
                      </div>
                      <div className="flex justify-between">
                        <dt className="text-slate-500">{t("invoice.discounts")}</dt>
                        <dd>-{selectedInvoice.discountTotal.toFixed(2)}</dd>
                      </div>
                      <div className="flex justify-between font-medium">
                        <dt>{tc("total")}</dt>
                        <dd>{selectedInvoice.total.toFixed(2)}</dd>
                      </div>
                    </dl>
                  </div>
                  <div>
                    <h4 className="text-xs font-semibold uppercase tracking-wide text-slate-500">
                      {t("invoice.installments")}
                    </h4>
                    <ul className="mt-2 space-y-1 text-sm">
                      {selectedInvoice.installments.map((installment) => (
                        <li key={installment.id} className="flex justify-between">
                          <span>
                            #{installment.sequence} — {installment.dueDate}
                          </span>
                          <span>
                            {installment.amount.toFixed(2)}
                            <span className="mx-2 text-slate-400">({installment.status})</span>
                          </span>
                        </li>
                      ))}
                    </ul>
                  </div>
                </div>

                {selectedInvoice.status !== "Void" ? (
                  <div className="mt-4 flex flex-wrap items-end gap-2">
                    <TextField
                      label={t("invoice.voidReason")}
                      value={voidInvoiceReason}
                      onChange={(event) => setVoidInvoiceReason(event.target.value)}
                    />
                    <Button type="button" variant="danger" disabled={voidingInvoice} onClick={voidInvoice}>
                      {voidingInvoice ? tc("saving") : t("invoice.void")}
                    </Button>
                  </div>
                ) : (
                  <p className="mt-3 text-sm text-slate-600">{selectedInvoice.voidReason}</p>
                )}
              </div>
            ) : (
              <p className="mt-4 text-sm text-slate-500">{t("invoice.selectPrompt")}</p>
            )}
          </section>
        </div>
      ) : null}

      {!loading && tab === "payments" ? (
        <div className="space-y-6">
          <section className="rounded-xl border border-slate-200 bg-white p-5">
            <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">
              {t("payment.record")}
            </h2>
            <div className="mt-3 grid grid-cols-1 gap-3 sm:grid-cols-3">
              <SelectField
                label={tc("student")}
                value={payStudentId}
                onChange={(event) => {
                  setPayStudentId(event.target.value);
                  setPayInvoiceId("");
                  setPayAllocation("");
                }}
              >
                {students.map((student) => (
                  <option key={student.id} value={student.id}>
                    {studentLabel(student)}
                  </option>
                ))}
              </SelectField>
              <TextField
                label={tc("amount")}
                type="number"
                value={payAmount}
                onChange={(event) => setPayAmount(event.target.value)}
              />
              <SelectField
                label={tc("method")}
                value={payMethod}
                onChange={(event) => setPayMethod(event.target.value as Method)}
              >
                {METHODS.map((method) => (
                  <option key={method} value={method}>
                    {method}
                  </option>
                ))}
              </SelectField>
              <TextField
                label={t("payment.received")}
                type="date"
                value={payDate}
                onChange={(event) => setPayDate(event.target.value)}
              />
              <SelectField
                label={t("payment.allocateTo")}
                value={payInvoiceId}
                onChange={(event) => setPayInvoiceId(event.target.value)}
              >
                <option value="">—</option>
                {studentInvoices.map((invoice) => (
                  <option key={invoice.id} value={invoice.id}>
                    {invoice.number} — {invoice.balance.toFixed(2)}
                  </option>
                ))}
              </SelectField>
              <TextField
                label={t("payment.allocated")}
                type="number"
                value={payAllocation}
                disabled={!payInvoiceId}
                onChange={(event) => setPayAllocation(event.target.value)}
              />
              <TextField label={tc("notes")} value={payNotes} onChange={(event) => setPayNotes(event.target.value)} />
            </div>
            <div className="mt-4 flex justify-end">
              <Button type="button" disabled={posting || !payStudentId} onClick={postPayment}>
                {posting ? tc("saving") : t("payment.post")}
              </Button>
            </div>
          </section>

          <section className="rounded-xl border border-slate-200 bg-white p-5">
            <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">
              {t("payment.title")}
            </h2>
            {payments.length === 0 ? (
              <p className="mt-3 text-sm text-slate-500">{t("payment.empty")}</p>
            ) : (
              <div className="mt-3 overflow-x-auto">
                <table className="w-full text-left text-sm">
                  <thead className="text-xs uppercase tracking-wide text-slate-500">
                    <tr>
                      <th className="py-2">{t("payment.reference")}</th>
                      <th className="py-2">{tc("student")}</th>
                      <th className="py-2">{tc("date")}</th>
                      <th className="py-2">{tc("amount")}</th>
                      <th className="py-2">{t("payment.allocated")}</th>
                      <th className="py-2">{t("payment.unallocated")}</th>
                      <th className="py-2">{tc("status")}</th>
                      <th className="py-2">{tc("actions")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {payments.map((payment) => (
                      <tr key={payment.id} className="border-t border-slate-100">
                        <td className="py-2 font-medium">{payment.reference}</td>
                        <td className="py-2">{payment.studentName}</td>
                        <td className="py-2">{payment.receivedDate}</td>
                        <td className="py-2">{payment.amount.toFixed(2)}</td>
                        <td className="py-2">{payment.allocatedAmount.toFixed(2)}</td>
                        <td className="py-2">{payment.unallocatedAmount.toFixed(2)}</td>
                        <td className="py-2">{t(`payment.statuses.${payment.status}`)}</td>
                        <td className="py-2">
                          {payment.status === "Posted" ? (
                            <div className="flex flex-wrap gap-2">
                              <Button
                                type="button"
                                variant="secondary"
                                onClick={() => {
                                  setRefundPaymentId(payment.id);
                                  setRefundAmount(String(payment.amount));
                                  setRefundReason("");
                                }}
                              >
                                {t("payment.refund")}
                              </Button>
                              <Button type="button" variant="danger" onClick={() => void voidPayment(payment)}>
                                {t("payment.void")}
                              </Button>
                            </div>
                          ) : (
                            <span className="text-xs text-slate-500">{payment.voidReason}</span>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}

            <div className="mt-4">
              <TextField
                label={t("payment.voidReason")}
                value={voidPaymentReason}
                onChange={(event) => setVoidPaymentReason(event.target.value)}
              />
            </div>

            {refundPaymentId ? (
              <div className="mt-4 rounded-lg border border-amber-200 bg-amber-50 p-4">
                <h3 className="text-sm font-semibold text-amber-900">{t("payment.refund")}</h3>
                <div className="mt-2 grid grid-cols-1 gap-2 sm:grid-cols-3">
                  <TextField
                    label={t("payment.refundAmount")}
                    type="number"
                    value={refundAmount}
                    onChange={(event) => setRefundAmount(event.target.value)}
                  />
                  <TextField
                    label={tc("reason")}
                    value={refundReason}
                    onChange={(event) => setRefundReason(event.target.value)}
                  />
                  <SelectField
                    label={tc("method")}
                    value={refundMethod}
                    onChange={(event) => setRefundMethod(event.target.value as Method)}
                  >
                    {METHODS.map((method) => (
                      <option key={method} value={method}>
                        {method}
                      </option>
                    ))}
                  </SelectField>
                </div>
                <div className="mt-3 flex gap-2">
                  <Button type="button" onClick={saveRefund}>
                    {t("payment.refund")}
                  </Button>
                  <Button type="button" variant="secondary" onClick={() => setRefundPaymentId(null)}>
                    {tc("cancel")}
                  </Button>
                </div>
              </div>
            ) : null}
          </section>
        </div>
      ) : null}

      {!loading && tab === "fees" ? (
        <div className="space-y-6">
          <section className="rounded-xl border border-slate-200 bg-white p-5">
            <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">{t("fee.title")}</h2>
            {fees.length === 0 ? (
              <p className="mt-3 text-sm text-slate-500">{t("fee.empty")}</p>
            ) : (
              <div className="mt-3 overflow-x-auto">
                <table className="w-full text-left text-sm">
                  <thead className="text-xs uppercase tracking-wide text-slate-500">
                    <tr>
                      <th className="py-2">{t("fee.name")}</th>
                      <th className="py-2">{t("fee.type")}</th>
                      <th className="py-2">{tc("amount")}</th>
                      <th className="py-2">{t("fee.active")}</th>
                      <th className="py-2">{tc("actions")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {fees.map((fee) => (
                      <tr key={fee.id} className="border-t border-slate-100">
                        <td className="py-2">{fee.name}</td>
                        <td className="py-2">{fee.feeType}</td>
                        <td className="py-2">{fee.amount.toFixed(2)}</td>
                        <td className="py-2">{fee.isActive ? "✓" : "—"}</td>
                        <td className="py-2">
                          <div className="flex flex-wrap gap-2">
                            <Button type="button" variant="secondary" onClick={() => void toggleFee(fee)}>
                              {fee.isActive ? t("fee.deactivate") : t("fee.activate")}
                            </Button>
                            <Button type="button" variant="danger" onClick={() => void deleteFee(fee)}>
                              {t("fee.delete")}
                            </Button>
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}

            <div className="mt-4 grid grid-cols-1 gap-3 sm:grid-cols-3">
              <TextField label={t("fee.name")} value={feeName} onChange={(event) => setFeeName(event.target.value)} />
              <TextField label={t("fee.type")} value={feeType} onChange={(event) => setFeeType(event.target.value)} />
              <TextField
                label={tc("amount")}
                type="number"
                value={feeAmount}
                onChange={(event) => setFeeAmount(event.target.value)}
              />
            </div>
            <div className="mt-4 flex justify-end">
              <Button type="button" disabled={savingFee || !yearId || !gradeLevelId} onClick={addFee}>
                {savingFee ? tc("saving") : t("fee.add")}
              </Button>
            </div>
          </section>

          <section className="rounded-xl border border-slate-200 bg-white p-5">
            <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">
              {t("discount.title")}
            </h2>
            <div className="mt-3">
              <SelectField
                label={tc("student")}
                value={grantStudentId}
                onChange={(event) => setGrantStudentId(event.target.value)}
              >
                {students.map((student) => (
                  <option key={student.id} value={student.id}>
                    {studentLabel(student)}
                  </option>
                ))}
              </SelectField>
            </div>

            {grants.length === 0 ? (
              <p className="mt-3 text-sm text-slate-500">{t("discount.empty")}</p>
            ) : (
              <div className="mt-3 overflow-x-auto">
                <table className="w-full text-left text-sm">
                  <thead className="text-xs uppercase tracking-wide text-slate-500">
                    <tr>
                      <th className="py-2">{t("discount.kind")}</th>
                      <th className="py-2">{t("discount.value")}</th>
                      <th className="py-2">{t("discount.startsOn")}</th>
                      <th className="py-2">{tc("status")}</th>
                      <th className="py-2" />
                    </tr>
                  </thead>
                  <tbody>
                    {grants.map((grant) => (
                      <tr key={grant.id} className="border-t border-slate-100">
                        <td className="py-2">{t(`discount.kinds.${grant.kind}`)}</td>
                        <td className="py-2">
                          {grant.value} {grant.valueType === "Percent" ? "%" : ""}
                        </td>
                        <td className="py-2">{grant.startsOn}</td>
                        <td className="py-2">{grant.approvedAt ? t("discount.approved") : t("discount.pending")}</td>
                        <td className="py-2 text-right">
                          {grant.approvedAt ? null : (
                            <Button type="button" variant="secondary" onClick={() => void approveDiscount(grant.id)}>
                              {t("discount.approve")}
                            </Button>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}

            <div className="mt-4 grid grid-cols-1 gap-3 sm:grid-cols-3">
              <SelectField
                label={t("discount.kind")}
                value={grantKind}
                onChange={(event) => setGrantKind(event.target.value as DiscountGrant["kind"])}
              >
                {(["Scholarship", "Sibling", "StaffChild", "Exemption", "Other"] as const).map((kind) => (
                  <option key={kind} value={kind}>
                    {t(`discount.kinds.${kind}`)}
                  </option>
                ))}
              </SelectField>
              <SelectField
                label={t("discount.valueType")}
                value={grantValueType}
                onChange={(event) => setGrantValueType(event.target.value as "Percent" | "Amount")}
              >
                <option value="Percent">{t("discount.percent")}</option>
                <option value="Amount">{t("discount.amountValue")}</option>
              </SelectField>
              <TextField
                label={t("discount.value")}
                type="number"
                value={grantValue}
                onChange={(event) => setGrantValue(event.target.value)}
              />
              <TextField
                label={t("discount.startsOn")}
                type="date"
                value={grantStartsOn}
                onChange={(event) => setGrantStartsOn(event.target.value)}
              />
              <TextField
                label={t("discount.endsOn")}
                type="date"
                value={grantEndsOn}
                onChange={(event) => setGrantEndsOn(event.target.value)}
              />
              <TextField label={tc("reason")} value={grantReason} onChange={(event) => setGrantReason(event.target.value)} />
            </div>
            <div className="mt-4 flex justify-end">
              <Button type="button" disabled={savingGrant || !grantStudentId || !yearId} onClick={requestDiscount}>
                {savingGrant ? tc("saving") : t("discount.request")}
              </Button>
            </div>
          </section>
        </div>
      ) : null}

      {!loading && tab === "summary" ? (
        <div className="space-y-6">
          <section className="rounded-xl border border-slate-200 bg-white p-5">
            <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">{t("balance.title")}</h2>
            <div className="mt-3 flex flex-wrap items-end gap-2">
              <SelectField
                label={tc("student")}
                value={balanceStudentId}
                onChange={(event) => setBalanceStudentId(event.target.value)}
              >
                {students.map((student) => (
                  <option key={student.id} value={student.id}>
                    {studentLabel(student)}
                  </option>
                ))}
              </SelectField>
              <Button type="button" disabled={!balanceStudentId || !yearId} onClick={loadBalance}>
                {t("balance.load")}
              </Button>
            </div>

            {balance ? (
              <dl className="mt-4 grid grid-cols-2 gap-3 text-sm sm:grid-cols-5">
                <div>
                  <dt className="text-slate-500">{t("balance.charged")}</dt>
                  <dd className="font-medium">{balance.totalCharged.toFixed(2)}</dd>
                </div>
                <div>
                  <dt className="text-slate-500">{t("balance.discounts")}</dt>
                  <dd className="font-medium">{balance.totalDiscounts.toFixed(2)}</dd>
                </div>
                <div>
                  <dt className="text-slate-500">{t("balance.paid")}</dt>
                  <dd className="font-medium">{balance.totalPaid.toFixed(2)}</dd>
                </div>
                <div>
                  <dt className="text-slate-500">{t("balance.credit")}</dt>
                  <dd className="font-medium">{balance.creditBalance.toFixed(2)}</dd>
                </div>
                <div>
                  <dt className="text-slate-500">{t("balance.outstanding")}</dt>
                  <dd className="font-semibold">{balance.balance.toFixed(2)}</dd>
                </div>
              </dl>
            ) : null}
          </section>

          <section className="rounded-xl border border-slate-200 bg-white p-5">
            <h2 className="text-sm font-semibold uppercase tracking-wide text-slate-500">{t("summary.title")}</h2>
            <div className="mt-3 flex flex-wrap items-end gap-2">
              <TextField
                label={t("summary.from")}
                type="date"
                value={summaryFrom}
                onChange={(event) => setSummaryFrom(event.target.value)}
              />
              <TextField
                label={t("summary.to")}
                type="date"
                value={summaryTo}
                onChange={(event) => setSummaryTo(event.target.value)}
              />
              <Button type="button" disabled={!yearId} onClick={loadSummary}>
                {t("summary.load")}
              </Button>
            </div>

            {summary ? (
              <div className="mt-4 space-y-4">
                <dl className="grid grid-cols-2 gap-3 text-sm sm:grid-cols-5">
                  <div>
                    <dt className="text-slate-500">{t("summary.collected")}</dt>
                    <dd className="font-medium">{summary.totalCollected.toFixed(2)}</dd>
                  </div>
                  <div>
                    <dt className="text-slate-500">{t("summary.refunded")}</dt>
                    <dd className="font-medium">{summary.totalRefunded.toFixed(2)}</dd>
                  </div>
                  <div>
                    <dt className="text-slate-500">{t("summary.net")}</dt>
                    <dd className="font-semibold">{summary.netCollected.toFixed(2)}</dd>
                  </div>
                  <div>
                    <dt className="text-slate-500">{t("summary.payments")}</dt>
                    <dd className="font-medium">{summary.paymentCount}</dd>
                  </div>
                  <div>
                    <dt className="text-slate-500">{t("summary.outstanding")}</dt>
                    <dd className="font-semibold">{summary.outstandingTotal.toFixed(2)}</dd>
                  </div>
                </dl>

                <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                  <div>
                    <h3 className="text-xs font-semibold uppercase tracking-wide text-slate-500">
                      {t("summary.byGrade")}
                    </h3>
                    <ul className="mt-2 space-y-1 text-sm">
                      {summary.outstandingByGrade.map((row) => (
                        <li key={row.groupId} className="flex justify-between">
                          <span>{row.groupName}</span>
                          <span>{row.outstanding.toFixed(2)}</span>
                        </li>
                      ))}
                    </ul>
                  </div>
                  <div>
                    <h3 className="text-xs font-semibold uppercase tracking-wide text-slate-500">
                      {t("summary.bySection")}
                    </h3>
                    <ul className="mt-2 space-y-1 text-sm">
                      {summary.outstandingBySection.map((row) => (
                        <li key={row.groupId} className="flex justify-between">
                          <span>{row.groupName}</span>
                          <span>{row.outstanding.toFixed(2)}</span>
                        </li>
                      ))}
                    </ul>
                  </div>
                </div>
              </div>
            ) : null}
          </section>
        </div>
      ) : null}
    </div>
  );
}
