export interface StaffMember {
  id: string;
  userId: string | null;
  employeeNumber: string;
  firstNameEn: string;
  lastNameEn: string;
  firstNameAr: string;
  lastNameAr: string;
  position: string;
  department: string | null;
  hireDate: string;
  contractType: string;
  status: string;
  phone: string | null;
  email: string | null;
  emergencyContact: string | null;
  notes: string | null;
}

export interface TeacherAssignment {
  id: string;
  academicYearId: string;
  staffMemberId: string;
  subjectId: string;
  classSectionId: string;
}

export interface TimetableSlot {
  id: string;
  academicYearId: string;
  academicTermId: string;
  classSectionId: string;
  subjectId: string;
  staffMemberId: string;
  classroomId: string;
  dayOfWeek: number;
  startTime: string;
  endTime: string;
}

export interface StaffWorkload {
  staffMemberId: string;
  employeeNumber: string;
  displayName: string;
  assignmentCount: number;
  periodsPerWeek: number;
}
