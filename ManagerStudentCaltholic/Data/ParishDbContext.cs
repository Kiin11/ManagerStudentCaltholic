using ManagerStudentCaltholic.Interface.Models;
using ManagerStudentCaltholic.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace ManagerStudentCaltholic.Data
{
    public class ParishDbContext : DbContext
    {
        public ParishDbContext(DbContextOptions<ParishDbContext> options) : base(options) { }

        public DbSet<Student> Students => Set<Student>();
        public DbSet<AcademicYear> AcademicYears => Set<AcademicYear>();
        public DbSet<ClassRoom> Classes => Set<ClassRoom>();
        public DbSet<Enrollment> Enrollments => Set<Enrollment>();
        public DbSet<Attendance> Attendances => Set<Attendance>();
        public DbSet<AttendanceAuditLog> AttendanceAuditLogs => Set<AttendanceAuditLog>();
        public DbSet<ClassTeacher> ClassTeachers => Set<ClassTeacher>();
        public DbSet<User> Users => Set<User>();
        public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
        public DbSet<Announcement> Announcements => Set<Announcement>();

        // --- Facilities & Logistics (Epic 9) ---
        public DbSet<BuildingZone> BuildingZones => Set<BuildingZone>();
        public DbSet<ClassRoomLocation> ClassRoomLocations => Set<ClassRoomLocation>();
        public DbSet<RoomIncidentReport> RoomIncidentReports => Set<RoomIncidentReport>();
        public DbSet<ClassSchedule> ClassSchedules => Set<ClassSchedule>();

        // --- Role & Governance (Epic 9: US-9.4 & US-9.5) ---
        public DbSet<BranchHeadAssignment> BranchHeadAssignments => Set<BranchHeadAssignment>();
        public DbSet<UserRoleHistory> UserRoleHistories => Set<UserRoleHistory>();

        // --- Syllabus & Lesson Plans (Epic 9: TASK-904) ---
        public DbSet<ClassLessonDocument> ClassLessonDocuments => Set<ClassLessonDocument>();
        public DbSet<ClassCurriculumDocument> ClassCurriculumDocuments => Set<ClassCurriculumDocument>();
        public DbSet<ClassCurriculumVersion> ClassCurriculumVersions => Set<ClassCurriculumVersion>();
        public DbSet<ClassLessonPlan> ClassLessonPlans => Set<ClassLessonPlan>();

        // --- Grade Configuration & Records (Epic 10: TASK-1001, TASK-1002) ---
        public DbSet<GradeConfiguration> GradeConfigurations => Set<GradeConfiguration>();
        public DbSet<GradeRecord> GradeRecords => Set<GradeRecord>();
        public DbSet<AbsenceRequest> AbsenceRequests => Set<AbsenceRequest>();
        public DbSet<AttendanceRuleConfig> AttendanceRuleConfigs => Set<AttendanceRuleConfig>();
        public DbSet<GradeColumn> GradeColumns => Set<GradeColumn>();
        public DbSet<StudentGrade> StudentGrades => Set<StudentGrade>();
        public DbSet<AttendanceScoreRule> AttendanceScoreRules => Set<AttendanceScoreRule>();
        public DbSet<GradingFormula> GradingFormulas => Set<GradingFormula>();
        public DbSet<StudentGradeSummary> StudentGradeSummaries => Set<StudentGradeSummary>();
        public DbSet<TeacherClass> TeacherClasses => Set<TeacherClass>();
        public DbSet<ParentMessageTemplate> ParentMessageTemplates => Set<ParentMessageTemplate>();
        public DbSet<StudentRegistrationRequest> StudentRegistrationRequests => Set<StudentRegistrationRequest>();
        public DbSet<PromotionRuleConfig> PromotionRuleConfigs { get; set; }

        // --- Sacrament Registry (Phase 3: FEAT-P3-03 / TASK-P3-03.1) ---
        public DbSet<StudentSacramentRecord> StudentSacramentRecords => Set<StudentSacramentRecord>();

        // --- Sacrament Approval Workflow (Phase 3: FEAT-P3-04) ---
        public DbSet<SacramentApprovalBatch> SacramentApprovalBatches => Set<SacramentApprovalBatch>();
        public DbSet<SacramentApprovalItem> SacramentApprovalItems => Set<SacramentApprovalItem>();

        // --- Mass Campaign (Phase 3: FEAT-P4-01) ---
        public DbSet<MassCampaign> MassCampaigns => Set<MassCampaign>();
        public DbSet<MassCampaignRecord> MassCampaignRecords => Set<MassCampaignRecord>();

        // --- Student Code History (Phase 3: FEAT-P4-04) ---
        public DbSet<StudentCodeHistory> StudentCodeHistories => Set<StudentCodeHistory>();
        public DbSet<AttendanceDisputeRequest> AttendanceDisputeRequests => Set<AttendanceDisputeRequest>();
        public DbSet<FeaturePermissionRule> FeaturePermissionRules => Set<FeaturePermissionRule>();

        // --- Internal Staff Quick Lookup (Phase 5: FEAT-P5-01 / TASK-P5-01.1) ---
        public DbSet<StaffQuickLookupLog> StaffQuickLookupLogs => Set<StaffQuickLookupLog>();
        public DbSet<LookupViewOption> LookupViewOptions => Set<LookupViewOption>();

        // --- Cloud Media Storage (Phase 5: FEAT-P5-08) ---
        public DbSet<CloudMediaFile> CloudMediaFiles => Set<CloudMediaFile>();

        // --- Attendance Score Column & Review (Phase 6: FEAT-P6-02) ---
        public DbSet<AttendanceGradingConfig> AttendanceGradingConfigs => Set<AttendanceGradingConfig>();
        public DbSet<GradeAuditLog> GradeAuditLogs => Set<GradeAuditLog>();

        // --- Attendance Formula Sample Preset & PDF (FEAT-ATT-SAMPLE) ---
        public DbSet<AttendanceFormulaConfig> AttendanceFormulaConfigs => Set<AttendanceFormulaConfig>();
        public DbSet<StudentAttendanceScoreDetail> StudentAttendanceScoreDetails => Set<StudentAttendanceScoreDetail>();

        // --- In-App Event Popup Banner & Auto Background (FEAT-EVT-POPUP) ---
        public DbSet<InAppPopup> InAppPopups => Set<InAppPopup>();
        public DbSet<InAppPopupBackgroundSchedule> InAppPopupBackgroundSchedules => Set<InAppPopupBackgroundSchedule>();

        // --- Persistent Data Protection Key Ring ---
        public DbSet<DataProtectionKeyRecord> DataProtectionKeys => Set<DataProtectionKeyRecord>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // TASK-710: Thiết lập Global Query Filter (Tự động lọc các bản ghi đã xóa mềm)
            modelBuilder.Entity<Student>().HasQueryFilter(e => !e.IsDeleted);
            modelBuilder.Entity<ClassRoom>().HasQueryFilter(e => !e.IsDeleted);
            modelBuilder.Entity<Enrollment>().HasQueryFilter(e => !e.IsDeleted);
            modelBuilder.Entity<AbsenceRequest>().HasQueryFilter(r => !r.Enrollment.IsDeleted);
            modelBuilder.Entity<AttendanceRuleConfig>().HasQueryFilter(r => !r.ClassRoom.IsDeleted);
            modelBuilder.Entity<ClassLessonDocument>(entity =>
            {
                entity.HasQueryFilter(d => !d.ClassRoom.IsDeleted);
                entity.HasOne(d => d.CloudFile)
                      .WithMany()
                      .HasForeignKey(d => d.CloudFileId)
                      .OnDelete(DeleteBehavior.SetNull);
                entity.HasIndex(d => d.CloudFileId);
            });

            // Đánh index cho trường IsDeleted để truy vấn cực nhanh
            modelBuilder.Entity<Student>(entity =>
            {
                entity.HasIndex(e => e.IsDeleted);
                entity.HasIndex(e => e.StudentCode);
                entity.HasIndex(e => new { e.LastName, e.FirstName });
                entity.HasIndex(e => e.ChristianName);
                entity.HasIndex(e => e.BaoDongPromiseDate);
                entity.HasIndex(e => e.CatechistPromiseDate);
                entity.HasOne(e => e.AvatarCloudFile)
                      .WithMany()
                      .HasForeignKey(e => e.AvatarCloudFileId)
                      .OnDelete(DeleteBehavior.SetNull);
                entity.HasIndex(e => e.AvatarCloudFileId);
            });
            modelBuilder.Entity<ClassRoom>().HasIndex(e => e.IsDeleted);
            modelBuilder.Entity<Enrollment>().HasIndex(e => e.IsDeleted);
            modelBuilder.Entity<Enrollment>().HasIndex(e => new { e.StudentId, e.AcademicYearId });

            modelBuilder.Entity<ClassRoom>(entity =>
            {
                entity.Property(c => c.IsGradeLocked).HasDefaultValue(false);
                entity.Property(c => c.Session)
                      .HasMaxLength(20)
                      .HasDefaultValue(GradeLevel.SessionMorning)
                      .IsRequired();

                entity.HasIndex(c => c.Session);
                entity.HasIndex(c => new { c.GradeLevel, c.Session });

                entity.HasOne(c => c.ClassRoomLocation)
                      .WithMany()
                      .HasForeignKey(c => c.ClassRoomLocationId)
                      .OnDelete(DeleteBehavior.SetNull);
            });

            // INV-D1 FIX: Ràng buộc duy nhất thực sự theo (StudentId, AcademicYearId) cho bản ghi chưa xóa mềm:
            // 1 học sinh chỉ được xếp tối đa 1 lớp trong cùng 1 niên khóa.
            modelBuilder.Entity<Enrollment>(entity =>
            {
                entity.HasIndex(e => new { e.StudentId, e.AcademicYearId })
                      .IsUnique()
                      .HasDatabaseName("UX_Enrollments_StudentId_AcademicYearId_Active")
                      .HasFilter("\"IsDeleted\" = false");

                entity.HasIndex(e => new { e.StudentId, e.ClassRoomId });
            });

            modelBuilder.Entity<Attendance>(entity =>
            {
                entity.HasQueryFilter(a => !a.Enrollment.IsDeleted);
                entity.HasIndex(a => new { a.EnrollmentId, a.AttendanceDate }).IsUnique();
                entity.HasIndex(a => a.AttendanceDate);
                entity.HasIndex(a => new { a.DayOfWeek, a.AttendedMass });
                entity.HasIndex(a => a.DayOfWeek);

                entity.Property(a => a.DayOfWeek).HasConversion<int>();
                entity.Property(a => a.AttendedMass).HasDefaultValue(false);
                entity.Property(a => a.MassStatus).HasMaxLength(20).HasDefaultValue("ABSENT_UNPERMITTED");
                entity.Property(a => a.ClassAttended).HasDefaultValue(false);
                entity.Property(a => a.ClassStatus).HasMaxLength(20).HasDefaultValue("ABSENT_UNPERMITTED");
                entity.Property(a => a.IsMakeUp).HasDefaultValue(false);
                entity.Property(a => a.CreatedAt).HasDefaultValueSql("NOW()");
            });

            modelBuilder.Entity<AttendanceAuditLog>(entity =>
            {
                entity.ToTable("AttendanceAuditLogs");
                entity.HasKey(a => a.Id);
                entity.HasQueryFilter(a => !a.Attendance.Enrollment.IsDeleted);

                entity.HasOne(a => a.Attendance)
                      .WithMany()
                      .HasForeignKey(a => a.AttendanceId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(a => a.AttendanceId);
                entity.HasIndex(a => a.CreatedAt);
                entity.HasIndex(a => a.ActionType);

                entity.Property(a => a.ActionType).HasMaxLength(50).IsRequired();
                entity.Property(a => a.ModifiedBy).HasMaxLength(100).HasDefaultValue("SYSTEM");
                entity.Property(a => a.Reason).HasMaxLength(255);
                entity.Property(a => a.IpAddress).HasMaxLength(45);
                entity.Property(a => a.CreatedAt).HasDefaultValueSql("NOW()");
            });

            modelBuilder.Entity<ClassTeacher>(entity =>
            {
                entity.ToTable("ClassTeachers");
                entity.HasKey(ct => ct.Id);
                entity.HasQueryFilter(ct => !ct.ClassRoom.IsDeleted);

                entity.HasOne(ct => ct.User)
                      .WithMany()
                      .HasForeignKey(ct => ct.UserId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(ct => ct.ClassRoom)
                      .WithMany(c => c.ClassTeachers)
                      .HasForeignKey(ct => ct.ClassRoomId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(ct => ct.AcademicYear)
                      .WithMany()
                      .HasForeignKey(ct => ct.AcademicYearId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.Property(ct => ct.TeacherName).HasMaxLength(100).IsRequired();
                entity.Property(ct => ct.RoleInClass).HasMaxLength(20).HasDefaultValue("HEAD");
                entity.Property(ct => ct.AssignedAt).HasDefaultValueSql("NOW()");
            });

            modelBuilder.Entity<User>(entity =>
            {
                entity.ToTable("Users");
                entity.HasKey(u => u.Id);

                entity.HasIndex(u => u.Username).IsUnique();
                entity.HasIndex(u => u.Email);
                entity.HasIndex(u => u.PhoneNumber);
                entity.HasIndex(u => u.Role);

                entity.Property(u => u.Username).HasMaxLength(50).IsRequired();
                entity.Property(u => u.PasswordHash).HasMaxLength(255).IsRequired();
                entity.Property(u => u.FirstName).HasMaxLength(100).IsRequired();
                entity.Property(u => u.ChristianName).HasMaxLength(50);
                entity.Property(u => u.Address).HasMaxLength(200);
                entity.Property(u => u.AvatarUrl).HasMaxLength(255);
                entity.Property(u => u.Role).HasMaxLength(30).HasDefaultValue(UserRole.Teacher);
                entity.Property(u => u.IsActive).HasDefaultValue(true);
                entity.Property(u => u.AccessFailedCount).HasDefaultValue(0);
                entity.Property(u => u.CreatedAt).HasDefaultValueSql("NOW()");
                entity.Property(u => u.ManagedGradeLevel).HasMaxLength(50).IsRequired(false);

                entity.HasOne(u => u.ClassTeacher)
                      .WithMany()
                      .HasForeignKey(u => u.ClassTeacherId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(u => u.Student)
                      .WithMany()
                      .HasForeignKey(u => u.StudentId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(u => u.LinkedStudent)
                      .WithOne()
                      .HasForeignKey<User>(u => u.LinkedStudentId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasIndex(u => u.LinkedStudentId)
                      .IsUnique()
                      .HasFilter("\"LinkedStudentId\" IS NOT NULL");

                entity.HasIndex(u => u.ManagedGradeLevel);

                entity.HasOne(u => u.AvatarCloudFile)
                      .WithMany()
                      .HasForeignKey(u => u.AvatarCloudFileId)
                      .OnDelete(DeleteBehavior.SetNull);
                entity.HasIndex(u => u.AvatarCloudFileId);
            });

            modelBuilder.Entity<RefreshToken>(entity =>
            {
                entity.ToTable("RefreshTokens");
                entity.HasKey(rt => rt.Id);

                entity.HasIndex(rt => rt.Token).IsUnique();
                entity.HasIndex(rt => rt.UserId);

                entity.HasOne(rt => rt.User)
                      .WithMany(u => u.RefreshTokens)
                      .HasForeignKey(rt => rt.UserId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.Property(rt => rt.Token).HasMaxLength(255).IsRequired();
                entity.Property(rt => rt.CreatedAt).HasDefaultValueSql("NOW()");
            });

            modelBuilder.Entity<Announcement>(entity =>
            {
                entity.ToTable("Announcements");
                entity.HasKey(a => a.Id);

                entity.Property(a => a.Title).HasMaxLength(200).IsRequired();
                entity.Property(a => a.Scope).HasMaxLength(20).HasDefaultValue("ALL");
                entity.Property(a => a.Priority).HasMaxLength(20).HasDefaultValue("NORMAL");
                entity.Property(a => a.IsPinned).HasDefaultValue(false);
                entity.Property(a => a.IsActive).HasDefaultValue(true);
                entity.Property(a => a.CreatedAt).HasDefaultValueSql("NOW()");

                entity.HasOne(a => a.TargetClassRoom)
                      .WithMany()
                      .HasForeignKey(a => a.TargetClassRoomId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasIndex(a => a.CreatedAt);
                entity.HasIndex(a => a.Scope);
                entity.HasIndex(a => a.TargetGradeLevel);
                entity.HasIndex(a => a.IsPinned);
            });

            // 4. FACILITIES & LOGISTICS (EPIC 9)
            modelBuilder.Entity<BuildingZone>(entity =>
            {
                entity.ToTable("BuildingZones");
                entity.HasKey(z => z.Id);
                entity.Property(z => z.ZoneName).HasMaxLength(100).IsRequired();
                entity.Property(z => z.ZoneCode).HasMaxLength(20);
                entity.Property(z => z.DisplayOrder).HasDefaultValue(1);
            });

            modelBuilder.Entity<ClassRoomLocation>(entity =>
            {
                entity.ToTable("ClassRoomLocations");
                entity.HasKey(l => l.Id);
                entity.Property(l => l.RoomName).HasMaxLength(50).IsRequired();
                entity.Property(l => l.FloorNumber).HasDefaultValue(1);
                entity.Property(l => l.Capacity).HasDefaultValue(40);
                entity.Property(l => l.IsAvailable).HasDefaultValue(true);

                entity.HasOne(l => l.BuildingZone)
                      .WithMany(z => z.Rooms)
                      .HasForeignKey(l => l.BuildingZoneId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(l => new { l.BuildingZoneId, l.FloorNumber });
            });

            modelBuilder.Entity<ClassSchedule>(entity =>
            {
                entity.ToTable("ClassSchedules");
                entity.HasKey(s => s.Id);
                entity.HasQueryFilter(s => !s.ClassRoom.IsDeleted);

                entity.HasOne(s => s.ClassRoom)
                      .WithMany()
                      .HasForeignKey(s => s.ClassRoomId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(s => s.ClassRoomLocation)
                      .WithMany()
                      .HasForeignKey(s => s.ClassRoomLocationId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.Property(s => s.DayOfWeek).HasConversion<int>();
                entity.Property(s => s.Notes).HasMaxLength(255);

                entity.HasIndex(s => new { s.ClassRoomLocationId, s.DayOfWeek, s.StartTime });
                entity.HasIndex(s => s.ClassRoomId);
            });

            modelBuilder.Entity<RoomIncidentReport>(entity =>
            {
                entity.ToTable("RoomIncidentReports");
                entity.HasKey(r => r.Id);

                entity.HasOne(r => r.ClassRoomLocation)
                      .WithMany()
                      .HasForeignKey(r => r.ClassRoomLocationId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(r => r.ReporterUser)
                      .WithMany()
                      .HasForeignKey(r => r.ReporterUserId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.Property(r => r.DeviceType).HasMaxLength(50).IsRequired();
                entity.Property(r => r.Severity).HasMaxLength(20).HasDefaultValue("NORMAL");
                entity.Property(r => r.Description).HasMaxLength(500).IsRequired();
                entity.Property(r => r.Status).HasMaxLength(30).HasDefaultValue("PENDING");
                entity.Property(r => r.ResolutionNotes).HasMaxLength(255);
                entity.Property(r => r.ReportedAt).HasDefaultValueSql("NOW()");

                entity.HasIndex(r => new { r.ClassRoomLocationId, r.Status });
                entity.HasIndex(r => r.ReporterUserId);

                entity.HasOne(r => r.CloudImageFile)
                      .WithMany()
                      .HasForeignKey(r => r.CloudImageFileId)
                      .OnDelete(DeleteBehavior.SetNull);
                entity.HasIndex(r => r.CloudImageFileId);
            });

            modelBuilder.Entity<ClassLessonPlan>(entity =>
            {
                entity.ToTable("ClassLessonPlans");
                entity.HasKey(p => p.Id);
                entity.HasQueryFilter(p => !p.ClassRoom.IsDeleted);

                entity.HasOne(p => p.ClassRoom)
                      .WithMany()
                      .HasForeignKey(p => p.ClassRoomId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(p => p.AcademicYear)
                      .WithMany()
                      .HasForeignKey(p => p.AcademicYearId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(p => p.AssignedTeacherUser)
                      .WithMany()
                      .HasForeignKey(p => p.AssignedTeacherUserId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.Property(p => p.LiturgicalDay).HasMaxLength(100);
                entity.Property(p => p.LessonCode).HasMaxLength(50);
                entity.Property(p => p.TopicTitle).HasMaxLength(255).IsRequired();
                entity.Property(p => p.AssignedTeacherName).HasMaxLength(100);
                entity.Property(p => p.EventNotes).HasMaxLength(500);
                entity.Property(p => p.IsExamDay).HasDefaultValue(false);
                entity.Property(p => p.IsDayOff).HasDefaultValue(false);

                entity.HasIndex(p => new { p.ClassRoomId, p.LessonDate });
                entity.HasIndex(p => p.AcademicYearId);
                entity.HasIndex(p => p.AssignedTeacherUserId);
                entity.HasOne(p => p.CurriculumDocument)
                      .WithMany(c => c.LessonPlans)
                      .HasForeignKey(p => p.CurriculumDocumentId)
                      .OnDelete(DeleteBehavior.SetNull);
                entity.HasIndex(p => p.CurriculumDocumentId);
            });

            // --- FEAT-P5-07: Class Curriculum Documents & Versions ---
            modelBuilder.Entity<ClassCurriculumDocument>(entity =>
            {
                entity.ToTable("ClassCurriculumDocuments");
                entity.HasKey(c => c.Id);
                entity.HasQueryFilter(c => !c.ClassRoom.IsDeleted);
                entity.HasOne(c => c.ClassRoom).WithMany().HasForeignKey(c => c.ClassRoomId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(c => c.AcademicYear).WithMany().HasForeignKey(c => c.AcademicYearId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(c => c.CreatedByUser).WithMany().HasForeignKey(c => c.CreatedByUserId).OnDelete(DeleteBehavior.SetNull);
                entity.HasOne(c => c.UpdatedByUser).WithMany().HasForeignKey(c => c.UpdatedByUserId).OnDelete(DeleteBehavior.SetNull);
                entity.HasMany(c => c.Versions).WithOne(v => v.CurriculumDocument).HasForeignKey(v => v.ClassCurriculumDocumentId).OnDelete(DeleteBehavior.Cascade);
                entity.HasIndex(c => new { c.ClassRoomId, c.AcademicYearId });
                entity.HasIndex(c => c.AcademicYearId);
                entity.HasOne(c => c.CloudFile).WithMany().HasForeignKey(c => c.CloudFileId).OnDelete(DeleteBehavior.SetNull);
                entity.HasIndex(c => c.CloudFileId);
            });

            modelBuilder.Entity<ClassCurriculumVersion>(entity =>
            {
                entity.ToTable("ClassCurriculumVersions");
                entity.HasKey(v => v.Id);
                entity.HasQueryFilter(v => !v.CurriculumDocument.ClassRoom.IsDeleted);
                entity.HasOne(v => v.CurriculumDocument).WithMany(c => c.Versions).HasForeignKey(v => v.ClassCurriculumDocumentId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(v => v.CreatedByUser).WithMany().HasForeignKey(v => v.CreatedByUserId).OnDelete(DeleteBehavior.SetNull);
                entity.HasOne(v => v.CloudFile).WithMany().HasForeignKey(v => v.CloudFileId).OnDelete(DeleteBehavior.SetNull);
                entity.HasIndex(v => new { v.ClassCurriculumDocumentId, v.VersionNumber });
                entity.HasIndex(v => v.CreatedAt);
                entity.HasIndex(v => v.CloudFileId);
            });

            // 5. GOVERNANCE & ROLES (TASK-906 & TASK-907)
            modelBuilder.Entity<BranchHeadAssignment>(entity =>
            {
                entity.ToTable("BranchHeadAssignments");
                entity.HasKey(b => b.Id);

                entity.HasOne(b => b.User)
                      .WithMany()
                      .HasForeignKey(b => b.UserId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(b => b.AcademicYear)
                      .WithMany()
                      .HasForeignKey(b => b.AcademicYearId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(b => b.AssignedByUser)
                      .WithMany()
                      .HasForeignKey(b => b.AssignedByUserId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.Property(b => b.ManagedGradeLevel).HasMaxLength(50).IsRequired();
                entity.Property(b => b.Notes).HasMaxLength(255);
                entity.Property(b => b.AssignedAt).HasDefaultValueSql("NOW()");

                entity.HasIndex(b => new { b.AcademicYearId, b.ManagedGradeLevel }).IsUnique();
                entity.HasIndex(b => b.UserId);
            });

            modelBuilder.Entity<UserRoleHistory>(entity =>
            {
                entity.ToTable("UserRoleHistory");
                entity.HasKey(h => h.Id);

                entity.HasOne(h => h.User)
                      .WithMany()
                      .HasForeignKey(h => h.UserId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(h => h.AcademicYear)
                      .WithMany()
                      .HasForeignKey(h => h.AcademicYearId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(h => h.ChangedByUser)
                      .WithMany()
                      .HasForeignKey(h => h.ChangedByUserId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.Property(h => h.OldRole).HasMaxLength(30).IsRequired();
                entity.Property(h => h.NewRole).HasMaxLength(30).IsRequired();
                entity.Property(h => h.Reason).HasMaxLength(255);
                entity.Property(h => h.ChangedAt).HasDefaultValueSql("NOW()");

                entity.HasIndex(h => new { h.UserId, h.AcademicYearId });
                entity.HasIndex(h => h.ChangedAt);
            });

            // 6. GRADE CONFIGURATION & RECORDS (TASK-1001, TASK-1002)
            modelBuilder.Entity<GradeConfiguration>(entity =>
            {
                entity.ToTable("GradeConfigurations");
                entity.HasKey(g => g.Id);

                entity.HasOne(g => g.AcademicYear)
                      .WithMany()
                      .HasForeignKey(g => g.AcademicYearId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(g => g.ClassRoom)
                      .WithMany()
                      .HasForeignKey(g => g.ClassRoomId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasIndex(g => new { g.AcademicYearId, g.GradeLevel, g.Semester });
                entity.Property(g => g.WeightFactor).HasDefaultValue(1);
                entity.Property(g => g.IsSacramentExam).HasDefaultValue(false);
                entity.Property(g => g.IsRequired).HasDefaultValue(true);
                entity.Property(g => g.CreatedAt).HasDefaultValueSql("NOW()");
            });

            modelBuilder.Entity<GradeRecord>(entity =>
            {
                entity.ToTable("GradeRecords");
                entity.HasKey(r => r.Id);
                entity.HasQueryFilter(r => !r.Enrollment.IsDeleted);

                entity.HasOne(r => r.Enrollment)
                      .WithMany(e => e.GradeRecords)
                      .HasForeignKey(r => r.EnrollmentId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(r => r.GradeConfiguration)
                      .WithMany(g => g.GradeRecords)
                      .HasForeignKey(r => r.GradeConfigurationId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(r => new { r.EnrollmentId, r.GradeConfigurationId })
                      .IsUnique();

                entity.Property(r => r.UpdatedAt).HasDefaultValueSql("NOW()");
            });

            modelBuilder.Entity<GradeColumn>()
                .HasIndex(g => new { g.AcademicYear, g.Semester, g.ClassId, g.ColumnCode })
                .IsUnique();

            modelBuilder.Entity<StudentGrade>()
                .HasIndex(sg => new { sg.StudentId, sg.GradeColumnId, sg.Semester })
                .IsUnique();

            modelBuilder.Entity<AttendanceScoreRule>()
                .HasIndex(r => new { r.AcademicYear, r.Semester })
                .IsUnique();

            modelBuilder.Entity<GradingFormula>()
                .HasIndex(f => new { f.AcademicYear, f.Semester })
                .IsUnique();

            modelBuilder.Entity<StudentGradeSummary>()
                .HasIndex(s => new { s.StudentId, s.AcademicYear, s.Semester })
                .IsUnique();

            modelBuilder.Entity<TeacherClass>()
                .HasIndex(t => new { t.UserId, t.ClassId, t.AcademicYear }).IsUnique();

            // 6.1. PromotionRuleConfig (TASK-P3-01.1)
            modelBuilder.Entity<PromotionRuleConfig>(entity =>
            {
                entity.HasKey(e => e.Id);

                entity.HasOne(e => e.AcademicYear)
                      .WithMany()
                      .HasForeignKey(e => e.AcademicYearId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(e => new { e.AcademicYearId, e.GradeLevel })
                      .IsUnique()
                      .HasFilter("\"IsDeleted\" = false");

                entity.HasQueryFilter(e => !e.IsDeleted);
            });

            // 6.2. StudentRegistrationRequest (TASK-P3-02.1)
            modelBuilder.Entity<StudentRegistrationRequest>(entity =>
            {
                entity.HasKey(e => e.Id);

                entity.HasOne(e => e.AcademicYear)
                      .WithMany()
                      .HasForeignKey(e => e.AcademicYearId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(e => e.CreatedStudent)
                      .WithMany()
                      .HasForeignKey(e => e.CreatedStudentId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(e => e.AssignedClass)
                      .WithMany()
                      .HasForeignKey(e => e.AssignedClassId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasIndex(e => new { e.Status, e.CreatedAt });
                entity.HasIndex(e => new { e.ParentPhone, e.DateOfBirth });

                entity.HasQueryFilter(e => !e.IsDeleted);
            });

            // 6.3. StudentSacramentRecord (TASK-P3-03.1: Sổ bộ Bí tích điện tử)
            modelBuilder.Entity<StudentSacramentRecord>(entity =>
            {
                entity.ToTable("StudentSacramentRecords");
                entity.HasKey(r => r.Id);
                entity.HasQueryFilter(r => !r.IsDeleted);

                entity.HasOne(r => r.Student)
                      .WithMany()
                      .HasForeignKey(r => r.StudentId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.Property(r => r.ParishName).HasMaxLength(150).IsRequired();
                entity.Property(r => r.PriestName).HasMaxLength(120).IsRequired(false);
                entity.Property(r => r.GodparentName).HasMaxLength(120).IsRequired(false);
                entity.Property(r => r.RegistryBookNumber).HasMaxLength(100).IsRequired(false);
                entity.Property(r => r.Notes).HasMaxLength(500).IsRequired(false);
                entity.Property(r => r.CreatedBy).HasMaxLength(100).IsRequired(false);
                entity.Property(r => r.UpdatedBy).HasMaxLength(100).IsRequired(false);

                entity.HasIndex(r => new { r.StudentId, r.SacramentType })
                      .IsUnique()
                      .HasFilter("\"IsDeleted\" = false");
            });

            modelBuilder.Entity<SacramentApprovalBatch>(entity =>
            {
                entity.ToTable("SacramentApprovalBatches");
                entity.HasKey(b => b.Id);
                entity.HasQueryFilter(b => !b.IsDeleted);

                entity.HasIndex(b => new { b.AcademicYearId, b.GradeLevel, b.SacramentType });
                entity.HasIndex(b => b.Status);
                entity.HasIndex(b => b.IsDeleted);

                entity.HasOne(b => b.AcademicYear)
                      .WithMany()
                      .HasForeignKey(b => b.AcademicYearId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(b => b.ClassRoom)
                      .WithMany()
                      .HasForeignKey(b => b.ClassRoomId)
                      .OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<SacramentApprovalItem>(entity =>
            {
                entity.ToTable("SacramentApprovalItems");
                entity.HasKey(i => i.Id);
                entity.HasQueryFilter(i => !i.Batch!.IsDeleted && !i.Enrollment!.IsDeleted && !i.Student!.IsDeleted);

                entity.HasIndex(i => new { i.BatchId, i.StudentId }).IsUnique();
                entity.HasIndex(i => i.EnrollmentId);

                entity.HasOne(i => i.Batch)
                      .WithMany(b => b.Items)
                      .HasForeignKey(i => i.BatchId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(i => i.Student)
                      .WithMany()
                      .HasForeignKey(i => i.StudentId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(i => i.Enrollment)
                      .WithMany()
                      .HasForeignKey(i => i.EnrollmentId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            // Thêm cấu hình vào cuối hàm OnModelCreating(ModelBuilder modelBuilder):
            modelBuilder.Entity<MassCampaign>(entity =>
            {
                entity.ToTable("MassCampaigns");
                entity.HasKey(c => c.Id);
                entity.HasQueryFilter(c => !c.IsDeleted);

                entity.HasIndex(c => new { c.AcademicYearId, c.ClassRoomId, c.Status });
                entity.HasIndex(c => c.IsDeleted);

                entity.HasOne(c => c.AcademicYear)
                      .WithMany()
                      .HasForeignKey(c => c.AcademicYearId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(c => c.ClassRoom)
                      .WithMany()
                      .HasForeignKey(c => c.ClassRoomId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<MassCampaignRecord>(entity =>
            {
                entity.ToTable("MassCampaignRecords");
                entity.HasKey(r => r.Id);
                entity.HasQueryFilter(r => !r.Campaign!.IsDeleted && !r.Enrollment!.IsDeleted && !r.Student!.IsDeleted);

                entity.HasIndex(r => new { r.CampaignId, r.EnrollmentId, r.AttendanceDate }).IsUnique();
                entity.HasIndex(r => new { r.StudentId, r.AttendanceDate });

                entity.HasOne(r => r.Campaign)
                      .WithMany(c => c.Records)
                      .HasForeignKey(r => r.CampaignId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(r => r.Student)
                      .WithMany()
                      .HasForeignKey(r => r.StudentId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(r => r.Enrollment)
                      .WithMany()
                      .HasForeignKey(r => r.EnrollmentId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<StudentCodeHistory>(entity =>
            {
                entity.ToTable("StudentCodeHistories");
                entity.HasKey(h => h.Id);
                entity.HasQueryFilter(h => !h.Student!.IsDeleted);

                entity.HasIndex(h => h.OriginalCode);
                entity.HasIndex(h => h.ArchivedYearCode);
                entity.HasIndex(h => h.NewCode);
                entity.HasIndex(h => new { h.StudentId, h.SourceAcademicYearId });

                entity.HasOne(h => h.Student)
                      .WithMany()
                      .HasForeignKey(h => h.StudentId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(h => h.SourceAcademicYear)
                      .WithMany()
                      .HasForeignKey(h => h.SourceAcademicYearId)
                      .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<AttendanceDisputeRequest>(entity =>
            {
                entity.ToTable("AttendanceDisputeRequests");
                entity.HasKey(d => d.Id);
                entity.HasQueryFilter(d => !d.ClassRoom!.IsDeleted && !d.Enrollment!.IsDeleted && !d.Student!.IsDeleted);

                entity.HasIndex(d => new { d.ClassRoomId, d.Status, d.CreatedAt });
                entity.HasIndex(d => new { d.EnrollmentId, d.AttendanceDate, d.SessionScope });

                entity.HasOne(d => d.Enrollment)
                      .WithMany()
                      .HasForeignKey(d => d.EnrollmentId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(d => d.Student)
                      .WithMany()
                      .HasForeignKey(d => d.StudentId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(d => d.ClassRoom)
                      .WithMany()
                      .HasForeignKey(d => d.ClassRoomId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(d => d.Campaign)
                      .WithMany()
                      .HasForeignKey(d => d.CampaignId)
                      .OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<FeaturePermissionRule>(entity =>
            {
                entity.ToTable("FeaturePermissionRules");
                entity.HasKey(r => r.Id);
                entity.HasIndex(r => r.FeatureCode).IsUnique();
                entity.HasIndex(r => new { r.MasterCode, r.IsEnabled, r.SortOrder });
                entity.Property(r => r.SeasonMode).HasMaxLength(30).HasDefaultValue(FeatureSeasonMode.Always);
            });

            // FEAT-P5-01 (TASK-P5-01.1): Cấu hình Schema Lịch sử Tra cứu & Chế độ xem
            modelBuilder.Entity<StaffQuickLookupLog>(entity =>
            {
                entity.ToTable("StaffQuickLookupLogs");
                entity.HasKey(l => l.Id);
                entity.HasQueryFilter(l => !l.Student!.IsDeleted);

                entity.HasIndex(l => new { l.UserId, l.LookedUpAt });
                entity.HasIndex(l => l.StudentId);

                entity.Property(l => l.SearchTerm).HasMaxLength(150);
                entity.Property(l => l.SelectedOption).HasMaxLength(50).HasDefaultValue("OVERVIEW");
                entity.Property(l => l.IpAddress).HasMaxLength(50);
                entity.Property(l => l.LookedUpAt).HasDefaultValueSql("NOW()");

                entity.HasOne(l => l.User)
                      .WithMany()
                      .HasForeignKey(l => l.UserId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(l => l.Student)
                      .WithMany()
                      .HasForeignKey(l => l.StudentId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<LookupViewOption>(entity =>
            {
                entity.ToTable("LookupViewOptions");
                entity.HasKey(o => o.Id);

                entity.HasIndex(o => o.OptionCode).IsUnique();

                entity.Property(o => o.OptionCode).HasMaxLength(50).IsRequired();
                entity.Property(o => o.DisplayName).HasMaxLength(100).IsRequired();
                entity.Property(o => o.Description).HasMaxLength(255);
                entity.Property(o => o.IconClass).HasMaxLength(50).HasDefaultValue("bi-card-list");
                entity.Property(o => o.BadgeColor).HasMaxLength(30).HasDefaultValue("primary");
                entity.Property(o => o.SortOrder).HasDefaultValue(1);
                entity.Property(o => o.IsActive).HasDefaultValue(true);

                // Seed 4 Options mặc định theo yêu cầu FEAT-P5-01
                entity.HasData(
                    new LookupViewOption
                    {
                        Id = 1,
                        OptionCode = "OVERVIEW",
                        DisplayName = "Tổng quan",
                        Description = "Hồ sơ cá nhân, phân bổ lớp học & tóm tắt tình trạng hiện tại",
                        IconClass = "bi-person-badge",
                        BadgeColor = "primary",
                        SortOrder = 1,
                        IsActive = true
                    },
                    new LookupViewOption
                    {
                        Id = 2,
                        OptionCode = "ATTENDANCE_DETAIL",
                        DisplayName = "Chuyên cần & Chiến dịch",
                        Description = "Lễ Chúa Nhật & Thứ Năm gần nhất, giờ học & Chiến dịch đi lễ 1 tháng",
                        IconClass = "bi-calendar-check",
                        BadgeColor = "success",
                        SortOrder = 2,
                        IsActive = true
                    },
                    new LookupViewOption
                    {
                        Id = 3,
                        OptionCode = "ACADEMIC_2Y_SACRAMENT",
                        DisplayName = "Lịch sử 2 năm & Bí tích",
                        Description = "ĐTB cả năm, tỷ lệ chuyên cần 2 năm trước, bảng điểm & mốc Bí tích",
                        IconClass = "bi-journal-bookmark",
                        BadgeColor = "warning",
                        SortOrder = 3,
                        IsActive = true
                    },
                    new LookupViewOption
                    {
                        Id = 4,
                        OptionCode = "PARENT_CONTACT",
                        DisplayName = "Liên hệ phụ huynh",
                        Description = "Thông tin liên hệ phụ huynh, địa chỉ & mẫu soạn tin nhắn Zalo/SMS",
                        IconClass = "bi-telephone",
                        BadgeColor = "info",
                        SortOrder = 4,
                        IsActive = true
                    }
                );
            });

            // FEAT-P5-08: Cấu hình bảng CloudMediaFiles (Lưu trữ đám mây Google Drive & Fallback nội bộ)
            modelBuilder.Entity<CloudMediaFile>(entity =>
            {
                entity.ToTable("CloudMediaFiles");
                entity.HasKey(e => e.Id);
                entity.HasQueryFilter(e => !e.IsDeleted);

                entity.Property(e => e.Category).HasMaxLength(50).IsRequired();
                entity.Property(e => e.EntityName).HasMaxLength(80);
                entity.Property(e => e.OriginalFileName).HasMaxLength(255).IsRequired();
                entity.Property(e => e.StoredFileName).HasMaxLength(255).IsRequired();
                entity.Property(e => e.ContentType).HasMaxLength(120).IsRequired();
                entity.Property(e => e.Sha256Hash).HasMaxLength(64);
                entity.Property(e => e.StorageProvider).HasMaxLength(30).IsRequired().HasDefaultValue(CloudStorageProvider.GoogleDrive);
                entity.Property(e => e.ExternalFileId).HasMaxLength(150);
                entity.Property(e => e.ExternalFolderId).HasMaxLength(150);
                entity.Property(e => e.DriveFolderPath).HasMaxLength(300);
                entity.Property(e => e.LocalFallbackPath).HasMaxLength(500);
                entity.Property(e => e.SyncStatus).HasMaxLength(20).IsRequired().HasDefaultValue(CloudSyncStatus.Success);
                entity.Property(e => e.RetryCount).HasDefaultValue(0);
                entity.Property(e => e.LastError).HasMaxLength(1000);
                entity.Property(e => e.UploadedBy).HasMaxLength(100);
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("NOW()");
                entity.Property(e => e.IsDeleted).HasDefaultValue(false);

                entity.HasIndex(e => new { e.Category, e.SyncStatus, e.CreatedAt });
                entity.HasIndex(e => new { e.EntityName, e.EntityId });
                entity.HasIndex(e => e.ExternalFileId);
                entity.HasIndex(e => new { e.StorageProvider, e.SyncStatus });
                entity.HasIndex(e => e.IsDeleted);
            });

            // FEAT-P6-02 (TASK-ATT-03): Cấu hình khung thời gian & công thức điểm Chuyên cần theo lớp/học kỳ
            modelBuilder.Entity<AttendanceGradingConfig>(entity =>
            {
                entity.ToTable("AttendanceGradingConfigs");
                entity.HasKey(e => e.Id);
                entity.HasQueryFilter(e => !e.ClassRoom.IsDeleted);

                entity.HasOne(e => e.AcademicYear)
                      .WithMany()
                      .HasForeignKey(e => e.AcademicYearId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.ClassRoom)
                      .WithMany()
                      .HasForeignKey(e => e.ClassRoomId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.UpdatedByUser)
                      .WithMany()
                      .HasForeignKey(e => e.UpdatedByUserId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.Property(e => e.FormulaJson).IsRequired();
                entity.Property(e => e.UpdatedBy).HasMaxLength(100);
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("NOW()");
                entity.Property(e => e.UpdatedAt).HasDefaultValueSql("NOW()");

                entity.HasIndex(e => new { e.AcademicYearId, e.ClassRoomId, e.Semester }).IsUnique();
                entity.HasIndex(e => e.ClassRoomId);
            });

            // FEAT-P6-02 (TASK-ATT-07): Nhật ký kiểm toán chốt điểm Chuyên cần
            modelBuilder.Entity<GradeAuditLog>(entity =>
            {
                entity.ToTable("AttendanceScoreAuditLogs");
                entity.HasKey(e => e.Id);
                entity.HasQueryFilter(e => !e.Enrollment.IsDeleted);

                entity.HasOne(e => e.GradeRecord)
                      .WithMany()
                      .HasForeignKey(e => e.GradeRecordId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(e => e.Enrollment)
                      .WithMany()
                      .HasForeignKey(e => e.EnrollmentId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.GradeConfiguration)
                      .WithMany()
                      .HasForeignKey(e => e.GradeConfigurationId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.UpdatedByUser)
                      .WithMany()
                      .HasForeignKey(e => e.UpdatedByUserId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.Property(e => e.ActionSource).HasMaxLength(40).IsRequired().HasDefaultValue("STEP5_REAL");
                entity.Property(e => e.UpdatedBy).HasMaxLength(100).IsRequired().HasDefaultValue("SYSTEM");
                entity.Property(e => e.ManualNote).HasMaxLength(255);
                entity.Property(e => e.BreakdownSummary).HasMaxLength(500);
                entity.Property(e => e.IpAddress).HasMaxLength(45);
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("NOW()");

                entity.HasIndex(e => new { e.EnrollmentId, e.GradeConfigurationId, e.CreatedAt });
                entity.HasIndex(e => e.GradeRecordId);
                entity.HasIndex(e => e.CreatedAt);
            });

            // FEAT-EVT-POPUP (TASK-EVT-01): Cấu hình In-App Popup & Lịch Background Mùa/Tuần
            modelBuilder.Entity<InAppPopup>(entity =>
            {
                entity.HasQueryFilter(e => !e.IsDeleted);

                entity.HasOne(e => e.DefaultBgCloudFile)
                      .WithMany()
                      .HasForeignKey(e => e.DefaultBgCloudFileId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.ContentHtml).IsRequired(false);
                entity.Property(e => e.CtaText).HasMaxLength(100);
                entity.Property(e => e.CtaUrl).HasMaxLength(500);
                entity.Property(e => e.TargetAudience).HasMaxLength(30).IsRequired().HasDefaultValue(PopupTargetAudience.All);
                entity.Property(e => e.DismissPolicy).HasMaxLength(30).IsRequired().HasDefaultValue(PopupDismissPolicy.OncePerDay);
                entity.Property(e => e.BgScheduleMode).HasMaxLength(30).IsRequired().HasDefaultValue(PopupBgScheduleMode.Auto);
                entity.Property(e => e.PriorityLevel).HasMaxLength(20).IsRequired().HasDefaultValue(PopupPriorityLevel.Medium);
                entity.Property(e => e.Version).HasDefaultValue(1);
                entity.Property(e => e.IsActive).HasDefaultValue(false);
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("NOW()");
                entity.Property(e => e.UpdatedBy).HasMaxLength(100);
                entity.Property(e => e.IsDeleted).HasDefaultValue(false);

                entity.HasIndex(e => e.IsDeleted);
                entity.HasIndex(e => e.IsActive);
                entity.HasIndex(e => new { e.IsActive, e.StartDate, e.EndDate });
                entity.HasIndex(e => e.PriorityLevel);
                entity.HasIndex(e => e.DefaultBgCloudFileId);
            });

            modelBuilder.Entity<InAppPopupBackgroundSchedule>(entity =>
            {
                entity.HasQueryFilter(s => !s.Popup.IsDeleted);

                entity.HasOne(s => s.Popup)
                      .WithMany(p => p.BackgroundSchedules)
                      .HasForeignKey(s => s.PopupId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(s => s.CloudFile)
                      .WithMany()
                      .HasForeignKey(s => s.CloudFileId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.Property(s => s.ScheduleType).HasMaxLength(20).IsRequired().HasDefaultValue(PopupScheduleType.Seasonal);
                entity.Property(s => s.Label).HasMaxLength(120);
                entity.Property(s => s.SortOrder).HasDefaultValue(0);
                entity.Property(s => s.CreatedAt).HasDefaultValueSql("NOW()");

                entity.HasIndex(s => new { s.PopupId, s.ScheduleType, s.SortOrder });
                entity.HasIndex(s => s.IsoWeekNumber);
                entity.HasIndex(s => s.CloudFileId);
            });

            // FEAT-ATT-SAMPLE (TASK-ATT-08): Cấu hình công thức chấm điểm chuyên cần 2 tầng (PARISH_SAMPLE & CLASS_CUSTOM)
            // Lưu ý: KHÔNG thêm HasQueryFilter(!e.ClassRoom.IsDeleted) vì ClassId = NULL với bản ghi PARISH_SAMPLE.
            modelBuilder.Entity<AttendanceFormulaConfig>(entity =>
            {
                entity.ToTable("AttendanceFormulaConfigs");
                entity.HasKey(e => e.Id);

                entity.HasOne(e => e.AcademicYear)
                      .WithMany()
                      .HasForeignKey(e => e.AcademicYearId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.ClassRoom)
                      .WithMany()
                      .HasForeignKey(e => e.ClassId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.ReferencePdfFile)
                      .WithMany()
                      .HasForeignKey(e => e.ReferencePdfFileId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(e => e.UpdatedByUser)
                      .WithMany()
                      .HasForeignKey(e => e.UpdatedByUserId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.Property(e => e.ScopeType).HasMaxLength(20).IsRequired().HasDefaultValue(AttendanceFormulaScopeType.ParishSample);
                entity.Property(e => e.FormulaJson).IsRequired();
                entity.Property(e => e.UpdatedBy).HasMaxLength(100);
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("NOW()");
                entity.Property(e => e.UpdatedAt).HasDefaultValueSql("NOW()");

                entity.HasIndex(e => new { e.AcademicYearId, e.Semester })
                      .IsUnique()
                      .HasDatabaseName("UX_AttendanceFormulaConfigs_ParishSample")
                      .HasFilter("\"ScopeType\" = 'PARISH_SAMPLE' AND \"ClassId\" IS NULL");

                entity.HasIndex(e => new { e.AcademicYearId, e.Semester, e.ClassId })
                      .IsUnique()
                      .HasDatabaseName("UX_AttendanceFormulaConfigs_ClassCustom")
                      .HasFilter("\"ScopeType\" = 'CLASS_CUSTOM' AND \"ClassId\" IS NOT NULL");

                entity.HasIndex(e => e.ClassId);
                entity.HasIndex(e => e.ReferencePdfFileId);
            });

            modelBuilder.Entity<DataProtectionKeyRecord>(entity =>
            {
                entity.ToTable("DataProtectionKeys");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.FriendlyName).HasMaxLength(255);
                entity.Property(e => e.Xml).IsRequired();
                entity.Property(e => e.CreatedAtUtc).HasDefaultValueSql("NOW()");
            });

            // FEAT-ATT-SAMPLE: Bảng phụ lưu chi tiết điểm thành phần chuyên cần (CC Đi học, CC Đi lễ CN, Cộng Lễ T5) gắn theo StudentId
            modelBuilder.Entity<StudentAttendanceScoreDetail>(entity =>
            {
                entity.ToTable("StudentAttendanceScoreDetails");
                entity.HasKey(e => e.Id);
                entity.HasQueryFilter(e => !e.Student.IsDeleted);

                entity.HasOne(e => e.Student)
                      .WithMany()
                      .HasForeignKey(e => e.StudentId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.Enrollment)
                      .WithMany()
                      .HasForeignKey(e => e.EnrollmentId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.AcademicYear)
                      .WithMany()
                      .HasForeignKey(e => e.AcademicYearId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.ClassRoom)
                      .WithMany()
                      .HasForeignKey(e => e.ClassRoomId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.GradeRecord)
                      .WithMany()
                      .HasForeignKey(e => e.GradeRecordId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(e => e.UpdatedByUser)
                      .WithMany()
                      .HasForeignKey(e => e.UpdatedByUserId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.Property(e => e.ThursdayBonusScore).HasDefaultValue(0.00m);
                entity.Property(e => e.SundayMassIncluded).HasDefaultValue(true);
                entity.Property(e => e.UnexcusedRemindedOnTime).HasDefaultValue(false);
                entity.Property(e => e.IsManualOverride).HasDefaultValue(false);
                entity.Property(e => e.ManualNote).HasMaxLength(255);
                entity.Property(e => e.BreakdownSummary).HasMaxLength(500);
                entity.Property(e => e.UpdatedBy).HasMaxLength(100);
                entity.Property(e => e.CreatedAt).HasDefaultValueSql("NOW()");
                entity.Property(e => e.UpdatedAt).HasDefaultValueSql("NOW()");

                entity.HasIndex(e => new { e.StudentId, e.AcademicYearId, e.Semester })
                      .IsUnique()
                      .HasDatabaseName("UX_StudentAttendanceScoreDetails_Student_Year_Semester");

                entity.HasIndex(e => new { e.ClassRoomId, e.AcademicYearId, e.Semester });
                entity.HasIndex(e => e.EnrollmentId);
                entity.HasIndex(e => e.GradeRecordId);
            });
        }

        /// <summary>
        /// TASK-710 & INV-D2 FIX: Ghi đè cả SaveChanges(bool) và SaveChangesAsync(bool, CancellationToken)
        /// (mọi overload của EF Core đều đi qua 2 phương thức gốc này) để đảm bảo Soft Delete và chuẩn hóa
        /// StudentCode chữ hoa không bao giờ bị bỏ qua bởi lời gọi đồng bộ hoặc acceptAllChangesOnSuccess.
        /// </summary>
        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            ApplyEntitySaveConventions();
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            ApplyEntitySaveConventions();
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        private void ApplyEntitySaveConventions()
        {
            foreach (var entry in ChangeTracker.Entries<ISoftDelete>())
            {
                if (entry.State == EntityState.Deleted)
                {
                    entry.State = EntityState.Modified;
                    entry.Entity.IsDeleted = true;
                    entry.Entity.DeletedAt = DateTime.UtcNow;
                }
            }

            // PERF-06: Chuẩn hóa StudentCode chữ hoa lúc lưu DB để truy vấn tận dụng trực tiếp B-tree index chuẩn
            foreach (var studentEntry in ChangeTracker.Entries<Student>())
            {
                if ((studentEntry.State == EntityState.Added || studentEntry.State == EntityState.Modified) &&
                    !string.IsNullOrWhiteSpace(studentEntry.Entity.StudentCode))
                {
                    studentEntry.Entity.StudentCode = studentEntry.Entity.StudentCode.Trim().ToUpperInvariant();
                }
            }
        }
    }
}