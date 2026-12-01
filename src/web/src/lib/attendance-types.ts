export interface AttendanceSession {
  id: string;
  classSectionId: string;
  attendanceDate: string;
  sessionType: "Daily" | "Period";
  periodNumber?: number | null;
  subjectId?: string | null;
  takenByStaffId: string;
  lockedAt?: string | null;
}

export interface AttendanceRecord {
  id: string;
  attendanceSessionId: string;
  studentId: string;
  attendanceDate: string;
  status: "Present" | "Absent" | "Late" | "Excused";
  minutesLate?: number | null;
  reason?: string | null;
  correctedAt?: string | null;
  correctionReason?: string | null;
}

export interface AttendanceSummary {
  studentId: string;
  present: number;
  absent: number;
  late: number;
  excused: number;
  total: number;
}

export interface StaffAttendanceRecord {
  staffMemberId: string;
  employeeNumber: string;
  displayName: string;
  attendanceDate: string;
  status: "Present" | "Absent" | "Late" | "Excused";
  note?: string | null;
}

export interface RosterEntry {
  studentId: string;
  status: "Present" | "Absent" | "Late" | "Excused";
  minutesLate?: number | null;
  reason?: string | null;
  note?: string | null;
  correctionReason?: string | null;
}
