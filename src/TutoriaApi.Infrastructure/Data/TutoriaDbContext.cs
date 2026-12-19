using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Tenancy;
using FileEntity = TutoriaApi.Core.Entities.File;

namespace TutoriaApi.Infrastructure.Data;

public class TutoriaDbContext : DbContext
{
    private readonly ITenantContext? _tenant;

    public TutoriaDbContext(DbContextOptions<TutoriaDbContext> options) : base(options)
    {
    }

    /// <summary>
    /// The constructor dependency injection uses: with a tenant context, entities that implement
    /// <see cref="ITenantScoped"/> are filtered and guarded by institution.
    /// </summary>
    public TutoriaDbContext(DbContextOptions<TutoriaDbContext> options, ITenantContext tenantContext) : base(options)
    {
        _tenant = tenantContext;
    }

    /// <summary>
    /// For derived contexts (tests). The options are not typed to this class, so DI never picks it.
    /// </summary>
    protected TutoriaDbContext(DbContextOptions options, ITenantContext? tenantContext) : base(options)
    {
        _tenant = tenantContext;
    }

    /// <summary>Institution the tenant query filter compares against (read by the filter at query time).</summary>
    public int? CurrentTenantId => _tenant?.UniversityId;

    /// <summary>
    /// True when tenant filtering is off: inside an elevated scope, or when the context was built
    /// without a tenant context (design-time tools and tests of unrelated code).
    /// </summary>
    public bool TenantFilterBypassed => _tenant == null || _tenant.IsElevated;

    private void EnforceTenantOnSave()
    {
        if (_tenant != null) TenantWriteGuard.Enforce(ChangeTracker, _tenant);
    }

    /// <summary>Adds the institution filter to every entity type that implements <see cref="ITenantScoped"/>.</summary>
    private void ApplyTenantFilters(ModelBuilder modelBuilder)
    {
        var apply = typeof(TutoriaDbContext).GetMethod(nameof(ApplyTenantFilter),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        foreach (var entityType in modelBuilder.Model.GetEntityTypes().ToList())
        {
            if (entityType.BaseType == null && typeof(ITenantScoped).IsAssignableFrom(entityType.ClrType))
                apply.MakeGenericMethod(entityType.ClrType).Invoke(this, new object[] { modelBuilder });
        }
    }

    private void ApplyTenantFilter<TEntity>(ModelBuilder modelBuilder) where TEntity : class, ITenantScoped
    {
        // References to this context are re-read on every query, so one cached model serves every tenant.
        modelBuilder.Entity<TEntity>().HasQueryFilter(e => TenantFilterBypassed || e.UniversityId == CurrentTenantId);
    }

    /// <summary>
    /// Automatically updates CreatedAt and UpdatedAt for entities implementing IAuditable.
    /// Tables with database triggers handle UpdatedAt server-side via PL/pgSQL BEFORE UPDATE triggers.
    /// </summary>
    public override int SaveChanges()
    {
        EnforceTenantOnSave();
        UpdateAuditFields();
        return base.SaveChanges();
    }

    /// <summary>
    /// Automatically updates CreatedAt and UpdatedAt for entities implementing IAuditable.
    /// Tables with database triggers handle UpdatedAt server-side via PL/pgSQL BEFORE UPDATE triggers.
    /// </summary>
    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnforceTenantOnSave();
        UpdateAuditFields();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void UpdateAuditFields()
    {
        var entries = ChangeTracker.Entries<IAuditable>();

        foreach (var entry in entries)
        {
            var now = DateTime.UtcNow;

            switch (entry.State)
            {
                case EntityState.Added:
                    // Only set CreatedAt if not already set (for test scenarios)
                    if (entry.Entity.CreatedAt == null || entry.Entity.CreatedAt == DateTime.MinValue)
                    {
                        entry.Entity.CreatedAt = now;
                    }
                    // Only set UpdatedAt if not already set (for test scenarios)
                    if (entry.Entity.UpdatedAt == null || entry.Entity.UpdatedAt == DateTime.MinValue)
                    {
                        entry.Entity.UpdatedAt = now;
                    }
                    break;

                case EntityState.Modified:
                    entry.Entity.UpdatedAt = now;
                    // Prevent CreatedAt from being modified
                    entry.Property(e => e.CreatedAt).IsModified = false;
                    break;
            }
        }
    }

    public DbSet<University> Universities { get; set; }
    public DbSet<UniversityPersonalization> UniversityPersonalizations { get; set; }
    public DbSet<Course> Courses { get; set; }
    public DbSet<Module> Modules { get; set; }
    public DbSet<Major> Majors { get; set; }
    public DbSet<CourseMajor> CourseMajors { get; set; }
    public DbSet<AIModel> AIModels { get; set; }
    // Legacy tables removed - using unified Users table instead
    // public DbSet<Professor> Professors { get; set; }
    // public DbSet<Student> Students { get; set; }
    // public DbSet<SuperAdmin> SuperAdmins { get; set; }
    public DbSet<User> Users { get; set; }
    public DbSet<FileEntity> Files { get; set; }
    public DbSet<ModuleAccessToken> ModuleAccessTokens { get; set; }
    public DbSet<ProfessorCourse> ProfessorCourses { get; set; }
    public DbSet<StudentCourse> StudentCourses { get; set; }
    public DbSet<ApiClient> ApiClients { get; set; }
    public DbSet<ProfessorAgent> ProfessorAgents { get; set; }
    public DbSet<ProfessorAgentToken> ProfessorAgentTokens { get; set; }
    public DbSet<AuditLog> AuditLogs { get; set; }
    public DbSet<ProviderKey> ProviderKeys { get; set; }
    public DbSet<CourseTypeModel> CourseTypeModels { get; set; }
    public DbSet<UniversityCourseTypeModel> UniversityCourseTypeModels { get; set; }
    public DbSet<Plan> Plans { get; set; }
    public DbSet<Subscription> Subscriptions { get; set; }
    public DbSet<QuizUploadJob> QuizUploadJobs { get; set; }
    public DbSet<CalendarImportJob> CalendarImportJobs { get; set; }
    public DbSet<StudentImportJob> StudentImportJobs { get; set; }
    public DbSet<Permission> Permissions { get; set; }
    public DbSet<RolePermission> RolePermissions { get; set; }
    public DbSet<UserPermission> UserPermissions { get; set; }
    public DbSet<Consent> Consents { get; set; }
    public DbSet<UserUniversity> UserUniversities { get; set; }
    public DbSet<UserInvitation> UserInvitations { get; set; }
    public DbSet<AnalyticsDailySummary> AnalyticsDailySummaries { get; set; }
    public DbSet<TopicClassification> TopicClassifications { get; set; }
    public DbSet<QuizAnalytic> QuizAnalytics { get; set; }
    public DbSet<Assignment> Assignments { get; set; }
    public DbSet<AssignmentContextFile> AssignmentContextFiles { get; set; }
    public DbSet<AssignmentSubmission> AssignmentSubmissions { get; set; }
    public DbSet<GradingJob> GradingJobs { get; set; }
    public DbSet<GradingAnswerFingerprint> GradingAnswerFingerprints { get; set; }
    public DbSet<GradingExtraAllowance> GradingExtraAllowances { get; set; }
    public DbSet<UniversityContract> UniversityContracts { get; set; }
    public DbSet<ContractTopUp> ContractTopUps { get; set; }
    public DbSet<PricingSimulation> PricingSimulations { get; set; }
    public DbSet<StudentMonthlyChatUsage> StudentMonthlyChatUsages { get; set; }
    public DbSet<CorrectionLedger> CorrectionLedgers { get; set; }
    public DbSet<CorrectionAnalysis> CorrectionAnalyses { get; set; }
    public DbSet<UsageAlertNotification> UsageAlertNotifications { get; set; }
    public DbSet<Exam> Exams { get; set; }
    public DbSet<ExamQuestion> ExamQuestions { get; set; }
    public DbSet<StudentExamPin> StudentExamPins { get; set; }
    public DbSet<ExamAttempt> ExamAttempts { get; set; }
    public DbSet<ExamAnswer> ExamAnswers { get; set; }
    public DbSet<ExamGradeAppeal> ExamGradeAppeals { get; set; }
    public DbSet<ExamGradeDelivery> ExamGradeDeliveries { get; set; }
    public DbSet<ExamIntegrityEvent> ExamIntegrityEvents { get; set; }
    public DbSet<CourseEvent> CourseEvents { get; set; }
    public DbSet<CourseEventReminderLog> CourseEventReminderLogs { get; set; }
    public DbSet<CourseLifecycleNotification> CourseLifecycleNotifications { get; set; }
    public DbSet<DailyAISummary> DailyAISummaries { get; set; }
    public DbSet<StudyPlan> StudyPlans { get; set; }
    public DbSet<Flashcard> Flashcards { get; set; }
    public DbSet<StudentActivity> StudentActivities { get; set; }
    public DbSet<StudentProgress> StudentProgress { get; set; }
    public DbSet<StudentBadge> StudentBadges { get; set; }
    public DbSet<StudentGoal> StudentGoals { get; set; }
    public DbSet<FlashcardReview> FlashcardReviews { get; set; }
    public DbSet<EnemQuestion> EnemQuestions { get; set; }
    public DbSet<Semester> Semesters { get; set; }

    // TutorIA Estudantes (B2C student app)
    public DbSet<StudentProfile> StudentProfiles { get; set; }
    public DbSet<StudentSubscription> StudentSubscriptions { get; set; }
    public DbSet<StudentBillingEvent> StudentBillingEvents { get; set; }
    public DbSet<StudentAgent> StudentAgents { get; set; }
    public DbSet<FlashcardDeck> FlashcardDecks { get; set; }
    public DbSet<EssayReview> EssayReviews { get; set; }
    public DbSet<DeviceToken> DeviceTokens { get; set; }
    public DbSet<StudentDailyUsage> StudentDailyUsage { get; set; }

    // Per-institution keys for the external API (Moodle grading assistant plugin)
    public DbSet<UniversityApiKey> UniversityApiKeys { get; set; }

    // LTI 1.3 (Tutoria acting as an LTI Advantage tool)
    public DbSet<LtiRegistration> LtiRegistrations { get; set; }
    public DbSet<LtiDeployment> LtiDeployments { get; set; }
    public DbSet<LtiToolKey> LtiToolKeys { get; set; }
    public DbSet<LtiNonce> LtiNonces { get; set; }
    public DbSet<LtiContextMapping> LtiContextMappings { get; set; }

    // Staff MFA (TOTP)
    public DbSet<UserMfa> UserMfas { get; set; }
    public DbSet<UserMfaBackupCode> UserMfaBackupCodes { get; set; }
    public DbSet<MfaLoginChallenge> MfaLoginChallenges { get; set; }

    // "Entrar como" (impersonation) sessions
    public DbSet<ImpersonationSession> ImpersonationSessions { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // University configuration
        modelBuilder.Entity<University>(entity =>
        {
            entity.ToTable("Universities");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Name).HasColumnName("Name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.Code).HasColumnName("Code").HasMaxLength(50).IsRequired();
            entity.Property(e => e.Description).HasColumnName("Description");
            entity.Property(e => e.Address).HasColumnName("Address").HasMaxLength(500);
            entity.Property(e => e.TaxId).HasColumnName("TaxId").HasMaxLength(20);
            entity.Property(e => e.ContactEmail).HasColumnName("ContactEmail").HasMaxLength(255);
            entity.Property(e => e.ContactPhone).HasColumnName("ContactPhone").HasMaxLength(50);
            entity.Property(e => e.ContactPerson).HasColumnName("ContactPerson").HasMaxLength(200);
            entity.Property(e => e.Website).HasColumnName("Website").HasMaxLength(255);
            entity.Property(e => e.StripeCustomerId).HasColumnName("StripeCustomerId").HasMaxLength(255);
            entity.Property(e => e.IsEnterprise).HasColumnName("IsEnterprise");
            entity.Property(e => e.HasAssignments).HasColumnName("HasAssignments");
            entity.Property(e => e.HasAIQuizzes).HasColumnName("HasAIQuizzes");
            entity.Property(e => e.HasTutorChat).HasColumnName("HasTutorChat").HasDefaultValue(true);
            entity.Property(e => e.DailyChatMessageLimit).HasColumnName("DailyChatMessageLimit").HasDefaultValue(75);
            entity.HasCheckConstraint("CK_Universities_DailyChatMessageLimit",
                "\"DailyChatMessageLimit\" BETWEEN 1 AND 1000");
            entity.Property(e => e.HasExams).HasColumnName("HasExams").HasDefaultValue(false);
            entity.Property(e => e.GradingDailyReanalysisLimit).HasColumnName("GradingDailyReanalysisLimit").HasDefaultValue(3);
            entity.Property(e => e.GradingTotalReanalysisLimit).HasColumnName("GradingTotalReanalysisLimit").HasDefaultValue(10);
            entity.HasCheckConstraint("CK_Universities_GradingReanalysisLimits",
                "\"GradingDailyReanalysisLimit\" >= 1 AND \"GradingTotalReanalysisLimit\" >= 1");
            entity.Property(e => e.CreatedByUserId).HasColumnName("CreatedByUserId");
            entity.Property(e => e.MaxCourses).HasColumnName("MaxCourses");
            entity.Property(e => e.MaxModules).HasColumnName("MaxModules");
            entity.Property(e => e.MaxStudents).HasColumnName("MaxStudents");
            entity.Property(e => e.AllowedOrigins).HasColumnName("AllowedOrigins");
            entity.Property(e => e.IsConsumer).HasColumnName("IsConsumer").HasDefaultValue(false);
            entity.Property(e => e.InstitutionType).HasColumnName("InstitutionType").HasMaxLength(20)
                .IsRequired().HasDefaultValue("university");
            entity.Property(e => e.GradingMode).HasColumnName("GradingMode").HasMaxLength(20)
                .IsRequired().HasDefaultValue("feedback");
            entity.Property(e => e.GradingModeChangedAt).HasColumnName("GradingModeChangedAt");
            entity.Property(e => e.GradingModeChangedByUserId).HasColumnName("GradingModeChangedByUserId");
            entity.Property(e => e.GradingModeContractRef).HasColumnName("GradingModeContractRef").HasMaxLength(255);
            entity.Property(e => e.GradePushUrl).HasColumnName("GradePushUrl").HasMaxLength(500);
            entity.Property(e => e.GradePushEnabled).HasColumnName("GradePushEnabled").HasDefaultValue(false);
            entity.Property(e => e.GradePushSecretVersion).HasColumnName("GradePushSecretVersion").HasDefaultValue(0);
            entity.Property(e => e.GradePushSecretHint).HasColumnName("GradePushSecretHint").HasMaxLength(8);
            // CNE/CP 1/2026: an AI-suggested grade at a MEC institution is high risk and needs the
            // institution's safeguards attestation. The database refuses score mode on a non-corporate
            // institution without one.
            entity.HasCheckConstraint("CK_Universities_InstitutionType",
                "\"InstitutionType\" IN ('university', 'corporate')");
            entity.HasCheckConstraint("CK_Universities_GradingMode",
                "\"GradingMode\" = 'feedback' OR (\"GradingMode\" = 'score' AND (\"InstitutionType\" = 'corporate' OR \"ScoreAttestedAt\" IS NOT NULL))");
            entity.Property(e => e.ScoreAttestationJson).HasColumnName("ScoreAttestationJson");
            entity.Property(e => e.ScoreAttestedAt).HasColumnName("ScoreAttestedAt");
            entity.Property(e => e.ScoreAttestedByUserId).HasColumnName("ScoreAttestedByUserId");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.Name).IsUnique();
            entity.HasIndex(e => e.Code).IsUnique();
        });

        // Course configuration
        modelBuilder.Entity<Course>(entity =>
        {
            entity.ToTable("Courses");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Name).HasColumnName("Name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.Code).HasColumnName("Code").HasMaxLength(50).IsRequired();
            entity.Property(e => e.Description).HasColumnName("Description");
            entity.Property(e => e.UniversityId).HasColumnName("UniversityId");
            entity.Property(e => e.ExternalCourseId).HasColumnName("ExternalCourseId");
            entity.Property(e => e.TitleTracks).HasColumnName("TitleTracks").HasMaxLength(200);
            entity.Property(e => e.EnableEnem).HasColumnName("EnableEnem").HasDefaultValue(false);
            entity.Property(e => e.EnemArea).HasColumnName("EnemArea").HasMaxLength(20);
            entity.Property(e => e.DurationMonths).HasColumnName("DurationMonths");
            entity.Property(e => e.DurationSetAt).HasColumnName("DurationSetAt");
            entity.Property(e => e.LifecycleStartedAt).HasColumnName("LifecycleStartedAt");
            entity.Property(e => e.AutoRemovalExtensionDays).HasColumnName("AutoRemovalExtensionDays").HasDefaultValue(0);
            entity.Property(e => e.AutoRemovalPaused).HasColumnName("AutoRemovalPaused").HasDefaultValue(false);
            entity.Property(e => e.StudentsRemovedAt).HasColumnName("StudentsRemovedAt");
            entity.Property(e => e.DeactivatedAt).HasColumnName("DeactivatedAt");
            entity.Property(e => e.DeletedAt).HasColumnName("DeletedAt");
            entity.Property(e => e.AssistantInstructions).HasColumnName("AssistantInstructions");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            // Looked up by external (LMS) course id + university from the external grading API.
            entity.HasIndex(e => new { e.UniversityId, e.ExternalCourseId });

            entity.HasOne(e => e.University)
                .WithMany(u => u.Courses)
                .HasForeignKey(e => e.UniversityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Module configuration
        modelBuilder.Entity<Module>(entity =>
        {
            entity.ToTable("Modules");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Name).HasColumnName("Name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.Code).HasColumnName("Code").HasMaxLength(50).IsRequired();
            entity.Property(e => e.Description).HasColumnName("Description");
            entity.Property(e => e.SystemPrompt).HasColumnName("SystemPrompt").IsRequired();
            entity.Property(e => e.Semester).HasColumnName("Semester");
            entity.Property(e => e.Year).HasColumnName("Year");
            entity.Property(e => e.CourseId).HasColumnName("CourseId");
            entity.Property(e => e.OpenAIAssistantId).HasColumnName("OpenAIAssistantId").HasMaxLength(255);
            entity.Property(e => e.OpenAIVectorStoreId).HasColumnName("OpenAIVectorStoreId").HasMaxLength(255);
            entity.Property(e => e.LastPromptImprovedAt).HasColumnName("LastPromptImprovedAt");
            entity.Property(e => e.PromptImprovementCount).HasColumnName("PromptImprovementCount").HasDefaultValue(0);
            entity.Property(e => e.TutorLanguage).HasColumnName("TutorLanguage").HasMaxLength(10).HasDefaultValue("pt-br");
            entity.Property(e => e.AIModelId).HasColumnName("AIModelId");
            entity.Property(e => e.CourseType)
                .HasColumnName("CourseType")
                .HasMaxLength(50)
                .HasConversion<string>(); // Store enum as string (e.g., "MathLogic", "Programming", "TheoryText")
            entity.Property(e => e.Position).HasColumnName("Position").HasDefaultValue(0);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            // The course outline reads modules by course in position order.
            entity.HasIndex(e => new { e.CourseId, e.Position });

            entity.HasOne(e => e.Course)
                .WithMany(c => c.Modules)
                .HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.AIModel)
                .WithMany(a => a.Modules)
                .HasForeignKey(e => e.AIModelId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasCheckConstraint("CK_Modules_Semester", "\"Semester\" BETWEEN 1 AND 8");
            entity.HasCheckConstraint("CK_Modules_Year", "\"Year\" BETWEEN 2020 AND 2050");
        });

        // Legacy entity configurations removed - using unified Users table instead
        // Professors, Students, SuperAdmins tables are deprecated

        // User configuration (Unified table for all user types: professor, student, super_admin)
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("Users");
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).HasColumnName("UserId");
            entity.Property(e => e.Username).HasColumnName("Username").HasMaxLength(100).IsRequired();
            entity.Property(e => e.Email).HasColumnName("Email").HasMaxLength(255).IsRequired();
            entity.Property(e => e.FirstName).HasColumnName("FirstName").HasMaxLength(100).IsRequired();
            entity.Property(e => e.LastName).HasColumnName("LastName").HasMaxLength(100).IsRequired();
            entity.Property(e => e.HashedPassword).HasColumnName("HashedPassword").HasMaxLength(255); // Nullable - students don't have passwords!
            entity.Property(e => e.UserType).HasColumnName("UserType").HasMaxLength(20).IsRequired();
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.UniversityId).HasColumnName("UniversityId");
            entity.Property(e => e.IsAdmin).HasColumnName("IsAdmin");
            entity.Property(e => e.GovernmentId).HasColumnName("GovernmentId").HasMaxLength(50);
            entity.Property(e => e.ExternalId).HasColumnName("ExternalId").HasMaxLength(100);
            entity.Property(e => e.Birthdate).HasColumnName("Birthdate");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");
            entity.Property(e => e.LastLoginAt).HasColumnName("LastLoginAt");
            entity.Property(e => e.PasswordResetToken).HasColumnName("PasswordResetToken").HasMaxLength(255);
            entity.Property(e => e.PasswordResetExpires).HasColumnName("PasswordResetExpires");
            entity.Property(e => e.ThemePreference).HasColumnName("ThemePreference").HasMaxLength(20).HasDefaultValue("system");
            entity.Property(e => e.LanguagePreference).HasColumnName("LanguagePreference").HasMaxLength(10).HasDefaultValue("pt-br");

            entity.HasIndex(e => e.Username).IsUnique();
            entity.HasIndex(e => e.Email).IsUnique();
            entity.HasIndex(e => e.UserType);
            entity.HasIndex(e => e.IsActive);
            entity.HasIndex(e => e.PasswordResetToken);

            entity.HasOne(e => e.University)
                .WithMany()
                .HasForeignKey(e => e.UniversityId)
                .OnDelete(DeleteBehavior.SetNull);
            // Updated to include all valid user types: super_admin, manager, tutor, platform_coordinator, professor, student
            entity.HasCheckConstraint("CK_Users_UserType", "\"UserType\" IN ('super_admin', 'manager', 'tutor', 'platform_coordinator', 'professor', 'student')");
        });

