export type FeeStructure = {
  id: string;
  academicYearId: string;
  gradeLevelId: string;
  feeType: string;
  name: string;
  amount: number;
  isActive: boolean;
};

export type DiscountGrant = {
  id: string;
  studentId: string;
  academicYearId: string;
  kind: "Scholarship" | "Sibling" | "StaffChild" | "Exemption" | "Other";
  valueType: "Percent" | "Amount";
  value: number;
  reason: string;
  approvedByUserId: string | null;
  approvedAt: string | null;
  startsOn: string;
  endsOn: string | null;
};

export type InvoiceLine = {
  id: string;
  description: string;
  amount: number;
  discountGrantId: string | null;
  sourceFeeStructureId: string | null;
};

export type Installment = {
  id: string;
  sequence: number;
  dueDate: string;
  amount: number;
  status: "Pending" | "PartiallyPaid" | "Paid";
  paidAmount: number;
};

export type Invoice = {
  id: string;
  studentId: string;
  academicYearId: string;
  number: string;
  issueDate: string;
  dueDate: string;
  status: "Draft" | "Issued" | "PartiallyPaid" | "Paid" | "Void";
  subtotal: number;
  discountTotal: number;
  total: number;
  paidAmount: number;
  balance: number;
  voidReason: string | null;
  lines: InvoiceLine[];
  installments: Installment[];
  studentName: string;
  studentNumber: string;
};

export type PaymentAllocation = {
  id: string;
  studentInvoiceId: string;
  installmentId: string | null;
  amount: number;
  invoiceNumber: string;
};

export type Payment = {
  id: string;
  studentId: string;
  reference: string;
  amount: number;
  method: "Cash" | "BankTransfer" | "Cheque" | "Card" | "Other";
  receivedDate: string;
  status: "Posted" | "Voided";
  voidReason: string | null;
  receivedByUserId: string;
  notes: string | null;
  allocatedAmount: number;
  unallocatedAmount: number;
  allocations: PaymentAllocation[];
  studentName: string;
  studentNumber: string;
};

export type Refund = {
  id: string;
  paymentId: string;
  amount: number;
  reason: string;
  method: string;
  approvedByUserId: string;
  refundedAt: string;
  notes: string | null;
};

export type StudentBalance = {
  studentId: string;
  studentName: string;
  studentNumber: string;
  academicYearId: string;
  totalCharged: number;
  totalDiscounts: number;
  totalPaid: number;
  creditBalance: number;
  balance: number;
};

export type OutstandingByGroup = {
  groupId: string;
  groupName: string;
  outstanding: number;
};

export type FinanceSummary = {
  from: string;
  to: string;
  totalCollected: number;
  totalRefunded: number;
  netCollected: number;
  paymentCount: number;
  outstandingTotal: number;
  outstandingByGrade: OutstandingByGroup[];
  outstandingBySection: OutstandingByGroup[];
};
