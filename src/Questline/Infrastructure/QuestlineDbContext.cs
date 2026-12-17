using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Questline.Domain;

namespace Questline.Infrastructure;

public class QuestlineDbContext(DbContextOptions<QuestlineDbContext> options) : DbContext(options)
{
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Level> Levels => Set<Level>();
    public DbSet<Mission> Missions => Set<Mission>();
    public DbSet<QuizQuestion> QuizQuestions => Set<QuizQuestion>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Enrollment> Enrollments => Set<Enrollment>();
    public DbSet<MissionProgress> MissionProgress => Set<MissionProgress>();
    public DbSet<Award> Awards => Set<Award>();
    public DbSet<Redemption> Redemptions => Set<Redemption>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite cannot compare or order DateTimeOffset stored as text; store it as a sortable number.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Enrollment>().HasOne(e => e.Newcomer).WithMany().HasForeignKey(e => e.NewcomerId);
        modelBuilder.Entity<Enrollment>().HasOne(e => e.Buddy).WithMany().HasForeignKey(e => e.BuddyId);
        modelBuilder.Entity<MissionProgress>().HasIndex(p => new { p.EnrollmentId, p.MissionId }).IsUnique();
    }

    /// <summary>Loads an enrollment with everything the quest rules need.</summary>
    public Task<Enrollment?> LoadQuestAsync(int enrollmentId) =>
        Enrollments
            .Include(e => e.Newcomer)
            .Include(e => e.Project!).ThenInclude(p => p.Levels).ThenInclude(l => l.Missions)
            .Include(e => e.Progress)
            .Include(e => e.Redemptions)
            .AsSplitQuery()
            .SingleOrDefaultAsync(e => e.Id == enrollmentId);
}
