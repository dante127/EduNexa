export type GradingPolicy = {
  id: string;
  gradeLevelId: string | null;
  nameEn: string;
  nameAr: string;
  passMark: number;
  roundingMode: "HalfUp" | "HalfEven" | "Floor";
  displayDecimals: number;
};

export type AssessmentComponent = {
  id: string;
  assessmentId: string;
  title: string;
  maxMarks: number;
  weightPercent: number;
  sequence: number;
};

export type Assessment = {
  id: string;
  academicTermId: string;
  classSectionId: string;
  subjectId: string;
  staffMemberId: string;
  type: string;
  title: string;
  maxMarks: number;
  weightPercent: number;
  assessmentDate: string;
  status: "Draft" | "Open" | "Closed" | "Approved" | "Published";
  components: AssessmentComponent[];
};

export type Grade = {
  id: string;
  studentId: string;
  assessmentId: string;
  componentId: string;
  score: number;
  status: "Draft" | "Submitted" | "Approved" | "Published";
  enteredByStaffId: string;
  submittedAt: string | null;
  approvedByUserId: string | null;
  approvedAt: string | null;
  publishedAt: string | null;
};

export type GradeChange = {
  id: string;
  gradeId: string;
  oldScore: number;
  newScore: number;
  reason: string;
  changedByUserId: string;
  changedAt: string;
};

export type TermSubjectResult = {
  id: string;
  studentId: string;
  academicTermId: string;
  subjectId: string;
  subjectNameEn: string;
  subjectNameAr: string;
  average: number;
  outcome: "Pass" | "Fail";
  version: number;
  computedAt: string;
};

export type ReportCard = {
  id: string;
  studentId: string;
  academicTermId: string;
  overallAverage: number;
  version: number;
  publishedAt: string;
  publishedByUserId: string;
  subjects: TermSubjectResult[];
};
