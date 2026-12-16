using ElearningAPI.Models;
using ElearningAPI.Models.Billing;
using ElearningAPI.Models.Classes;
using ElearningAPI.Models.Groups;
using ElearningAPI.Models.Engagement;
using ElearningAPI.Models.Institutions;
using ElearningAPI.Models.Epreuve;
using ElearningAPI.Models.Exams;
using ElearningAPI.Models.Quiz;
using ElearningAPI.Models.School;
using ElearningAPI.Models.Score;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    // USERS
    public DbSet<User> Users { get; set; }
    public DbSet<Student> Students { get; set; }
    public DbSet<Admin> Admins { get; set; }
    public DbSet<RefreshToken> RefreshTokens { get; set; }

    // QUIZ
    public DbSet<Quizzes> Quizzes { get; set; }
    public DbSet<Question> Questions { get; set; }

    // SCORES
    public DbSet<Score> Scores { get; set; }
    public DbSet<GuestQuizAttempt> GuestQuizAttempts { get; set; }

    // EPREUVES
    public DbSet<Epreuve> Epreuves { get; set; }


    // PASSWORD RESET OTPS
    public DbSet<PasswordResetOtp> PasswordResetOtps { get; set; } = default!;


    // NEW: Dynamic Levels & Subjects
    public DbSet<Level> Levels { get; set; }
    public DbSet<Serie> Series { get; set; }
    public DbSet<StudentBadge> StudentBadges { get; set; }
    public DbSet<ExamEvent> ExamEvents { get; set; }
    public DbSet<PushSubscription> PushSubscriptions { get; set; }
    public DbSet<AppSetting> AppSettings { get; set; }
    public DbSet<SerieSubject> SerieSubjects { get; set; }
    public DbSet<Institution> Institutions { get; set; }
    public DbSet<InstitutionLevel> InstitutionLevels { get; set; }
    public DbSet<InstitutionAdmin> InstitutionAdmins { get; set; }
    public DbSet<SchoolAuditLog> SchoolAuditLogs { get; set; }
    public DbSet<TeacherClass> TeacherClasses { get; set; }
    public DbSet<ClassMember> ClassMembers { get; set; }
    public DbSet<Assignment> Assignments { get; set; }
    public DbSet<StudyGroup> StudyGroups { get; set; }
    public DbSet<GroupMember> GroupMembers { get; set; }
    public DbSet<GroupBan> GroupBans { get; set; }
    public DbSet<GroupActivity> GroupActivities { get; set; }
    public DbSet<GroupPost> GroupPosts { get; set; }
    public DbSet<GroupReport> GroupReports { get; set; }
    public DbSet<TeacherAccessLog> TeacherAccessLogs { get; set; }
    public DbSet<ContentView> ContentViews { get; set; }
    public DbSet<MockExam> MockExams { get; set; }
    public DbSet<MockExamPart> MockExamParts { get; set; }
    public DbSet<MockExamAttempt> MockExamAttempts { get; set; }
    public DbSet<MockExamPartResult> MockExamPartResults { get; set; }
    public DbSet<Subject> Subjects { get; set; }

    // NEW: Guest Epreuve Attempts
    public DbSet<GuestEpreuveAttempt> GuestEpreuveAttempts { get; set; }

    // PHASE 1 PWA : historique des épreuves consultées et favoris
    public DbSet<EpreuveView> EpreuveViews { get; set; }
    public DbSet<Favorite> Favorites { get; set; }

    // PHASE 2 : freemium par filière, abonnements, paiements, parrainage
    public DbSet<ResourceAccess> ResourceAccesses { get; set; }
    public DbSet<SubscriptionPlan> SubscriptionPlans { get; set; }
    public DbSet<Subscription> Subscriptions { get; set; }
    public DbSet<Payment> Payments { get; set; }
    public DbSet<ReferralReward> ReferralRewards { get; set; }
    public DbSet<QuestionAttempt> QuestionAttempts { get; set; }

    // PHASE 4 : chapitres du programme et fiches de cours
    public DbSet<Chapter> Chapters { get; set; }
    public DbSet<Lesson> Lessons { get; set; }
    public DbSet<LessonMedia> LessonMedia { get; set; }
    public DbSet<ChapterActivity> ChapterActivities { get; set; }
    public DbSet<LessonCompletion> LessonCompletions { get; set; }



    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Convert List<string> Options to JSON
        modelBuilder.Entity<Question>()
            .Property(q => q.Options)
            .HasConversion(
                v => JsonSerializer.Serialize(v, (JsonSerializerOptions)null),
                v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions)null)
            );

        modelBuilder.Entity<EpreuveView>()
            .HasIndex(v => new { v.UserId, v.ViewedAt });

        modelBuilder.Entity<Favorite>()
            .HasIndex(f => new { f.UserId, f.ItemType, f.ItemId })
            .IsUnique();

        // PHASE 2 : lien corrigé -> sujet (un seul corrigé par sujet)
        modelBuilder.Entity<Epreuve>()
            .HasOne(e => e.Sujet)
            .WithMany()
            .HasForeignKey(e => e.SujetId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Epreuve>()
            .HasIndex(e => e.SujetId)
            .IsUnique()
            .HasFilter("[SujetId] IS NOT NULL");

        modelBuilder.Entity<Student>()
            .HasIndex(s => s.ReferralCode)
            .IsUnique()
            .HasFilter("[ReferralCode] IS NOT NULL");

        modelBuilder.Entity<ResourceAccess>()
            .HasIndex(a => new { a.UserId, a.ItemType, a.ItemId })
            .IsUnique();

        modelBuilder.Entity<QuestionAttempt>(e =>
        {
            e.HasIndex(a => new { a.StudentId, a.QuestionId, a.AnsweredAt });
            e.Property(a => a.Source).HasMaxLength(16);
            e.Property(a => a.Answer).HasMaxLength(2000);
        });

        // Chapitres : Restrict sur matière/niveau (évite les chemins de cascade multiples sous SQL Server ;
        // les contrôleurs de suppression retirent les chapitres au préalable). Un quiz perd son chapitre
        // à la suppression de celui-ci ; les fiches disparaissent avec leur chapitre.
        modelBuilder.Entity<Chapter>(e =>
        {
            e.Property(c => c.Name).HasMaxLength(150);
            e.Property(c => c.Description).HasMaxLength(500);
            e.HasOne(c => c.Subject).WithMany().HasForeignKey(c => c.SubjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Level).WithMany().HasForeignKey(c => c.LevelId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(c => new { c.LevelId, c.SubjectId, c.Order });
            e.HasIndex(c => new { c.LevelId, c.SubjectId, c.SerieId, c.Name }).IsUnique();
            e.HasOne(c => c.Serie).WithMany().HasForeignKey(c => c.SerieId).OnDelete(DeleteBehavior.Restrict);
        });
        // Séries : supprimées avec leur classe ; les contrôleurs détachent d'abord les contenus et les élèves
        // (Restrict partout ailleurs, pour éviter les chemins de cascade multiples sous SQL Server).
        modelBuilder.Entity<Serie>(e =>
        {
            e.Property(s => s.Name).HasMaxLength(50);
            e.Property(s => s.Description).HasMaxLength(300);
            e.HasOne(s => s.Level).WithMany().HasForeignKey(s => s.LevelId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(s => new { s.LevelId, s.Name }).IsUnique();
        });
        modelBuilder.Entity<SerieSubject>(e =>
        {
            e.HasKey(x => new { x.SerieId, x.SubjectId });
            e.HasOne(x => x.Serie).WithMany().HasForeignKey(x => x.SerieId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Subject).WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Institution>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(150);
            e.HasIndex(x => x.Name).IsUnique();
            e.HasIndex(x => x.JoinCode).IsUnique();
        });
        modelBuilder.Entity<InstitutionLevel>(e =>
        {
            e.HasKey(x => new { x.InstitutionId, x.LevelId });
            e.HasOne(x => x.Institution).WithMany(i => i.Levels).HasForeignKey(x => x.InstitutionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Level).WithMany().HasForeignKey(x => x.LevelId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ContentView>(e =>
        {
            e.Property(x => x.Type).HasMaxLength(16);
            e.HasIndex(x => new { x.Type, x.ItemId });
            e.HasIndex(x => x.ViewedAt);
        });
        modelBuilder.Entity<InstitutionAdmin>(e =>
        {
            e.HasOne(x => x.Institution).WithMany().HasForeignKey(x => x.InstitutionId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.InstitutionId);
        });
        modelBuilder.Entity<Student>().HasIndex(s => s.InstitutionId);
        modelBuilder.Entity<Student>().Property(s => s.Language).HasMaxLength(2).HasDefaultValue("fr");
        modelBuilder.Entity<Level>().Property(l => l.System).HasMaxLength(2).HasDefaultValue(Level.SystemFr);
        modelBuilder.Entity<Subject>().Property(s => s.System).HasMaxLength(2).HasDefaultValue("");
        modelBuilder.Entity<MockExam>().Property(e => e.MinPasses).HasDefaultValue(4);
        modelBuilder.Entity<StudentBadge>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(40);
            e.HasIndex(x => new { x.StudentId, x.Code }).IsUnique();
        });
        modelBuilder.Entity<ExamEvent>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(150);
            e.HasOne(x => x.Level).WithMany().HasForeignKey(x => x.LevelId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.Date);
        });
        modelBuilder.Entity<PushSubscription>(e =>
        {
            e.Property(x => x.Endpoint).HasMaxLength(500);
            e.Property(x => x.P256dh).HasMaxLength(200);
            e.Property(x => x.Auth).HasMaxLength(100);
            e.HasIndex(x => x.Endpoint).IsUnique();
            e.HasIndex(x => x.UserId);
        });
        modelBuilder.Entity<AppSetting>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(80);
        });
        // Examens blancs : Restrict sur niveau/série/quiz (pas de cascade multiple sous SQL Server) ;
        // les contrôleurs de suppression retirent les examens au préalable.
        modelBuilder.Entity<MockExam>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(150);
            e.Property(x => x.Description).HasMaxLength(500);
            e.HasOne(x => x.Level).WithMany().HasForeignKey(x => x.LevelId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Serie).WithMany().HasForeignKey(x => x.SerieId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.LevelId, x.SerieId, x.Title }).IsUnique();
        });
        modelBuilder.Entity<MockExamPart>(e =>
        {
            e.HasOne(x => x.MockExam).WithMany(x => x.Parts).HasForeignKey(x => x.MockExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Quiz).WithMany().HasForeignKey(x => x.QuizId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.MockExamId, x.QuizId }).IsUnique();
        });
        modelBuilder.Entity<MockExamAttempt>(e =>
        {
            e.HasOne(x => x.MockExam).WithMany().HasForeignKey(x => x.MockExamId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.StudentId, x.MockExamId, x.StartedAt });
        });
        modelBuilder.Entity<MockExamPartResult>(e =>
        {
            e.HasOne(x => x.Attempt).WithMany(x => x.Results).HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Part).WithMany().HasForeignKey(x => x.PartId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.AttemptId, x.PartId }).IsUnique();
        });
        modelBuilder.Entity<Quizzes>().HasOne(q => q.Serie).WithMany().HasForeignKey(q => q.SerieId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Epreuve>().HasOne(x => x.Serie).WithMany().HasForeignKey(x => x.SerieId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Student>().HasOne<Serie>().WithMany().HasForeignKey(s => s.SerieId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Lesson>(e =>
        {
            e.Property(l => l.Title).HasMaxLength(200);
            e.HasOne(l => l.Chapter).WithMany(c => c.Lessons).HasForeignKey(l => l.ChapterId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(l => new { l.ChapterId, l.Order });
        });
        modelBuilder.Entity<ChapterActivity>(e =>
        {
            e.Property(a => a.Kind).HasMaxLength(10);
            e.HasOne(a => a.Chapter).WithMany(c => c.Activities).HasForeignKey(a => a.ChapterId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(a => a.Lesson).WithMany().HasForeignKey(a => a.LessonId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(a => a.Quiz).WithMany().HasForeignKey(a => a.QuizId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(a => new { a.ChapterId, a.Order });
            e.HasIndex(a => a.QuizId);
        });
        modelBuilder.Entity<LessonCompletion>(e =>
        {
            e.HasKey(c => new { c.StudentId, c.LessonId });
            e.HasOne(c => c.Lesson).WithMany().HasForeignKey(c => c.LessonId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(c => new { c.StudentId, c.CompletedAt });
        });
        modelBuilder.Entity<LessonMedia>(e =>
        {
            e.Property(m => m.Title).HasMaxLength(200);
            e.Property(m => m.Kind).HasMaxLength(10);
            e.HasOne(m => m.Lesson).WithMany(l => l.Media).HasForeignKey(m => m.LessonId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(m => new { m.LessonId, m.Order });
        });
        modelBuilder.Entity<TeacherClass>(e =>
        {
            e.HasOne(c => c.Teacher).WithMany().HasForeignKey(c => c.TeacherId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(c => c.JoinCode).IsUnique();
            e.HasIndex(c => c.TeacherId);
        });
        modelBuilder.Entity<ClassMember>(e =>
        {
            e.HasKey(m => new { m.ClassId, m.StudentId });
            e.HasOne(m => m.Class).WithMany(c => c.Members).HasForeignKey(m => m.ClassId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(m => m.Student).WithMany().HasForeignKey(m => m.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(m => m.StudentId);
        });
        modelBuilder.Entity<Assignment>(e =>
        {
            e.HasOne(a => a.Class).WithMany(c => c.Assignments).HasForeignKey(a => a.ClassId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(a => a.Quiz).WithMany().HasForeignKey(a => a.QuizId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(a => new { a.ClassId, a.CreatedAt });
        });
        modelBuilder.Entity<StudyGroup>(e =>
        {
            e.HasOne(g => g.Owner).WithMany().HasForeignKey(g => g.OwnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(g => g.JoinCode).IsUnique();
            e.HasIndex(g => g.OwnerId);
        });
        modelBuilder.Entity<GroupMember>(e =>
        {
            e.HasKey(m => new { m.GroupId, m.StudentId });
            e.HasOne(m => m.Group).WithMany(g => g.Members).HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(m => m.Student).WithMany().HasForeignKey(m => m.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(m => m.StudentId);
        });
        modelBuilder.Entity<GroupBan>(e =>
        {
            e.HasKey(b => new { b.GroupId, b.StudentId });
            e.HasOne(b => b.Group).WithMany().HasForeignKey(b => b.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(b => b.Student).WithMany().HasForeignKey(b => b.StudentId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<GroupActivity>(e =>
        {
            e.HasOne(a => a.Group).WithMany(g => g.Activities).HasForeignKey(a => a.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(a => a.Quiz).WithMany().HasForeignKey(a => a.QuizId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(a => new { a.GroupId, a.CreatedAt });
        });
        modelBuilder.Entity<GroupPost>(e =>
        {
            e.HasOne(p => p.Group).WithMany(g => g.Posts).HasForeignKey(p => p.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(p => p.Author).WithMany().HasForeignKey(p => p.AuthorId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(p => new { p.GroupId, p.CreatedAt });
        });
        modelBuilder.Entity<GroupReport>(e =>
        {
            e.HasOne(r => r.Post).WithMany(p => p.Reports).HasForeignKey(r => r.PostId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(r => new { r.PostId, r.ReporterId }).IsUnique();
            e.HasIndex(r => r.ResolvedAt);
        });
        modelBuilder.Entity<TeacherAccessLog>(e => e.HasIndex(l => new { l.ClassId, l.At }));
        modelBuilder.Entity<Quizzes>().HasIndex(q => q.OwnerTeacherId);
        modelBuilder.Entity<Quizzes>()
            .HasOne(q => q.Chapter).WithMany().HasForeignKey(q => q.ChapterId).OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Subscription>()
            .HasIndex(s => new { s.UserId, s.LevelId, s.EndsAt });

        modelBuilder.Entity<Payment>()
            .HasIndex(p => p.TransId);
        modelBuilder.Entity<Payment>()
            .HasIndex(p => new { p.UserId, p.CreatedAt });

        modelBuilder.Entity<ReferralReward>()
            .HasIndex(r => new { r.FilleulId, r.Type })
            .IsUnique();

        modelBuilder.Entity<SubscriptionPlan>().HasData(
            new SubscriptionPlan { Id = Guid.Parse("8f1c2a10-0000-4000-8000-000000000001"), Name = "Pass Mensuel", Description = "30 jours d'accès illimité à ta filière", DurationDays = 30, Price = 1000, Order = 1 },
            new SubscriptionPlan { Id = Guid.Parse("8f1c2a10-0000-4000-8000-000000000002"), Name = "Pass Trimestriel", Description = "90 jours d'accès illimité à ta filière", DurationDays = 90, Price = 2500, Order = 2 },
            new SubscriptionPlan { Id = Guid.Parse("8f1c2a10-0000-4000-8000-000000000003"), Name = "Pass Annuel / Examen", Description = "365 jours pour préparer ton examen sereinement", DurationDays = 365, Price = 7500, Order = 3 });

        base.OnModelCreating(modelBuilder);
    }
}