        // File configuration
        modelBuilder.Entity<FileEntity>(entity =>
        {
            entity.ToTable("Files");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Name).HasColumnName("Name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.FileType).HasColumnName("FileType").HasMaxLength(50).IsRequired();
            entity.Property(e => e.FileName).HasColumnName("FileName").HasMaxLength(255);
            entity.Property(e => e.BlobUrl).HasColumnName("BlobUrl").HasMaxLength(1000);
            entity.Property(e => e.BlobContainer).HasColumnName("BlobContainer").HasMaxLength(100);
            entity.Property(e => e.BlobPath).HasColumnName("BlobPath").HasMaxLength(500);
            entity.Property(e => e.FileSize).HasColumnName("FileSize");
            entity.Property(e => e.ContentType).HasColumnName("ContentType").HasMaxLength(100);
            entity.Property(e => e.ModuleId).HasColumnName("ModuleId").IsRequired(false);
            entity.Property(e => e.ProfessorAgentId).HasColumnName("ProfessorAgentId").IsRequired(false);
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.OpenAIFileId).HasColumnName("OpenAIFileId").HasMaxLength(255);
            entity.Property(e => e.AnthropicFileId).HasColumnName("AnthropicFileId").HasMaxLength(255);
            // Video/Transcription columns
            entity.Property(e => e.SourceType).HasColumnName("SourceType").HasMaxLength(50);
            entity.Property(e => e.SourceUrl).HasColumnName("SourceUrl").HasMaxLength(1000);
            entity.Property(e => e.TranscriptionStatus).HasColumnName("TranscriptionStatus").HasMaxLength(50);
            entity.Property(e => e.TranscriptText).HasColumnName("TranscriptText");
            entity.Property(e => e.TranscriptLanguage).HasColumnName("TranscriptLanguage").HasMaxLength(10);
            entity.Property(e => e.TranscriptJobId).HasColumnName("TranscriptJobId").HasMaxLength(255);
            entity.Property(e => e.VideoDurationSeconds).HasColumnName("VideoDurationSeconds");
            entity.Property(e => e.TranscriptedAt).HasColumnName("TranscriptedAt");
            entity.Property(e => e.TranscriptWordCount).HasColumnName("TranscriptWordCount");
            entity.Property(e => e.TranscriptionCostUSD).HasColumnName("TranscriptionCostUSD").HasColumnType("numeric(10, 4)");
            // File processing status
            entity.Property(e => e.ProcessingStatus).HasColumnName("ProcessingStatus").HasMaxLength(50).HasDefaultValue("pending");
            // Document text extraction (internal)
            entity.Property(e => e.ExtractedText).HasColumnName("ExtractedText");
            entity.Property(e => e.ExtractedAt).HasColumnName("ExtractedAt");
            entity.Property(e => e.ExtractedWordCount).HasColumnName("ExtractedWordCount");
            entity.Property(e => e.SummarizedText).HasColumnName("SummarizedText");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasOne(e => e.Module)
                .WithMany(m => m.Files)
                .HasForeignKey(e => e.ModuleId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.ProfessorAgent)
                .WithMany(a => a.Files)
                .HasForeignKey(e => e.ProfessorAgentId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ModuleAccessToken configuration
        modelBuilder.Entity<ModuleAccessToken>(entity =>
        {
            entity.ToTable("ModuleAccessTokens");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Token).HasColumnName("Token").HasMaxLength(64).IsRequired();
            entity.Property(e => e.Name).HasColumnName("Name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.Description).HasColumnName("Description");
            entity.Property(e => e.ModuleId).HasColumnName("ModuleId");
            entity.Property(e => e.CreatedByProfessorId).HasColumnName("CreatedByProfessorId");
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.ExpiresAt).HasColumnName("ExpiresAt");
            entity.Property(e => e.AllowChat).HasColumnName("AllowChat").HasDefaultValue(true);
            entity.Property(e => e.AllowFileAccess).HasColumnName("AllowFileAccess").HasDefaultValue(true);
            entity.Property(e => e.UsageCount).HasColumnName("UsageCount").HasDefaultValue(0);
            entity.Property(e => e.LastUsedAt).HasColumnName("LastUsedAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.Token).IsUnique();

            entity.HasOne(e => e.Module)
                .WithMany(m => m.ModuleAccessTokens)
                .HasForeignKey(e => e.ModuleId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.CreatedBy)
                .WithMany()
                .HasForeignKey(e => e.CreatedByProfessorId)
                .HasPrincipalKey(u => u.UserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // ProfessorCourse configuration (many-to-many)
        // RAW configuration - no relationships, just table mapping
        modelBuilder.Entity<ProfessorCourse>(entity =>
        {
            entity.ToTable("ProfessorCourses");
            entity.HasKey(pc => new { pc.ProfessorId, pc.CourseId });
            entity.Property(pc => pc.ProfessorId).HasColumnName("ProfessorId");
            entity.Property(pc => pc.CourseId).HasColumnName("CourseId");
        });

        // StudentCourse configuration (many-to-many)
        // RAW configuration - no relationships, just table mapping
        modelBuilder.Entity<StudentCourse>(entity =>
        {
            entity.ToTable("StudentCourses");
            entity.HasKey(sc => new { sc.StudentId, sc.CourseId });
            entity.Property(sc => sc.StudentId).HasColumnName("StudentId");
            entity.Property(sc => sc.CourseId).HasColumnName("CourseId");
            entity.Property(sc => sc.CreatedAt).HasColumnName("CreatedAt");
        });

        // UserUniversity configuration (many-to-many for multi-tenancy)
        // RAW configuration - no relationships, just table mapping
        modelBuilder.Entity<UserUniversity>(entity =>
        {
            entity.ToTable("UserUniversities");
            entity.HasKey(uu => new { uu.UserId, uu.UniversityId });
            entity.Property(uu => uu.UserId).HasColumnName("UserId");
            entity.Property(uu => uu.UniversityId).HasColumnName("UniversityId");
            entity.Property(uu => uu.JoinedAt).HasColumnName("JoinedAt");
            entity.Property(uu => uu.ExternalId).HasColumnName("ExternalId").HasMaxLength(100);
            entity.HasIndex(uu => new { uu.UniversityId, uu.ExternalId });
        });

        // UserInvitation configuration
        modelBuilder.Entity<UserInvitation>(entity =>
        {
            entity.ToTable("UserInvitations");
            entity.HasKey(ui => ui.Id);
            entity.Property(ui => ui.Id).HasColumnName("Id");
            entity.Property(ui => ui.Token).HasColumnName("Token").HasMaxLength(255).IsRequired();
            entity.Property(ui => ui.Email).HasColumnName("Email").HasMaxLength(255).IsRequired();
            entity.Property(ui => ui.UserType).HasColumnName("UserType").HasMaxLength(20).IsRequired();
            entity.Property(ui => ui.UniversityId).HasColumnName("UniversityId");
            entity.Property(ui => ui.IsAdmin).HasColumnName("IsAdmin");
            entity.Property(ui => ui.LanguagePreference).HasColumnName("LanguagePreference").HasMaxLength(10);
            entity.Property(ui => ui.InvitedByUserId).HasColumnName("InvitedByUserId");
            entity.Property(ui => ui.Status).HasColumnName("Status").HasMaxLength(20).IsRequired();
            entity.Property(ui => ui.ExpiresAt).HasColumnName("ExpiresAt");
            entity.Property(ui => ui.AcceptedAt).HasColumnName("AcceptedAt");
            entity.Property(ui => ui.CreatedUserId).HasColumnName("CreatedUserId");
            entity.Property(ui => ui.CreatedAt).HasColumnName("CreatedAt");
        });

        // ApiClient configuration
        modelBuilder.Entity<ApiClient>(entity =>
        {
            entity.ToTable("ApiClients");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.ClientId).HasColumnName("ClientId").HasMaxLength(100).IsRequired();
            entity.Property(e => e.HashedSecret).HasColumnName("HashedSecret").HasMaxLength(255).IsRequired();
            entity.Property(e => e.Name).HasColumnName("Name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.Description).HasColumnName("Description");
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.Scopes).HasColumnName("Scopes").IsRequired();
            entity.Property(e => e.LastUsedAt).HasColumnName("LastUsedAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.ClientId).IsUnique();
        });

        // AIModel configuration
        modelBuilder.Entity<AIModel>(entity =>
        {
            entity.ToTable("AIModels");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.ModelName).HasColumnName("ModelName").HasMaxLength(100).IsRequired();
            entity.Property(e => e.DisplayName).HasColumnName("DisplayName").HasMaxLength(100).IsRequired();
            entity.Property(e => e.Provider).HasColumnName("Provider").HasMaxLength(50).IsRequired();
            entity.Property(e => e.MaxTokens).HasColumnName("MaxTokens");
            entity.Property(e => e.SupportsVision).HasColumnName("SupportsVision").HasDefaultValue(false);
            entity.Property(e => e.SupportsFunctionCalling).HasColumnName("SupportsFunctionCalling").HasDefaultValue(false);
            entity.Property(e => e.InputCostPer1M).HasColumnName("InputCostPer1M").HasColumnType("numeric(10,4)");
            entity.Property(e => e.OutputCostPer1M).HasColumnName("OutputCostPer1M").HasColumnType("numeric(10,4)");
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.IsDeprecated).HasColumnName("IsDeprecated").HasDefaultValue(false);
            entity.Property(e => e.DeprecationDate).HasColumnName("DeprecationDate");
            entity.Property(e => e.UseForFileExtraction).HasColumnName("UseForFileExtraction").HasDefaultValue(false);
            entity.Property(e => e.UseForFormatting).HasColumnName("UseForFormatting").HasDefaultValue(false);
            entity.Property(e => e.UseForTopicClassification).HasColumnName("UseForTopicClassification").HasDefaultValue(false);
            entity.Property(e => e.Description).HasColumnName("Description").HasMaxLength(500);
            entity.Property(e => e.RecommendedFor).HasColumnName("RecommendedFor").HasMaxLength(200);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.ModelName).IsUnique();
            entity.HasCheckConstraint("CK_AIModels_Provider", "\"Provider\" IN ('openai', 'anthropic', 'bedrock', 'deepseek', 'gemini', 'xai')");
        });

        // ProfessorAgent configuration
        modelBuilder.Entity<ProfessorAgent>(entity =>
        {
            entity.ToTable("ProfessorAgents");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.ProfessorId).HasColumnName("ProfessorId");
            entity.Property(e => e.UniversityId).HasColumnName("UniversityId");
            entity.Property(e => e.Name).HasColumnName("Name").HasMaxLength(200).IsRequired();
            entity.Property(e => e.Description).HasColumnName("Description").HasMaxLength(500);
            entity.Property(e => e.SystemPrompt).HasColumnName("SystemPrompt");
            entity.Property(e => e.OpenAIAssistantId).HasColumnName("OpenAIAssistantId").HasMaxLength(200);
            entity.Property(e => e.OpenAIVectorStoreId).HasColumnName("OpenAIVectorStoreId").HasMaxLength(200);
            entity.Property(e => e.TutorLanguage).HasColumnName("TutorLanguage").HasMaxLength(10).HasDefaultValue("pt-br");
            entity.Property(e => e.AIModelId).HasColumnName("AIModelId");
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasOne(e => e.Professor)
                .WithMany()
                .HasForeignKey(e => e.ProfessorId)
                .HasPrincipalKey(u => u.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.University)
                .WithMany()
                .HasForeignKey(e => e.UniversityId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(e => e.AIModel)
                .WithMany()
                .HasForeignKey(e => e.AIModelId)
                .OnDelete(DeleteBehavior.SetNull);

            // Add indexes for performance (prevent table scans)
            entity.HasIndex(e => e.ProfessorId);
            entity.HasIndex(e => e.UniversityId);
            entity.HasIndex(e => new { e.ProfessorId, e.IsActive }); // Composite for active agents by professor
        });

        // ProfessorAgentToken configuration
        modelBuilder.Entity<ProfessorAgentToken>(entity =>
        {
            entity.ToTable("ProfessorAgentTokens");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Token).HasColumnName("Token").HasMaxLength(64).IsRequired();
            entity.Property(e => e.ProfessorAgentId).HasColumnName("ProfessorAgentId");
            entity.Property(e => e.ProfessorId).HasColumnName("ProfessorId");
            entity.Property(e => e.Name).HasColumnName("Name").HasMaxLength(200).IsRequired();
            entity.Property(e => e.Description).HasColumnName("Description").HasMaxLength(500);
            entity.Property(e => e.AllowChat).HasColumnName("AllowChat").HasDefaultValue(true);
            entity.Property(e => e.ExpiresAt).HasColumnName("ExpiresAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.Token).IsUnique();

            // Add indexes for performance (prevent table scans)
            entity.HasIndex(e => e.ProfessorId);
            entity.HasIndex(e => e.ProfessorAgentId);
            entity.HasIndex(e => new { e.ProfessorAgentId, e.ExpiresAt }); // Composite for expiration checks

            entity.HasOne(e => e.ProfessorAgent)
                .WithMany(pa => pa.ProfessorAgentTokens)
                .HasForeignKey(e => e.ProfessorAgentId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Professor)
                .WithMany()
                .HasForeignKey(e => e.ProfessorId)
                .HasPrincipalKey(u => u.UserId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // ProviderKey configuration
        modelBuilder.Entity<ProviderKey>(entity =>
        {
            entity.ToTable("ProviderKeys");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Provider).HasColumnName("Provider").HasMaxLength(50).IsRequired();
            entity.Property(e => e.KeyName).HasColumnName("KeyName").HasMaxLength(100).IsRequired();
            entity.Property(e => e.EncryptedApiKey).HasColumnName("EncryptedApiKey").IsRequired();
            entity.Property(e => e.Region).HasColumnName("Region").HasMaxLength(50);
            entity.Property(e => e.Priority).HasColumnName("Priority").HasDefaultValue(0);
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.LastUsedAt).HasColumnName("LastUsedAt");
            entity.Property(e => e.FailureCount).HasColumnName("FailureCount").HasDefaultValue(0);
            entity.Property(e => e.LastFailureAt).HasColumnName("LastFailureAt");
            entity.Property(e => e.CooldownUntil).HasColumnName("CooldownUntil");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.KeyName).IsUnique();
            entity.HasIndex(e => e.Provider);
            entity.HasIndex(e => new { e.Provider, e.IsActive });
        });

        // CourseTypeModel configuration
        modelBuilder.Entity<CourseTypeModel>(entity =>
        {
            entity.ToTable("CourseTypeModels");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.CourseType).HasColumnName("CourseType").HasMaxLength(50).IsRequired();
            entity.Property(e => e.AIModelId).HasColumnName("AIModelId");
            entity.Property(e => e.Priority).HasColumnName("Priority").HasDefaultValue(0);
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.CourseType);
            entity.HasIndex(e => new { e.CourseType, e.Priority });

            entity.HasOne(e => e.AIModel)
                .WithMany()
                .HasForeignKey(e => e.AIModelId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // UniversityCourseTypeModel configuration
        modelBuilder.Entity<UniversityCourseTypeModel>(entity =>
        {
            entity.ToTable("UniversityCourseTypeModels");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UniversityId).HasColumnName("UniversityId");
            entity.Property(e => e.CourseType).HasColumnName("CourseType").HasMaxLength(50).IsRequired();
            entity.Property(e => e.AIModelId).HasColumnName("AIModelId");
            entity.Property(e => e.Priority).HasColumnName("Priority").HasDefaultValue(0);
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => new { e.UniversityId, e.CourseType });

            entity.HasOne(e => e.University)
                .WithMany()
                .HasForeignKey(e => e.UniversityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.AIModel)
                .WithMany()
                .HasForeignKey(e => e.AIModelId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Plan configuration
        modelBuilder.Entity<Plan>(entity =>
        {
            entity.ToTable("Plans");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Name).HasColumnName("Name").HasMaxLength(100).IsRequired();
            entity.Property(e => e.Slug).HasColumnName("Slug").HasMaxLength(50).IsRequired();
            entity.Property(e => e.Description).HasColumnName("Description").HasMaxLength(500);
            entity.Property(e => e.MonthlyPriceBRL).HasColumnName("MonthlyPriceBRL").HasColumnType("numeric(10,2)");
            entity.Property(e => e.StripePriceId).HasColumnName("StripePriceId").HasMaxLength(255);
            entity.Property(e => e.MaxCourses).HasColumnName("MaxCourses");
            entity.Property(e => e.MaxModules).HasColumnName("MaxModules");
            entity.Property(e => e.MaxStudents).HasColumnName("MaxStudents");
            entity.Property(e => e.HasAIQuizzes).HasColumnName("HasAIQuizzes").HasDefaultValue(false);
            entity.Property(e => e.HasWhatsApp).HasColumnName("HasWhatsApp").HasDefaultValue(false);
            entity.Property(e => e.HasPrioritySupport).HasColumnName("HasPrioritySupport").HasDefaultValue(false);
            entity.Property(e => e.HasCustomModelConfig).HasColumnName("HasCustomModelConfig").HasDefaultValue(false);
            entity.Property(e => e.TrialDays).HasColumnName("TrialDays").HasDefaultValue(0);
            entity.Property(e => e.DisplayOrder).HasColumnName("DisplayOrder").HasDefaultValue(0);
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.IsCustom).HasColumnName("IsCustom").HasDefaultValue(false);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.Slug).IsUnique();
            entity.HasIndex(e => e.IsActive);
        });

        // Subscription configuration
        modelBuilder.Entity<Subscription>(entity =>
        {
            entity.ToTable("Subscriptions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UniversityId).HasColumnName("UniversityId");
            entity.Property(e => e.PlanId).HasColumnName("PlanId");
            entity.Property(e => e.Status).HasColumnName("Status").HasMaxLength(50).IsRequired();
            entity.Property(e => e.StripeSubscriptionId).HasColumnName("StripeSubscriptionId").HasMaxLength(255);
            entity.Property(e => e.StripeCustomerId).HasColumnName("StripeCustomerId").HasMaxLength(255);
            entity.Property(e => e.CurrentPeriodStart).HasColumnName("CurrentPeriodStart");
            entity.Property(e => e.CurrentPeriodEnd).HasColumnName("CurrentPeriodEnd");
            entity.Property(e => e.TrialEndsAt).HasColumnName("TrialEndsAt");
            entity.Property(e => e.CanceledAt).HasColumnName("CanceledAt");
            entity.Property(e => e.CustomStripePriceId).HasColumnName("CustomStripePriceId").HasMaxLength(255);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.UniversityId);
            entity.HasIndex(e => e.StripeSubscriptionId).IsUnique().HasFilter("\"StripeSubscriptionId\" IS NOT NULL");
            entity.HasIndex(e => e.Status);

            entity.HasOne(e => e.University)
                .WithMany()
                .HasForeignKey(e => e.UniversityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Plan)
                .WithMany(p => p.Subscriptions)
                .HasForeignKey(e => e.PlanId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // QuizUploadJob configuration
        modelBuilder.Entity<QuizUploadJob>(entity =>
        {
            entity.ToTable("QuizUploadJobs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.CourseId).HasColumnName("CourseId");
            entity.Property(e => e.FileId).HasColumnName("FileId");
            entity.Property(e => e.Status).HasColumnName("Status").HasMaxLength(50).IsRequired();
            entity.Property(e => e.ExtractedCount).HasColumnName("ExtractedCount").HasDefaultValue(0);
            entity.Property(e => e.ErrorMessage).HasColumnName("ErrorMessage");
            entity.Property(e => e.ProcessedAt).HasColumnName("ProcessedAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.CourseId);
            entity.HasIndex(e => e.Status);

            entity.HasOne(e => e.Course)
                .WithMany()
                .HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // CalendarImportJob configuration
        modelBuilder.Entity<CalendarImportJob>(entity =>
        {
            entity.ToTable("CalendarImportJobs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.CourseId).HasColumnName("CourseId");
            entity.Property(e => e.Status).HasColumnName("Status").HasMaxLength(50).IsRequired();
            entity.Property(e => e.ExtractedCount).HasColumnName("ExtractedCount").HasDefaultValue(0);
            entity.Property(e => e.ConfirmedCount).HasColumnName("ConfirmedCount").HasDefaultValue(0);
            entity.Property(e => e.ErrorMessage).HasColumnName("ErrorMessage");
            entity.Property(e => e.ProcessedAt).HasColumnName("ProcessedAt");
            entity.Property(e => e.ConfirmedAt).HasColumnName("ConfirmedAt");
            entity.Property(e => e.InputS3Key).HasColumnName("InputS3Key");
            entity.Property(e => e.OriginalFilename).HasColumnName("OriginalFilename");
            entity.Property(e => e.ExtractedEventsJson).HasColumnName("ExtractedEventsJson");
            entity.Property(e => e.CreatedByUserId).HasColumnName("CreatedByUserId");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.CourseId);
            entity.HasIndex(e => e.Status);

            entity.HasOne(e => e.Course)
                .WithMany()
                .HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // StudentImportJob configuration
        modelBuilder.Entity<StudentImportJob>(entity =>
        {
            entity.ToTable("StudentImportJobs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UniversityId).HasColumnName("UniversityId");
            entity.Property(e => e.CourseId).HasColumnName("CourseId");
            entity.Property(e => e.UploadedByUserId).HasColumnName("UploadedByUserId");
            entity.Property(e => e.FileName).HasColumnName("FileName").HasMaxLength(255).IsRequired();
            entity.Property(e => e.Status).HasColumnName("Status").HasMaxLength(50).IsRequired().HasDefaultValue("pending");
            entity.Property(e => e.TotalRows).HasColumnName("TotalRows").HasDefaultValue(0);
            entity.Property(e => e.CreatedCount).HasColumnName("CreatedCount").HasDefaultValue(0);
            entity.Property(e => e.EnrolledCount).HasColumnName("EnrolledCount").HasDefaultValue(0);
            entity.Property(e => e.SkippedCount).HasColumnName("SkippedCount").HasDefaultValue(0);
            entity.Property(e => e.ErrorCount).HasColumnName("ErrorCount").HasDefaultValue(0);
            entity.Property(e => e.ErrorDetails).HasColumnName("ErrorDetails");
            entity.Property(e => e.ProcessedAt).HasColumnName("ProcessedAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasCheckConstraint("CK_StudentImportJobs_Status",
                "\"Status\" IN ('pending', 'processing', 'completed', 'failed')");

            entity.HasIndex(e => e.CourseId);
            entity.HasIndex(e => e.UniversityId);
            entity.HasIndex(e => e.Status);

            entity.HasOne(e => e.University)
                .WithMany()
                .HasForeignKey(e => e.UniversityId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(e => e.Course)
                .WithMany()
                .HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.UploadedBy)
                .WithMany()
                .HasForeignKey(e => e.UploadedByUserId)
                .HasPrincipalKey(u => u.UserId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // AuditLog configuration
        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("AuditLogs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UserId).HasColumnName("UserId").IsRequired();
            entity.Property(e => e.Username).HasColumnName("Username").HasMaxLength(100).IsRequired();
            entity.Property(e => e.UniversityId).HasColumnName("UniversityId");
            entity.Property(e => e.Action).HasColumnName("Action").HasMaxLength(50).IsRequired();
            entity.Property(e => e.EntityType).HasColumnName("EntityType").HasMaxLength(100).IsRequired();
            entity.Property(e => e.EntityId).HasColumnName("EntityId").IsRequired();
            entity.Property(e => e.EntityName).HasColumnName("EntityName").HasMaxLength(255);
            entity.Property(e => e.Changes).HasColumnName("Changes");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            // Who really acted when the request ran under "Entrar como" (null otherwise).
            entity.Property(e => e.ImpersonatorUserId).HasColumnName("ImpersonatorUserId");

            // AuditLogs are immutable - ignore UpdatedAt inherited from BaseEntity
            entity.Ignore(e => e.UpdatedAt);

            // Configure relationships - use NoAction to prevent cascade issues
            // and ignore navigation properties to avoid FK constraint issues during inserts
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .HasPrincipalKey(u => u.UserId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(e => e.University)
                .WithMany()
                .HasForeignKey(e => e.UniversityId)
                .OnDelete(DeleteBehavior.NoAction);

            // Add indexes for performance
            entity.HasIndex(e => e.UserId);
            entity.HasIndex(e => e.UniversityId);
            entity.HasIndex(e => e.Action);
            entity.HasIndex(e => e.EntityType);
            entity.HasIndex(e => e.CreatedAt);
        });

        // Permission configuration
        modelBuilder.Entity<Permission>(entity =>
        {
            entity.ToTable("Permissions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Code).HasColumnName("Code").HasMaxLength(50).IsRequired();
            entity.Property(e => e.Resource).HasColumnName("Resource").HasMaxLength(30).IsRequired();
            entity.Property(e => e.Action).HasColumnName("Action").HasMaxLength(20).IsRequired();
            entity.Property(e => e.Scope).HasColumnName("Scope").HasMaxLength(20).HasDefaultValue("university");
            entity.Property(e => e.Category).HasColumnName("Category").HasMaxLength(50).IsRequired();
            entity.Property(e => e.Description).HasColumnName("Description").HasMaxLength(200);
            entity.Property(e => e.DisplayOrder).HasColumnName("DisplayOrder");

            entity.HasIndex(e => e.Code).IsUnique();
        });

        // RolePermission configuration
        modelBuilder.Entity<RolePermission>(entity =>
        {
            entity.ToTable("RolePermissions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Role).HasColumnName("Role").HasMaxLength(30).IsRequired();
            entity.Property(e => e.PermissionId).HasColumnName("PermissionId");

            entity.HasOne(e => e.Permission)
                .WithMany(p => p.RolePermissions)
                .HasForeignKey(e => e.PermissionId);

            entity.HasIndex(e => new { e.Role, e.PermissionId }).IsUnique();
        });

        // UserPermission configuration
        modelBuilder.Entity<UserPermission>(entity =>
        {
            entity.ToTable("UserPermissions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UserId).HasColumnName("UserId");
            entity.Property(e => e.PermissionId).HasColumnName("PermissionId");
            entity.Property(e => e.GrantedBy).HasColumnName("GrantedBy");
            entity.Property(e => e.GrantedAt).HasColumnName("GrantedAt");

            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .HasPrincipalKey(u => u.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Permission)
                .WithMany(p => p.UserPermissions)
                .HasForeignKey(e => e.PermissionId);

            entity.HasOne(e => e.GrantedByUser)
                .WithMany()
                .HasForeignKey(e => e.GrantedBy)
                .HasPrincipalKey(u => u.UserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(e => new { e.UserId, e.PermissionId }).IsUnique();
        });

        // Consent configuration
        modelBuilder.Entity<Consent>(entity =>
        {
            entity.ToTable("Consents");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UserId).HasColumnName("UserId");
            entity.Property(e => e.ConsentType).HasColumnName("ConsentType").HasMaxLength(50).IsRequired();
            entity.Property(e => e.Version).HasColumnName("Version").HasMaxLength(20).IsRequired();
            entity.Property(e => e.IpAddress).HasColumnName("IpAddress").HasMaxLength(50);
            entity.Property(e => e.UserAgent).HasColumnName("UserAgent").HasMaxLength(500);
            entity.Property(e => e.AcceptedAt).HasColumnName("AcceptedAt");
            entity.Property(e => e.RevokedAt).HasColumnName("RevokedAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.UserId);
            entity.HasIndex(e => new { e.UserId, e.ConsentType });
            entity.HasIndex(e => e.ConsentType);

            entity.HasCheckConstraint("CK_Consents_ConsentType",
                "\"ConsentType\" IN ('lgpd_privacy_policy', 'ai_data_processing', 'openai_cross_border_transfer')");

            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .HasPrincipalKey(u => u.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // AnalyticsDailySummary configuration (composite PK)
        modelBuilder.Entity<AnalyticsDailySummary>(entity =>
        {
            entity.ToTable("AnalyticsDailySummaries");
            entity.HasKey(e => new { e.ModuleId, e.Date });
            entity.Property(e => e.ModuleId).HasColumnName("ModuleId");
            entity.Property(e => e.Date).HasColumnName("Date");
            entity.Property(e => e.QuestionCount).HasColumnName("QuestionCount").HasDefaultValue(0);
            entity.Property(e => e.UniqueStudents).HasColumnName("UniqueStudents").HasDefaultValue(0);
            entity.Property(e => e.UniqueConversations).HasColumnName("UniqueConversations").HasDefaultValue(0);
            entity.Property(e => e.TotalTokens).HasColumnName("TotalTokens").HasDefaultValue(0L);
            entity.Property(e => e.EstimatedCostUsd).HasColumnName("EstimatedCostUsd").HasColumnType("numeric(10,4)").HasDefaultValue(0m);
            entity.Property(e => e.AvgResponseTimeMs).HasColumnName("AvgResponseTimeMs");
            entity.Property(e => e.TopProvider).HasColumnName("TopProvider").HasMaxLength(50);
            entity.Property(e => e.TopModel).HasColumnName("TopModel").HasMaxLength(100);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.Date);
            entity.HasIndex(e => e.ModuleId);

            entity.HasOne(e => e.Module)
                .WithMany()
                .HasForeignKey(e => e.ModuleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // TopicClassification configuration
        modelBuilder.Entity<TopicClassification>(entity =>
        {
            entity.ToTable("TopicClassifications");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.ModuleId).HasColumnName("ModuleId");
            entity.Property(e => e.Date).HasColumnName("Date");
            entity.Property(e => e.TopicName).HasColumnName("TopicName").HasMaxLength(255).IsRequired();
            entity.Property(e => e.QuestionCount).HasColumnName("QuestionCount").HasDefaultValue(0);
            entity.Property(e => e.SampleQuestions).HasColumnName("SampleQuestions");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => new { e.ModuleId, e.Date });
            entity.HasIndex(e => e.TopicName);

            entity.HasOne(e => e.Module)
                .WithMany()
                .HasForeignKey(e => e.ModuleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Assignment configuration
        modelBuilder.Entity<Assignment>(entity =>
        {
            entity.ToTable("Assignments");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.CourseId).HasColumnName("CourseId");
            entity.Property(e => e.Title).HasColumnName("Title").HasMaxLength(255).IsRequired();
            entity.Property(e => e.Description).HasColumnName("Description");
            entity.Property(e => e.DueDate).HasColumnName("DueDate").IsRequired();
            entity.Property(e => e.IsPublished).HasColumnName("IsPublished").HasDefaultValue(false);
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.S3Key).HasColumnName("S3Key").HasMaxLength(500).IsRequired();
            entity.Property(e => e.OriginalFileName).HasColumnName("OriginalFileName").HasMaxLength(255).IsRequired();
            entity.Property(e => e.FileSizeBytes).HasColumnName("FileSizeBytes");
            entity.Property(e => e.ContentType).HasColumnName("ContentType").HasMaxLength(100).IsRequired();
            // Keywords and Rubric properties use EF Core convention (property name = column name)
            entity.Property(e => e.Keywords).HasMaxLength(500);
            entity.Property(e => e.RubricS3Key).HasMaxLength(500);
            entity.Property(e => e.RubricOriginalFileName).HasMaxLength(255);
            entity.Property(e => e.RubricContentType).HasMaxLength(100);
            entity.Property(e => e.CreatedByUserId).HasColumnName("CreatedByUserId");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.Property(e => e.ModuleId).HasColumnName("ModuleId");
            entity.HasIndex(e => e.CourseId);
            entity.HasIndex(e => new { e.CourseId, e.IsPublished, e.IsActive });
            entity.HasIndex(e => e.ModuleId);

            entity.HasOne(e => e.Course)
                .WithMany()
                .HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.Cascade);

            // Placement only: the course owns the task, so deleting the module just un-places it.
            entity.HasOne(e => e.Module)
                .WithMany()
                .HasForeignKey(e => e.ModuleId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.CreatedBy)
                .WithMany()
                .HasForeignKey(e => e.CreatedByUserId)
                .HasPrincipalKey(u => u.UserId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // AssignmentContextFile configuration
        modelBuilder.Entity<AssignmentContextFile>(entity =>
        {
            entity.ToTable("AssignmentContextFiles");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.S3Key).HasMaxLength(500).IsRequired();
            entity.Property(e => e.OriginalFileName).HasMaxLength(255).IsRequired();
            entity.Property(e => e.ContentType).HasMaxLength(100).IsRequired();

            entity.HasOne(e => e.Assignment)
                .WithMany(a => a.ContextFiles)
                .HasForeignKey(e => e.AssignmentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // AssignmentSubmission configuration
        modelBuilder.Entity<AssignmentSubmission>(entity =>
        {
            entity.ToTable("AssignmentSubmissions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.AssignmentId).HasColumnName("AssignmentId");
            entity.Property(e => e.StudentId).HasColumnName("StudentId");
            entity.Property(e => e.S3Key).HasColumnName("S3Key").HasMaxLength(500).IsRequired();
            entity.Property(e => e.OriginalFileName).HasColumnName("OriginalFileName").HasMaxLength(255).IsRequired();
            entity.Property(e => e.FileSizeBytes).HasColumnName("FileSizeBytes");
            entity.Property(e => e.ContentType).HasColumnName("ContentType").HasMaxLength(100).IsRequired();
            entity.Property(e => e.SubmittedAt).HasColumnName("SubmittedAt");
            entity.Property(e => e.FeedbackText).HasColumnName("FeedbackText");
            entity.Property(e => e.FeedbackGeneratedAt).HasColumnName("FeedbackGeneratedAt");
            entity.Property(e => e.Status).HasColumnName("Status").HasMaxLength(50).HasDefaultValue("submitted");
            entity.Property(e => e.Grade).HasColumnName("Grade").HasColumnType("numeric(5,2)");
            entity.Property(e => e.GradingNotes).HasColumnName("GradingNotes");
            entity.Property(e => e.GradedAt).HasColumnName("GradedAt");
            entity.Property(e => e.GradedByUserId).HasColumnName("GradedByUserId");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.AssignmentId);
            entity.HasIndex(e => new { e.AssignmentId, e.StudentId });

            entity.HasOne(e => e.Assignment)
                .WithMany(a => a.Submissions)
                .HasForeignKey(e => e.AssignmentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // CourseEvent configuration
        modelBuilder.Entity<CourseEvent>(entity =>
        {
            entity.ToTable("CourseEvents");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.CourseId).HasColumnName("CourseId");
            entity.Property(e => e.ModuleId).HasColumnName("ModuleId");
            entity.Property(e => e.AssignmentId).HasColumnName("AssignmentId");
            entity.Property(e => e.Title).HasColumnName("Title").HasMaxLength(255).IsRequired();
            entity.Property(e => e.Description).HasColumnName("Description");
            entity.Property(e => e.EventType).HasColumnName("EventType").HasMaxLength(50).IsRequired();
            entity.Property(e => e.StartsAtUtc).HasColumnName("StartsAtUtc");
            entity.Property(e => e.EndsAtUtc).HasColumnName("EndsAtUtc");
            entity.Property(e => e.Remind7Days).HasColumnName("Remind7Days");
            entity.Property(e => e.Remind3Days).HasColumnName("Remind3Days");
            entity.Property(e => e.Remind2Days).HasColumnName("Remind2Days");
            entity.Property(e => e.Remind24Hours).HasColumnName("Remind24Hours");
            entity.Property(e => e.CreatedByUserId).HasColumnName("CreatedByUserId");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.CourseId);
            entity.HasIndex(e => e.StartsAtUtc);
            entity.HasIndex(e => e.AssignmentId);

            entity.HasOne(e => e.Course)
                .WithMany()
                .HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Module)
                .WithMany()
                .HasForeignKey(e => e.ModuleId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.Assignment)
                .WithMany()
                .HasForeignKey(e => e.AssignmentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // CourseLifecycleNotification configuration (daily lifecycle job dedupe)
        modelBuilder.Entity<CourseLifecycleNotification>(entity =>
        {
            entity.ToTable("CourseLifecycleNotifications");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.CourseId).HasColumnName("CourseId");
            entity.Property(e => e.Key).HasColumnName("Key").HasMaxLength(40).IsRequired();
            entity.Property(e => e.SentAt).HasColumnName("SentAt");
            entity.Property(e => e.RecipientsCount).HasColumnName("RecipientsCount");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => new { e.CourseId, e.Key }).IsUnique();

            entity.HasOne(e => e.Course)
                .WithMany()
                .HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // CourseEventReminderLog configuration
        modelBuilder.Entity<CourseEventReminderLog>(entity =>
        {
            entity.ToTable("CourseEventReminderLogs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.CourseEventId).HasColumnName("CourseEventId");
            entity.Property(e => e.ReminderKey).HasColumnName("ReminderKey").HasMaxLength(10).IsRequired();
            entity.Property(e => e.SentAt).HasColumnName("SentAt");
            entity.Property(e => e.RecipientsCount).HasColumnName("RecipientsCount");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => new { e.CourseEventId, e.ReminderKey }).IsUnique();

            entity.HasOne(e => e.CourseEvent)
                .WithMany()
                .HasForeignKey(e => e.CourseEventId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // DailyAISummary configuration
        modelBuilder.Entity<DailyAISummary>(entity =>
        {
            entity.ToTable("DailyAISummaries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UniversityId).HasColumnName("UniversityId");
            entity.Property(e => e.Date).HasColumnName("Date");
            entity.Property(e => e.SummaryText).HasColumnName("SummaryText").IsRequired();
            entity.Property(e => e.HighlightsJson).HasColumnName("HighlightsJson");
            entity.Property(e => e.Provider).HasColumnName("Provider").HasMaxLength(50);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => new { e.UniversityId, e.Date }).IsUnique();

            entity.HasOne(e => e.University)
                .WithMany()
                .HasForeignKey(e => e.UniversityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // StudyPlan configuration (weekly AI study plans per student+course)
        modelBuilder.Entity<StudyPlan>(entity =>
        {
            entity.ToTable("StudyPlans");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.StudentId).HasColumnName("StudentId");
            entity.Property(e => e.CourseId).HasColumnName("CourseId");
            entity.Property(e => e.WeekStart).HasColumnName("WeekStart");
            entity.Property(e => e.Style).HasColumnName("Style").HasMaxLength(20);
            entity.Property(e => e.PreferencesText).HasColumnName("PreferencesText").HasMaxLength(1000);
            entity.Property(e => e.OverviewText).HasColumnName("OverviewText").IsRequired();
            entity.Property(e => e.DaysJson).HasColumnName("DaysJson").IsRequired();
            entity.Property(e => e.WeakConceptsJson).HasColumnName("WeakConceptsJson");
            entity.Property(e => e.Language).HasColumnName("Language").HasMaxLength(10);
            entity.Property(e => e.PlanEmailSent).HasColumnName("PlanEmailSent");
            entity.Property(e => e.DailyReminderOptIn).HasColumnName("DailyReminderOptIn");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            // One plan per student per course per week
            entity.HasIndex(e => new { e.StudentId, e.CourseId, e.WeekStart }).IsUnique();
            entity.HasIndex(e => new { e.DailyReminderOptIn, e.WeekStart });

            entity.HasOne(e => e.Course)
                .WithMany()
                .HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Flashcard configuration (per-module, generated once, served to everyone)
        modelBuilder.Entity<Flashcard>(entity =>
        {
            entity.ToTable("Flashcards");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.ModuleId).HasColumnName("ModuleId");
            entity.Property(e => e.FrontText).HasColumnName("FrontText").IsRequired();
            entity.Property(e => e.BackText).HasColumnName("BackText").IsRequired();
            entity.Property(e => e.Concept).HasColumnName("Concept").HasMaxLength(255);
            entity.Property(e => e.Difficulty).HasColumnName("Difficulty").HasMaxLength(20);
            entity.Property(e => e.Source).HasColumnName("Source").HasMaxLength(30);
            entity.Property(e => e.IsActive).HasColumnName("IsActive");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.Property(e => e.DeckId).HasColumnName("DeckId");
            entity.HasIndex(e => e.DeckId);
            entity.HasOne<FlashcardDeck>()
                .WithMany()
                .HasForeignKey(e => e.DeckId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.ModuleId, e.IsActive });

            entity.HasOne(e => e.Module)
                .WithMany()
                .HasForeignKey(e => e.ModuleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // StudentActivity configuration (append-only gamification ledger)
        modelBuilder.Entity<StudentActivity>(entity =>
        {
            entity.ToTable("StudentActivities");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.StudentId).HasColumnName("StudentId");
            entity.Property(e => e.CourseId).HasColumnName("CourseId");
            entity.Property(e => e.ModuleId).HasColumnName("ModuleId");
            entity.Property(e => e.ActivityType).HasColumnName("ActivityType").HasMaxLength(50).IsRequired();
            entity.Property(e => e.Xp).HasColumnName("Xp");
            entity.Property(e => e.ReferenceId).HasColumnName("ReferenceId").HasMaxLength(100);
            entity.Property(e => e.OccurredAt).HasColumnName("OccurredAt");
            entity.Property(e => e.DedupeKey).HasColumnName("DedupeKey").HasMaxLength(150);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => new { e.StudentId, e.OccurredAt });
            entity.HasIndex(e => new { e.CourseId, e.OccurredAt });
            entity.HasIndex(e => e.DedupeKey).IsUnique();
        });

        // StudentProgress configuration (per-student rollup; StudentId is the key)
        modelBuilder.Entity<StudentProgress>(entity =>
        {
            entity.ToTable("StudentProgress");
            entity.HasKey(e => e.StudentId);
            entity.Property(e => e.StudentId).HasColumnName("StudentId").ValueGeneratedNever();
            entity.Property(e => e.TotalXp).HasColumnName("TotalXp");
            entity.Property(e => e.Level).HasColumnName("Level");
            entity.Property(e => e.Tier).HasColumnName("Tier").HasMaxLength(20);
            entity.Property(e => e.CurrentStreakDays).HasColumnName("CurrentStreakDays");
            entity.Property(e => e.LongestStreakDays).HasColumnName("LongestStreakDays");
            entity.Property(e => e.LastActivityDate).HasColumnName("LastActivityDate");
            entity.Property(e => e.DisplayedTitleKey).HasColumnName("DisplayedTitleKey").HasMaxLength(60);
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.TotalXp); // leaderboard ordering
        });

        // StudentBadge configuration (earned achievements)
        modelBuilder.Entity<StudentBadge>(entity =>
        {
            entity.ToTable("StudentBadges");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.StudentId).HasColumnName("StudentId");
            entity.Property(e => e.BadgeKey).HasColumnName("BadgeKey").HasMaxLength(50).IsRequired();
            entity.Property(e => e.EarnedAt).HasColumnName("EarnedAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => new { e.StudentId, e.BadgeKey }).IsUnique();
        });

        // StudentGoal configuration (personal academic goals)
        modelBuilder.Entity<StudentGoal>(entity =>
        {
            entity.ToTable("StudentGoals");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.StudentId).HasColumnName("StudentId");
            entity.Property(e => e.Metric).HasColumnName("Metric").HasMaxLength(30).IsRequired();
            entity.Property(e => e.TargetValue).HasColumnName("TargetValue");
            entity.Property(e => e.CourseId).HasColumnName("CourseId");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.StudentId);
        });

        // FlashcardReview configuration (spaced repetition state)
        modelBuilder.Entity<FlashcardReview>(entity =>
        {
            entity.ToTable("FlashcardReviews");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.StudentId).HasColumnName("StudentId");
            entity.Property(e => e.FlashcardId).HasColumnName("FlashcardId");
            entity.Property(e => e.Repetitions).HasColumnName("Repetitions");
            entity.Property(e => e.EaseFactor).HasColumnName("EaseFactor");
            entity.Property(e => e.IntervalDays).HasColumnName("IntervalDays");
            entity.Property(e => e.DueAt).HasColumnName("DueAt");
            entity.Property(e => e.LastReviewedAt).HasColumnName("LastReviewedAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => new { e.StudentId, e.FlashcardId }).IsUnique();
            entity.HasIndex(e => new { e.StudentId, e.DueAt });

            entity.HasOne(e => e.Flashcard)
                .WithMany()
                .HasForeignKey(e => e.FlashcardId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // EnemQuestion configuration (global ENEM/vestibular practice pool)
        modelBuilder.Entity<EnemQuestion>(entity =>
        {
            entity.ToTable("EnemQuestions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Area).HasColumnName("Area").HasMaxLength(30).IsRequired();
            entity.Property(e => e.Statement).HasColumnName("Statement").IsRequired();
            entity.Property(e => e.OptionsJson).HasColumnName("OptionsJson").IsRequired();
            entity.Property(e => e.CorrectIndex).HasColumnName("CorrectIndex");
            entity.Property(e => e.Explanation).HasColumnName("Explanation");
            entity.Property(e => e.Difficulty).HasColumnName("Difficulty").HasMaxLength(20);
            entity.Property(e => e.IsActive).HasColumnName("IsActive");
            entity.Property(e => e.Source).HasColumnName("Source").HasMaxLength(20).HasDefaultValue("generated");
            entity.Property(e => e.Year).HasColumnName("Year");
            entity.Property(e => e.ExamLabel).HasColumnName("ExamLabel").HasMaxLength(50);
            entity.Property(e => e.SupportingText).HasColumnName("SupportingText");
            entity.Property(e => e.FiguresJson).HasColumnName("FiguresJson");
            entity.Property(e => e.HasImage).HasColumnName("HasImage").HasDefaultValue(false);
            entity.Property(e => e.DedupeKey).HasColumnName("DedupeKey").HasMaxLength(100);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => new { e.Area, e.IsActive });
            entity.HasIndex(e => e.DedupeKey).IsUnique();
        });

        // Semester configuration (uni-set term ranges; drives "The One" champion)
        modelBuilder.Entity<Semester>(entity =>
        {
            entity.ToTable("Semesters");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UniversityId).HasColumnName("UniversityId");
            entity.Property(e => e.Label).HasColumnName("Label").HasMaxLength(50).IsRequired();
            entity.Property(e => e.StartsAtUtc).HasColumnName("StartsAtUtc");
            entity.Property(e => e.EndsAtUtc).HasColumnName("EndsAtUtc");
            entity.Property(e => e.ChampionsAwarded).HasColumnName("ChampionsAwarded").HasDefaultValue(false);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");
            entity.HasIndex(e => e.UniversityId);
            entity.HasOne(e => e.University).WithMany().HasForeignKey(e => e.UniversityId).OnDelete(DeleteBehavior.Cascade);
        });

        // Major configuration (university-scoped degree programs / graduações)
        modelBuilder.Entity<Major>(entity =>
        {
            entity.ToTable("Majors");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UniversityId).HasColumnName("UniversityId");
            entity.Property(e => e.Name).HasColumnName("Name").HasMaxLength(200).IsRequired();
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");
            // A major name is unique within a university.
            entity.HasIndex(e => new { e.UniversityId, e.Name }).IsUnique();
            entity.HasOne(e => e.University).WithMany(u => u.Majors)
                .HasForeignKey(e => e.UniversityId).OnDelete(DeleteBehavior.Cascade);
        });

        // CourseMajor configuration (many-to-many between Courses and Majors)
        modelBuilder.Entity<CourseMajor>(entity =>
        {
            entity.ToTable("CourseMajors");
            entity.HasKey(cm => new { cm.CourseId, cm.MajorId });
            entity.Property(cm => cm.CourseId).HasColumnName("CourseId");
            entity.Property(cm => cm.MajorId).HasColumnName("MajorId");
            entity.Property(cm => cm.CreatedAt).HasColumnName("CreatedAt");
            entity.HasOne<Course>().WithMany(c => c.CourseMajors)
                .HasForeignKey(cm => cm.CourseId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Major>().WithMany(m => m.CourseMajors)
                .HasForeignKey(cm => cm.MajorId).OnDelete(DeleteBehavior.Cascade);
        });

        // QuizAnalytic configuration
        modelBuilder.Entity<QuizAnalytic>(entity =>
        {
            entity.ToTable("QuizAnalytics");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.ModuleId).HasColumnName("ModuleId");
            entity.Property(e => e.QuizId).HasColumnName("QuizId");
            entity.Property(e => e.ConceptName).HasColumnName("ConceptName").HasMaxLength(255).IsRequired();
            entity.Property(e => e.TotalAttempts).HasColumnName("TotalAttempts").HasDefaultValue(0);
            entity.Property(e => e.CorrectCount).HasColumnName("CorrectCount").HasDefaultValue(0);
            entity.Property(e => e.IncorrectCount).HasColumnName("IncorrectCount").HasDefaultValue(0);
            entity.Property(e => e.SuccessRate).HasColumnName("SuccessRate").HasColumnType("numeric(5,2)").HasDefaultValue(0m);
            entity.Property(e => e.Difficulty).HasColumnName("Difficulty").HasMaxLength(20);
            entity.Property(e => e.LastUpdatedAt).HasColumnName("LastUpdatedAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.ModuleId);
            entity.HasIndex(e => new { e.ModuleId, e.ConceptName });

            entity.HasOne(e => e.Module)
                .WithMany()
                .HasForeignKey(e => e.ModuleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // GradingJob configuration
        modelBuilder.Entity<GradingAnswerFingerprint>(entity =>
        {
            entity.ToTable("GradingAnswerFingerprints");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Hash).HasMaxLength(64).IsRequired();
            entity.HasIndex(e => new { e.CourseId, e.ExternalQuizId, e.Hash }).IsUnique();
            entity.HasOne<Course>().WithMany().HasForeignKey(e => e.CourseId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GradingExtraAllowance>(entity =>
        {
            entity.ToTable("GradingExtraAllowances");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.PriceBRL).HasPrecision(12, 2);
            entity.Property(e => e.Note).HasMaxLength(500);
            entity.HasIndex(e => new { e.UniversityId, e.ExternalCourseId, e.ExternalQuizId });
            entity.HasOne<University>().WithMany().HasForeignKey(e => e.UniversityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasCheckConstraint("CK_GradingExtraAllowances_Positive",
                "\"ExtraReanalyses\" >= 1 AND \"PriceBRL\" >= 0");
        });

        // ---- Pricing v3: contracts, top-ups, simulations and usage ledgers. tutoria-api writes the
        // ledgers (chat month, Provas corrections): deploy this migration before it. ----
        modelBuilder.Entity<UniversityContract>(entity =>
        {
            entity.ToTable("UniversityContracts");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.PricingMode).HasMaxLength(30).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(20).IsRequired();
            entity.Property(e => e.MessageCapScope).HasMaxLength(20).IsRequired().HasDefaultValue("student");
            foreach (var money in new[] { nameof(UniversityContract.PriceChatOnly), nameof(UniversityContract.PriceBoth),
                         nameof(UniversityContract.PriceGradingOnly), nameof(UniversityContract.MonthlyTotal),
                         nameof(UniversityContract.ContractTotal), nameof(UniversityContract.SetupFee) })
                entity.Property(money).HasPrecision(14, 2);
            entity.Property(e => e.FormulaSnapshot).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.ManualFields).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.BillingNote).HasMaxLength(2000);
            entity.Property(e => e.EndReason).HasMaxLength(500);
            entity.HasIndex(e => e.UniversityId).IsUnique().HasFilter("\"Status\" = 'active'")
                .HasDatabaseName("UX_UniversityContracts_OneActive");
            entity.HasOne<University>().WithMany().HasForeignKey(e => e.UniversityId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_UniversityContracts_Mode", "\"PricingMode\" IN ('PerStudentUnlimited', 'Licensed')");
                t.HasCheckConstraint("CK_UniversityContracts_CapScope", "\"MessageCapScope\" IN ('student', 'institution')");
                t.HasCheckConstraint("CK_UniversityContracts_Status", "\"Status\" IN ('active', 'ended')");
                t.HasCheckConstraint("CK_UniversityContracts_Length", "\"LengthMonths\" IN (6, 12)");
                t.HasCheckConstraint("CK_UniversityContracts_Students",
                    "\"ChatOnlyStudents\" >= 0 AND \"BothStudents\" >= 0 AND \"GradingOnlyStudents\" >= 0 " +
                    "AND \"ChatOnlyStudents\" + \"BothStudents\" + \"GradingOnlyStudents\" > 0");
                t.HasCheckConstraint("CK_UniversityContracts_MessageLimit",
                    "\"MessageLimitPerStudent\" IS NULL OR \"MessageLimitPerStudent\" IN (50, 100, 200)");
                t.HasCheckConstraint("CK_UniversityContracts_Corrections",
                    "\"CorrectionsPerStudentPerYear\" IS NULL OR \"CorrectionsPerStudentPerYear\" IN (16, 24, 32, 48, 60)");
            });
        });

        modelBuilder.Entity<ContractTopUp>(entity =>
        {
            entity.ToTable("ContractTopUps");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Kind).HasMaxLength(30).IsRequired();
            entity.Property(e => e.PriceBRL).HasPrecision(14, 2);
            entity.Property(e => e.Note).HasMaxLength(500);
            entity.HasIndex(e => e.ContractId);
            entity.HasOne(e => e.Contract).WithMany(c => c.TopUps).HasForeignKey(e => e.ContractId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(t => t.HasCheckConstraint("CK_ContractTopUps_Positive", "\"Quantity\" >= 1 AND \"PriceBRL\" >= 0"));
        });

        modelBuilder.HasSequence<int>("PricingSimulationNumbers").StartsAt(1).IncrementsBy(1);
        modelBuilder.Entity<PricingSimulation>(entity =>
        {
            entity.ToTable("PricingSimulations");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Number).HasDefaultValueSql("nextval('\"PricingSimulationNumbers\"')");
            entity.HasIndex(e => e.Number).IsUnique();
            entity.Property(e => e.InstitutionName).HasMaxLength(255).IsRequired();
            entity.Property(e => e.InputsJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.ResultsJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.SelectedScenariosJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.PricingVersion).HasMaxLength(10).IsRequired();
            entity.Property(e => e.CreatedByName).HasMaxLength(255);
            entity.HasIndex(e => e.UniversityId);
            entity.HasOne<University>().WithMany().HasForeignKey(e => e.UniversityId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<StudentMonthlyChatUsage>(entity =>
        {
            entity.ToTable("StudentMonthlyChatUsages");
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.UserId, e.Month }).IsUnique();
            entity.HasIndex(e => new { e.UniversityId, e.Month });
            entity.HasOne<University>().WithMany().HasForeignKey(e => e.UniversityId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(t => t.HasCheckConstraint("CK_StudentMonthlyChatUsages_Messages", "\"Messages\" >= 0"));
        });

        modelBuilder.Entity<CorrectionLedger>(entity =>
        {
            entity.ToTable("CorrectionLedgers");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Source).HasMaxLength(20).IsRequired();
            entity.Property(e => e.QuizOrExamKey).HasMaxLength(100).IsRequired();
            entity.Property(e => e.AttemptKey).HasMaxLength(100).IsRequired();
            entity.Property(e => e.StudentLabel).HasMaxLength(200);
            entity.HasIndex(e => new { e.UniversityId, e.Source, e.QuizOrExamKey, e.AttemptKey }).IsUnique();
            entity.HasIndex(e => new { e.UniversityId, e.ContractId });
            entity.HasOne<University>().WithMany().HasForeignKey(e => e.UniversityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<UniversityContract>().WithMany().HasForeignKey(e => e.ContractId).OnDelete(DeleteBehavior.SetNull);
            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_CorrectionLedgers_Source", "\"Source\" IN ('moodle', 'dashboard', 'provas')");
                t.HasCheckConstraint("CK_CorrectionLedgers_Units", "\"UnitsConsumed\" IN (0, 1) AND \"Analyses\" >= 0");
            });
        });

        modelBuilder.Entity<CorrectionAnalysis>(entity =>
        {
            entity.ToTable("CorrectionAnalyses");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.AnswerKey).HasMaxLength(50).IsRequired();
            entity.Property(e => e.RequestRef).HasMaxLength(100);
            entity.HasIndex(e => new { e.LedgerId, e.AnswerKey, e.AnalysedAt });
            entity.HasIndex(e => e.RequestRef);
            entity.HasOne<CorrectionLedger>().WithMany().HasForeignKey(e => e.LedgerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UsageAlertNotification>(entity =>
        {
            entity.ToTable("UsageAlertNotifications");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Key).HasMaxLength(60).IsRequired();
            entity.HasIndex(e => new { e.ContractId, e.Key }).IsUnique();
            entity.HasOne<University>().WithMany().HasForeignKey(e => e.UniversityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<UniversityContract>().WithMany().HasForeignKey(e => e.ContractId).OnDelete(DeleteBehavior.Cascade);
        });

        // ---- Provas (graded exams). tutoria-api maps these tables for the student side. ----
        modelBuilder.Entity<Exam>(entity =>
        {
            entity.ToTable("Exams");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
            entity.Property(e => e.AvailabilityMode).HasMaxLength(20).HasDefaultValue("schedule").IsRequired();
            entity.Property(e => e.IsVisible).HasDefaultValue(false);
            entity.Property(e => e.IsOpen).HasDefaultValue(false);
            entity.Property(e => e.MaxAttempts).HasDefaultValue(1);
            entity.Property(e => e.ShuffleQuestions).HasDefaultValue(false);
            entity.Property(e => e.ShuffleOptions).HasDefaultValue(false);
            entity.HasIndex(e => new { e.CourseId, e.DeletedAt });
            entity.HasOne(e => e.Course).WithMany().HasForeignKey(e => e.CourseId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.Module).WithMany().HasForeignKey(e => e.ModuleId).OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<User>().WithMany().HasForeignKey(e => e.CreatedByUserId)
                .HasPrincipalKey(u => u.UserId).OnDelete(DeleteBehavior.NoAction);
            entity.HasCheckConstraint("CK_Exams_AvailabilityMode", "\"AvailabilityMode\" IN ('schedule','manual')");
            entity.HasCheckConstraint("CK_Exams_MaxAttempts", "\"MaxAttempts\" BETWEEN 1 AND 10");
            entity.HasCheckConstraint("CK_Exams_TimeLimit", "\"TimeLimitMinutes\" IS NULL OR \"TimeLimitMinutes\" BETWEEN 1 AND 600");
            entity.HasCheckConstraint("CK_Exams_Window", "\"OpensAt\" IS NULL OR \"ClosesAt\" IS NULL OR \"ClosesAt\" > \"OpensAt\"");
        });

        modelBuilder.Entity<ExamQuestion>(entity =>
        {
            entity.ToTable("ExamQuestions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Type).HasMaxLength(20).IsRequired();
            entity.Property(e => e.Text).IsRequired();
            entity.Property(e => e.Points).HasPrecision(6, 2);
            entity.HasIndex(e => new { e.ExamId, e.Position });
            entity.HasOne(e => e.Exam).WithMany(x => x.Questions).HasForeignKey(e => e.ExamId).OnDelete(DeleteBehavior.Cascade);
            entity.HasCheckConstraint("CK_ExamQuestions_Type", "\"Type\" IN ('multiple_choice','open')");
            entity.HasCheckConstraint("CK_ExamQuestions_Points", "\"Points\" > 0");
        });

        modelBuilder.Entity<StudentExamPin>(entity =>
        {
            entity.ToTable("StudentExamPins");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.PinHash).HasMaxLength(100).IsRequired();
            entity.Property(e => e.FailedAttempts).HasDefaultValue(0);
            entity.HasIndex(e => new { e.UserId, e.UniversityId }).IsUnique();
            entity.HasOne<User>().WithMany().HasForeignKey(e => e.UserId)
                .HasPrincipalKey(u => u.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<University>().WithMany().HasForeignKey(e => e.UniversityId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExamAttempt>(entity =>
        {
            entity.ToTable("ExamAttempts");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Status).HasMaxLength(20).IsRequired();
            entity.Property(e => e.QuestionOrderJson).IsRequired();
            entity.Property(e => e.AutoScore).HasPrecision(7, 2);
            entity.Property(e => e.AutoMaxScore).HasPrecision(7, 2);
            entity.Property(e => e.SessionNonce).HasMaxLength(64).IsRequired();
            entity.Property(e => e.ClientInfo).HasMaxLength(500);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(e => new { e.ExamId, e.StudentId, e.AttemptNumber }).IsUnique();
            entity.HasIndex(e => new { e.ExamId, e.Status });
            entity.HasIndex(e => new { e.StudentId, e.Status });
            entity.HasOne(e => e.Exam).WithMany().HasForeignKey(e => e.ExamId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.Student).WithMany().HasForeignKey(e => e.StudentId)
                .HasPrincipalKey(u => u.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasCheckConstraint("CK_ExamAttempts_Status", "\"Status\" IN ('in_progress','submitted','expired')");
            entity.Property(e => e.ReviewStatus).HasMaxLength(20).IsRequired().HasDefaultValue(TutoriaApi.Core.Utilities.ExamRules.ReviewPending);
            entity.Property(e => e.FinalScore).HasPrecision(7, 2);
            entity.Property(e => e.MaxScore).HasPrecision(7, 2);
            entity.HasCheckConstraint("CK_ExamAttempts_ReviewStatus", "\"ReviewStatus\" IN ('pending','approved')");
        });

        modelBuilder.Entity<ExamAnswer>(entity =>
        {
            entity.ToTable("ExamAnswers");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.AutoPoints).HasPrecision(6, 2);
            entity.Property(e => e.ReviewedPoints).HasPrecision(6, 2);
            entity.Property(e => e.AiDraftCount).HasDefaultValue(0);
            entity.Property(e => e.SuggestedPoints).HasPrecision(6, 2);
            entity.Property(e => e.SuggestionDecision).HasMaxLength(20);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(e => new { e.AttemptId, e.QuestionId }).IsUnique();
            entity.HasOne(e => e.Attempt).WithMany(a => a.Answers).HasForeignKey(e => e.AttemptId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<ExamQuestion>().WithMany().HasForeignKey(e => e.QuestionId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<ExamGradeAppeal>(entity =>
        {
            entity.ToTable("ExamGradeAppeals");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Message).HasMaxLength(2000).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasDefaultValue(TutoriaApi.Core.Utilities.ExamRules.AppealOpen);
            entity.Property(e => e.Response).HasMaxLength(4000);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(e => new { e.AttemptId, e.Status });
            entity.HasOne(e => e.Attempt).WithMany().HasForeignKey(e => e.AttemptId).OnDelete(DeleteBehavior.Cascade);
            entity.HasCheckConstraint("CK_ExamGradeAppeals_Status", "\"Status\" IN ('open','answered')");
        });

        modelBuilder.Entity<ExamGradeDelivery>(entity =>
        {
            entity.ToTable("ExamGradeDeliveries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Channel).HasMaxLength(10).IsRequired();
            entity.Property(e => e.Event).HasMaxLength(20).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(20).IsRequired()
                .HasDefaultValue(TutoriaApi.Core.Utilities.GradeDeliveryRules.StatusPending);
            entity.Property(e => e.LastError).HasMaxLength(1000);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(e => new { e.Status, e.NextAttemptAt });
            entity.HasIndex(e => new { e.ExamId, e.CreatedAt });
            entity.HasOne(e => e.Exam).WithMany().HasForeignKey(e => e.ExamId).OnDelete(DeleteBehavior.Cascade);
            entity.HasCheckConstraint("CK_ExamGradeDeliveries_Channel", "\"Channel\" IN ('rest','lti')");
            entity.HasCheckConstraint("CK_ExamGradeDeliveries_Event", "\"Event\" IN ('released','withdrawn')");
            entity.HasCheckConstraint("CK_ExamGradeDeliveries_Status", "\"Status\" IN ('pending','sent','failed','skipped')");
        });

        modelBuilder.Entity<ExamIntegrityEvent>(entity =>
        {
            entity.ToTable("ExamIntegrityEvents");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Type).HasMaxLength(40).IsRequired();
            entity.Property(e => e.Detail).HasMaxLength(200);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(e => e.AttemptId);
            entity.HasOne<ExamAttempt>().WithMany().HasForeignKey(e => e.AttemptId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GradingJob>(entity =>
        {
            entity.ToTable("GradingJobs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.CourseId).HasColumnName("CourseId");
            entity.Property(e => e.CreatedByUserId).HasColumnName("CreatedByUserId");
            entity.Property(e => e.Source).HasColumnName("Source").HasMaxLength(30);
            entity.Property(e => e.Status).HasColumnName("Status").HasMaxLength(50).IsRequired();
            entity.Property(e => e.InputS3Key).HasColumnName("InputS3Key").HasMaxLength(500);
            entity.Property(e => e.ResultS3Key).HasColumnName("ResultS3Key").HasMaxLength(500);
            entity.Property(e => e.TotalSubmissions).HasColumnName("TotalSubmissions").HasDefaultValue(0);
            entity.Property(e => e.ProcessedSubmissions).HasColumnName("ProcessedSubmissions").HasDefaultValue(0);
            entity.Property(e => e.ErrorMessage).HasColumnName("ErrorMessage");
            entity.Property(e => e.ProcessedAt).HasColumnName("ProcessedAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");
            entity.Property(e => e.GradingMode).HasColumnName("GradingMode").HasMaxLength(20)
                .IsRequired().HasDefaultValue("feedback");
            entity.Property(e => e.ModelUsed).HasColumnName("ModelUsed").HasMaxLength(200);
            entity.Property(e => e.PromptVersion).HasColumnName("PromptVersion").HasMaxLength(50);
            entity.Property(e => e.ExternalQuizId).HasColumnName("ExternalQuizId");
            entity.Property(e => e.CountsTowardLimit).HasColumnName("CountsTowardLimit").HasDefaultValue(false);
            entity.Property(e => e.NewAnswers).HasColumnName("NewAnswers").HasDefaultValue(0);
            entity.Property(e => e.RepeatedAnswers).HasColumnName("RepeatedAnswers").HasDefaultValue(0);
            entity.HasIndex(e => new { e.CourseId, e.ExternalQuizId, e.CreatedAt });

            entity.HasCheckConstraint("CK_GradingJobs_GradingMode",
                "\"GradingMode\" IN ('feedback', 'score')");

            entity.HasCheckConstraint("CK_GradingJobs_Status",
                "\"Status\" IN ('pending', 'processing', 'completed', 'failed')");

            entity.HasIndex(e => e.CourseId);
            entity.HasIndex(e => e.Status);
            entity.HasIndex(e => new { e.CourseId, e.CreatedAt });

            entity.HasOne(e => e.Course)
                .WithMany()
                .HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.CreatedBy)
                .WithMany()
                .HasForeignKey(e => e.CreatedByUserId)
                .HasPrincipalKey(u => u.UserId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<UniversityPersonalization>(entity =>
        {
            entity.ToTable("UniversityPersonalizations");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UniversityId).HasColumnName("UniversityId").IsRequired();
            entity.Property(e => e.PrimaryColor).HasColumnName("PrimaryColor").HasMaxLength(7);
            entity.Property(e => e.SecondaryColor).HasColumnName("SecondaryColor").HasMaxLength(7);
            entity.Property(e => e.DefaultTheme).HasColumnName("DefaultTheme").HasMaxLength(10).HasDefaultValue("auto");
            entity.Property(e => e.BubbleOpacity).HasColumnName("BubbleOpacity");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.UniversityId).IsUnique();

            entity.HasOne(e => e.University)
                .WithOne(u => u.Personalization)
                .HasForeignKey<UniversityPersonalization>(e => e.UniversityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        ConfigureLtiEntities(modelBuilder);

        // Staff MFA: one row per user, hashed backup codes, login challenges (all cascade with the user).
        modelBuilder.Entity<UserMfa>(entity =>
        {
            entity.ToTable("UserMfas");
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.UserId).IsUnique();
            entity.Property(e => e.SecretEncrypted).HasMaxLength(512);
            entity.Property(e => e.PendingSecretEncrypted).HasMaxLength(512);
            entity.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<UserMfaBackupCode>(entity =>
        {
            entity.ToTable("UserMfaBackupCodes");
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.UserId);
            entity.Property(e => e.CodeHash).HasMaxLength(100).IsRequired();
            entity.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<MfaLoginChallenge>(entity =>
        {
            entity.ToTable("MfaLoginChallenges");
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.TokenHash).IsUnique();
            entity.HasIndex(e => e.UserId);
            entity.Property(e => e.TokenHash).HasMaxLength(64).IsRequired();
            entity.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ImpersonationSession>(entity =>
        {
            entity.ToTable("ImpersonationSessions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Reason).HasMaxLength(500).IsRequired();
            entity.HasIndex(e => e.ImpersonatorUserId);
            entity.HasIndex(e => e.TargetUserId);
            entity.HasOne<User>().WithMany().HasForeignKey(e => e.ImpersonatorUserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<User>().WithMany().HasForeignKey(e => e.TargetUserId).OnDelete(DeleteBehavior.Cascade);
        });

        // Must stay last: it looks at every entity type registered above.
        ApplyTenantFilters(modelBuilder);
    }

    /// <summary>
    /// Schema for the LTI 1.3 tool tables. Kept in its own method so the LTI feature
    /// stays reviewable as a unit.
    /// </summary>
    private static void ConfigureLtiEntities(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LtiRegistration>(entity =>
        {
            entity.ToTable("LtiRegistrations");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Issuer).HasColumnName("Issuer").HasMaxLength(512).IsRequired();
            entity.Property(e => e.ClientId).HasColumnName("ClientId").HasMaxLength(255).IsRequired();
            entity.Property(e => e.AuthLoginUrl).HasColumnName("AuthLoginUrl").HasMaxLength(512).IsRequired();
            entity.Property(e => e.AuthTokenUrl).HasColumnName("AuthTokenUrl").HasMaxLength(512).IsRequired();
            entity.Property(e => e.KeySetUrl).HasColumnName("KeySetUrl").HasMaxLength(512).IsRequired();
            entity.Property(e => e.Name).HasColumnName("Name").HasMaxLength(255);
            entity.Property(e => e.UniversityId).HasColumnName("UniversityId");
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            // A platform is identified by (iss, client_id) — the pair must be unique.
            entity.HasIndex(e => new { e.Issuer, e.ClientId }).IsUnique();
            entity.HasIndex(e => e.UniversityId);

            entity.HasOne(e => e.University)
                .WithMany()
                .HasForeignKey(e => e.UniversityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UniversityApiKey>(entity =>
        {
            entity.ToTable("UniversityApiKeys");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UniversityId).HasColumnName("UniversityId");
            entity.Property(e => e.Name).HasColumnName("Name").HasMaxLength(100).IsRequired();
            entity.Property(e => e.KeyHash).HasColumnName("KeyHash").HasMaxLength(64).IsRequired();
            entity.Property(e => e.KeyPrefix).HasColumnName("KeyPrefix").HasMaxLength(20).IsRequired();
            entity.Property(e => e.CreatedByUserId).HasColumnName("CreatedByUserId");
            entity.Property(e => e.LastUsedAt).HasColumnName("LastUsedAt");
            entity.Property(e => e.RevokedAt).HasColumnName("RevokedAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            // Keys are looked up by hash on every external API call.
            entity.HasIndex(e => e.KeyHash).IsUnique();
            entity.HasIndex(e => e.UniversityId);

            entity.HasOne(e => e.University)
                .WithMany()
                .HasForeignKey(e => e.UniversityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LtiDeployment>(entity =>
        {
            entity.ToTable("LtiDeployments");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.DeploymentId).HasColumnName("DeploymentId").HasMaxLength(255).IsRequired();
            entity.Property(e => e.LtiRegistrationId).HasColumnName("LtiRegistrationId");
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => new { e.LtiRegistrationId, e.DeploymentId }).IsUnique();

            entity.HasOne(e => e.LtiRegistration)
                .WithMany(r => r.Deployments)
                .HasForeignKey(e => e.LtiRegistrationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LtiToolKey>(entity =>
        {
            entity.ToTable("LtiToolKeys");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Kid).HasColumnName("Kid").HasMaxLength(64).IsRequired();
            entity.Property(e => e.PrivateKeyPem).HasColumnName("PrivateKeyPem").IsRequired();
            entity.Property(e => e.PublicKeyPem).HasColumnName("PublicKeyPem").IsRequired();
            entity.Property(e => e.IsActive).HasColumnName("IsActive").HasDefaultValue(true);
            entity.Property(e => e.RetiredAt).HasColumnName("RetiredAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.Kid).IsUnique();
        });

        modelBuilder.Entity<LtiNonce>(entity =>
        {
            entity.ToTable("LtiNonces");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.Nonce).HasColumnName("Nonce").HasMaxLength(128).IsRequired();
            entity.Property(e => e.State).HasColumnName("State").HasMaxLength(128).IsRequired();
            entity.Property(e => e.LtiRegistrationId).HasColumnName("LtiRegistrationId");
            entity.Property(e => e.TargetLinkUri).HasColumnName("TargetLinkUri").HasMaxLength(512);
            entity.Property(e => e.ConsumedAt).HasColumnName("ConsumedAt");
            entity.Property(e => e.ExpiresAt).HasColumnName("ExpiresAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => e.Nonce).IsUnique();
            entity.HasIndex(e => e.State);
            // Supports the periodic sweep of expired handshakes.
            entity.HasIndex(e => e.ExpiresAt);
        });

        modelBuilder.Entity<LtiContextMapping>(entity =>
        {
            entity.ToTable("LtiContextMappings");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.LtiRegistrationId).HasColumnName("LtiRegistrationId");
            entity.Property(e => e.ContextId).HasColumnName("ContextId").HasMaxLength(255).IsRequired();
            entity.Property(e => e.CourseId).HasColumnName("CourseId");
            entity.Property(e => e.ContextTitle).HasColumnName("ContextTitle").HasMaxLength(255);
            entity.Property(e => e.ContextLabel).HasColumnName("ContextLabel").HasMaxLength(255);
            entity.Property(e => e.LastSeenAt).HasColumnName("LastSeenAt");
            entity.Property(e => e.AgsLineItemsUrl).HasColumnName("AgsLineItemsUrl").HasMaxLength(1000);
            entity.Property(e => e.AgsScopes).HasColumnName("AgsScopes").HasMaxLength(1000);
            entity.Property(e => e.NrpsMembershipsUrl).HasColumnName("NrpsMembershipsUrl").HasMaxLength(1000);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");

            entity.HasIndex(e => new { e.LtiRegistrationId, e.ContextId }).IsUnique();

            entity.HasOne(e => e.LtiRegistration)
                .WithMany(r => r.ContextMappings)
                .HasForeignKey(e => e.LtiRegistrationId)
                .OnDelete(DeleteBehavior.Cascade);

            // Unmapped contexts are allowed (CourseId is nullable); never cascade a
            // course deletion into losing the record that the LMS course was seen.
            entity.HasOne(e => e.Course)
                .WithMany()
                .HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        ConfigureStudentApp(modelBuilder);
    }

    /// <summary>TutorIA Estudantes (B2C student app) tables.</summary>
    private static void ConfigureStudentApp(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StudentProfile>(entity =>
        {
            entity.ToTable("StudentProfiles");
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).HasColumnName("UserId").ValueGeneratedNever();
            entity.Property(e => e.Track).HasColumnName("Track").HasMaxLength(20).IsRequired();
            entity.Property(e => e.GoalCourse).HasColumnName("GoalCourse").HasMaxLength(80);
            entity.Property(e => e.EnemYear).HasColumnName("EnemYear");
            entity.Property(e => e.UniversityName).HasColumnName("UniversityName").HasMaxLength(120);
            entity.Property(e => e.Major).HasColumnName("Major").HasMaxLength(80);
            entity.Property(e => e.Semester).HasColumnName("Semester");
            entity.Property(e => e.PersonalCourseId).HasColumnName("PersonalCourseId");
            entity.Property(e => e.SelectedAreas).HasColumnName("SelectedAreas").HasMaxLength(100);
            entity.Property(e => e.AreasChangedPeriodStart).HasColumnName("AreasChangedPeriodStart");
            entity.Property(e => e.GuardianStatus).HasColumnName("GuardianStatus").HasMaxLength(20).IsRequired();
            entity.Property(e => e.GuardianName).HasColumnName("GuardianName").HasMaxLength(80);
            entity.Property(e => e.GuardianEmail).HasColumnName("GuardianEmail").HasMaxLength(254);
            entity.Property(e => e.GuardianTokenHash).HasColumnName("GuardianTokenHash").HasMaxLength(64);
            entity.Property(e => e.GuardianRequestedAt).HasColumnName("GuardianRequestedAt");
            entity.Property(e => e.GuardianDecidedAt).HasColumnName("GuardianDecidedAt");
            entity.Property(e => e.AgeSignalLower).HasColumnName("AgeSignalLower");
            entity.Property(e => e.AgeSignalUpper).HasColumnName("AgeSignalUpper");
            entity.Property(e => e.AgeSignalSource).HasColumnName("AgeSignalSource").HasMaxLength(30);
            entity.Property(e => e.AgeSignalAt).HasColumnName("AgeSignalAt");
            entity.Property(e => e.NotifyStreak).HasColumnName("NotifyStreak").HasDefaultValue(true);
            entity.Property(e => e.NotifyUpdates).HasColumnName("NotifyUpdates").HasDefaultValue(true);
            entity.Property(e => e.LastStreakReminder).HasColumnName("LastStreakReminder");
            entity.Property(e => e.TermsAcceptedAt).HasColumnName("TermsAcceptedAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");
            entity.HasIndex(e => e.GuardianTokenHash);
            entity.HasOne<User>().WithOne().HasForeignKey<StudentProfile>(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Course>().WithMany().HasForeignKey(e => e.PersonalCourseId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<StudentSubscription>(entity =>
        {
            entity.ToTable("StudentSubscriptions");
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).HasColumnName("UserId").ValueGeneratedNever();
            entity.Property(e => e.Plan).HasColumnName("Plan").HasMaxLength(20).IsRequired();
            entity.Property(e => e.Source).HasColumnName("Source").HasMaxLength(20);
            entity.Property(e => e.PeriodStart).HasColumnName("PeriodStart");
            entity.Property(e => e.PeriodEnd).HasColumnName("PeriodEnd");
            entity.Property(e => e.WillRenew).HasColumnName("WillRenew");
            entity.Property(e => e.BillingIssue).HasColumnName("BillingIssue").HasDefaultValue(false);
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");
            entity.HasOne<User>().WithOne().HasForeignKey<StudentSubscription>(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StudentBillingEvent>(entity =>
        {
            entity.ToTable("StudentBillingEvents");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.EventId).HasColumnName("EventId").HasMaxLength(100).IsRequired();
            entity.Property(e => e.Type).HasColumnName("Type").HasMaxLength(40);
            entity.Property(e => e.AppUserId).HasColumnName("AppUserId").HasMaxLength(100);
            entity.Property(e => e.Environment).HasColumnName("Environment").HasMaxLength(20);
            entity.Property(e => e.Payload).HasColumnName("Payload");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");
            entity.HasIndex(e => e.EventId).IsUnique();
        });

        modelBuilder.Entity<StudentAgent>(entity =>
        {
            entity.ToTable("StudentAgents");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UserId).HasColumnName("UserId");
            entity.Property(e => e.ModuleId).HasColumnName("ModuleId");
            entity.Property(e => e.Name).HasColumnName("Name").HasMaxLength(40).IsRequired();
            entity.Property(e => e.Avatar).HasColumnName("Avatar").HasMaxLength(20);
            entity.Property(e => e.Tone).HasColumnName("Tone").HasMaxLength(20);
            entity.Property(e => e.Instructions).HasColumnName("Instructions");
            entity.Property(e => e.IsDefault).HasColumnName("IsDefault");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");
            entity.HasIndex(e => e.UserId);
            entity.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.Module).WithMany().HasForeignKey(e => e.ModuleId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FlashcardDeck>(entity =>
        {
            entity.ToTable("FlashcardDecks");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.StudentId).HasColumnName("StudentId");
            entity.Property(e => e.ModuleId).HasColumnName("ModuleId");
            entity.Property(e => e.Title).HasColumnName("Title").HasMaxLength(80).IsRequired();
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");
            entity.HasIndex(e => e.StudentId);
            entity.HasOne<User>().WithMany().HasForeignKey(e => e.StudentId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.Module).WithMany().HasForeignKey(e => e.ModuleId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EssayReview>(entity =>
        {
            entity.ToTable("EssayReviews");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UserId).HasColumnName("UserId");
            entity.Property(e => e.Theme).HasColumnName("Theme").HasMaxLength(200).IsRequired();
            entity.Property(e => e.Text).HasColumnName("Text");
            entity.Property(e => e.Source).HasColumnName("Source").HasMaxLength(10);
            entity.Property(e => e.Status).HasColumnName("Status").HasMaxLength(12);
            entity.Property(e => e.ResultJson).HasColumnName("ResultJson");
            entity.Property(e => e.Error).HasColumnName("Error").HasMaxLength(200);
            entity.Property(e => e.CompletedAt).HasColumnName("CompletedAt");
            entity.Property(e => e.DeletedAt).HasColumnName("DeletedAt");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");
            entity.HasIndex(e => new { e.UserId, e.CreatedAt });
            entity.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DeviceToken>(entity =>
        {
            entity.ToTable("DeviceTokens");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id");
            entity.Property(e => e.UserId).HasColumnName("UserId");
            entity.Property(e => e.Token).HasColumnName("Token").HasMaxLength(200).IsRequired();
            entity.Property(e => e.Platform).HasColumnName("Platform").HasMaxLength(10);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt");
            entity.Property(e => e.UpdatedAt).HasColumnName("UpdatedAt");
            entity.HasIndex(e => e.Token).IsUnique();
            entity.HasIndex(e => e.UserId);
            entity.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        ConfigureSharedStores(modelBuilder);

        modelBuilder.Entity<StudentDailyUsage>(entity =>
        {
            entity.ToTable("StudentDailyUsage");
            entity.HasKey(e => new { e.UserId, e.Day });
            entity.Property(e => e.UserId).HasColumnName("UserId");
            entity.Property(e => e.Day).HasColumnName("Day");
            entity.Property(e => e.Messages).HasColumnName("Messages");
            entity.Property(e => e.Transcriptions).HasColumnName("Transcriptions");
            entity.Property(e => e.Decks).HasColumnName("Decks");
            entity.Property(e => e.Uploads).HasColumnName("Uploads");
            entity.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// "ChatHistory", "QuizAttemptAnswers" and "WorkerJobs": written and read with plain SQL by
    /// tutoria-api and tutoria-worker (and Data/PostgresStores, PostgresChatHistory here), so
    /// column names and types must stay exactly as the migration that created them
    /// (Migrations/SharedStoresSql.cs).
    /// </summary>
    private static void ConfigureSharedStores(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ChatHistoryEntry>(entity =>
        {
            entity.ToTable("ChatHistory");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id").UseIdentityByDefaultColumn();
            entity.Property(e => e.ConversationId).HasColumnName("ConversationId").HasMaxLength(200).IsRequired();
            entity.Property(e => e.Ts).HasColumnName("Ts");
            entity.Property(e => e.MessageId).HasColumnName("MessageId").HasMaxLength(64).IsRequired();
            entity.Property(e => e.StudentId).HasColumnName("StudentId").HasDefaultValue(0);
            entity.Property(e => e.ModuleId).HasColumnName("ModuleId").HasDefaultValue(0);
            entity.Property(e => e.Question).HasColumnName("Question").HasColumnType("text").HasDefaultValue("");
            entity.Property(e => e.Response).HasColumnName("Response").HasColumnType("text").HasDefaultValue("");
            entity.Property(e => e.ModelUsed).HasColumnName("ModelUsed").HasMaxLength(200);
            entity.Property(e => e.Provider).HasColumnName("Provider").HasMaxLength(100);
            entity.Property(e => e.HasFile).HasColumnName("HasFile").HasDefaultValue(false);
            entity.Property(e => e.FileName).HasColumnName("FileName").HasColumnType("text");
            entity.Property(e => e.TokenCount).HasColumnName("TokenCount");
            entity.Property(e => e.InputTokens).HasColumnName("InputTokens");
            entity.Property(e => e.OutputTokens).HasColumnName("OutputTokens");
            entity.Property(e => e.CachedTokens).HasColumnName("CachedTokens");
            entity.Property(e => e.ResponseTime).HasColumnName("ResponseTime");
            entity.Property(e => e.Matricula).HasColumnName("Matricula").HasMaxLength(100);
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt").HasDefaultValueSql("now()");
            entity.Property(e => e.ExpiresAt).HasColumnName("ExpiresAt");
            entity.HasIndex(e => new { e.ConversationId, e.Ts }).HasDatabaseName("IX_ChatHistory_Conversation");
            entity.HasIndex(e => new { e.StudentId, e.Ts }).HasDatabaseName("IX_ChatHistory_Student");
            entity.HasIndex(e => new { e.ModuleId, e.Ts }).HasDatabaseName("IX_ChatHistory_Module");
            entity.HasIndex(e => new { e.Provider, e.Ts }).HasDatabaseName("IX_ChatHistory_Provider");
            entity.HasIndex(e => e.ExpiresAt).HasDatabaseName("IX_ChatHistory_ExpiresAt");
        });

        modelBuilder.Entity<QuizAttemptAnswer>(entity =>
        {
            entity.ToTable("QuizAttemptAnswers");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id").UseIdentityByDefaultColumn();
            entity.Property(e => e.AttemptId).HasColumnName("AttemptId").HasMaxLength(64).IsRequired();
            entity.Property(e => e.ModuleId).HasColumnName("ModuleId");
            entity.Property(e => e.Ts).HasColumnName("Ts");
            entity.Property(e => e.StudentId).HasColumnName("StudentId").HasDefaultValue(0);
            entity.Property(e => e.QuizId).HasColumnName("QuizId");
            entity.Property(e => e.QuestionNumber).HasColumnName("QuestionNumber").HasDefaultValue(0);
            entity.Property(e => e.SelectedAnswer).HasColumnName("SelectedAnswer").HasColumnType("text").HasDefaultValue("");
            entity.Property(e => e.CorrectAnswer).HasColumnName("CorrectAnswer").HasColumnType("text").HasDefaultValue("");
            entity.Property(e => e.IsCorrect).HasColumnName("IsCorrect").HasDefaultValue(false);
            entity.Property(e => e.ConceptsCovered).HasColumnName("ConceptsCovered").HasColumnType("text").HasDefaultValue("");
            entity.Property(e => e.Difficulty).HasColumnName("Difficulty").HasMaxLength(30).HasDefaultValue("medium");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt").HasDefaultValueSql("now()");
            entity.Property(e => e.ExpiresAt).HasColumnName("ExpiresAt");
            entity.HasIndex(e => new { e.StudentId, e.Ts }).HasDatabaseName("IX_QuizAttemptAnswers_Student");
            entity.HasIndex(e => new { e.ModuleId, e.Ts }).HasDatabaseName("IX_QuizAttemptAnswers_Module");
            entity.HasIndex(e => e.ExpiresAt).HasDatabaseName("IX_QuizAttemptAnswers_ExpiresAt");
        });

        modelBuilder.Entity<WorkerJob>(entity =>
        {
            entity.ToTable("WorkerJobs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("Id").UseIdentityByDefaultColumn();
            entity.Property(e => e.Kind).HasColumnName("Kind").HasMaxLength(30).IsRequired();
            entity.Property(e => e.Payload).HasColumnName("Payload").HasColumnType("text");
            entity.Property(e => e.State).HasColumnName("State").HasMaxLength(20).HasDefaultValue("queued");
            entity.Property(e => e.Attempts).HasColumnName("Attempts").HasDefaultValue(0);
            entity.Property(e => e.AvailableAt).HasColumnName("AvailableAt").HasDefaultValueSql("now()");
            entity.Property(e => e.CreatedAt).HasColumnName("CreatedAt").HasDefaultValueSql("now()");
            entity.Property(e => e.ClaimedBy).HasColumnName("ClaimedBy").HasMaxLength(100);
            entity.Property(e => e.ClaimedAt).HasColumnName("ClaimedAt");
            entity.Property(e => e.LeaseUntil).HasColumnName("LeaseUntil");
            entity.Property(e => e.FinishedAt).HasColumnName("FinishedAt");
            entity.Property(e => e.LastError).HasColumnName("LastError").HasMaxLength(1000);
            entity.HasIndex(e => e.AvailableAt).HasDatabaseName("IX_WorkerJobs_Waiting")
                .HasFilter("\"State\" IN ('queued', 'processing')");
            entity.HasIndex(e => e.FinishedAt).HasDatabaseName("IX_WorkerJobs_Finished")
                .HasFilter("\"FinishedAt\" IS NOT NULL");
        });
    }
}
