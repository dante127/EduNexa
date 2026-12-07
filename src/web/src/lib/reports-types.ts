export interface ReportColumn {
  key: string;
  labelEn: string;
  labelAr: string;
  numeric: boolean;
}

export interface PagedRows {
  items: Record<string, string | null>[];
  page: number;
  pageSize: number;
  total: number;
}

export interface ReportTable {
  key: string;
  titleEn: string;
  titleAr: string;
  subtitleEn: string | null;
  subtitleAr: string | null;
  columns: ReportColumn[];
  rows: PagedRows;
}

export interface IdName {
  id: string;
  name: string;
  nameAr: string;
}

export interface ReportFilters {
  academicYears: IdName[];
  terms: IdName[];
  gradeLevels: IdName[];
  sections: IdName[];
  subjects: IdName[];
}

export interface AuditEntry {
  id: string;
  actorUserId: string | null;
  actorDisplay: string | null;
  action: string;
  module: string;
  entityType: string;
  entityId: string;
  changes: string;
  ipAddress: string | null;
  correlationId: string | null;
  createdAt: string;
}

export interface AuditFilterOptions {
  actions: string[];
  modules: string[];
  entityTypes: string[];
}

export type ReportKey =
  | "enrollment"
  | "attendance"
  | "academic-performance"
  | "class-results"
  | "fee-collection"
  | "outstanding-balances"
  | "teacher-workload"
  | "transfers-withdrawals";
