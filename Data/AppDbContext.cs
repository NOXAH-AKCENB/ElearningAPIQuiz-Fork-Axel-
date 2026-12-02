using ElearningAPI.Models;
using ElearningAPI.Models.Epreuve;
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
    public DbSet<Subject> Subjects { get; set; }

    // NEW: Guest Epreuve Attempts
    public DbSet<GuestEpreuveAttempt> GuestEpreuveAttempts { get; set; }

    // PHASE 1 PWA : historique des épreuves consultées et favoris
    public DbSet<EpreuveView> EpreuveViews { get; set; }
    public DbSet<Favorite> Favorites { get; set; }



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

        base.OnModelCreating(modelBuilder);
    }
}
