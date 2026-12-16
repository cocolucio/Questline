using Microsoft.EntityFrameworkCore;
using Questline.Domain;

namespace Questline.Infrastructure;

/// <summary>Enrolls newcomers in projects; the rules themselves are in ProjectRules.</summary>
public class EnrollmentService(IDbContextFactory<QuestlineDbContext> dbFactory, TimeProvider time)
{
    public async Task<List<Enrollment>> ListAsync(int projectId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Enrollments.Include(e => e.Newcomer).Include(e => e.Buddy)
            .Where(e => e.ProjectId == projectId)
            .OrderBy(e => e.Newcomer!.Name)
            .ToListAsync();
    }

    public async Task<List<User>> UsersAsync(UserRole role)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Users.Where(u => u.Role == role).OrderBy(u => u.Name).ToListAsync();
    }

    public async Task<int> EnrollAsync(int projectId, int? newcomerId, int? buddyId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var newcomer = newcomerId is { } id ? await db.Users.FindAsync(id) : null;
        return await EnrollAsync(db, projectId, newcomer, buddyId);
    }

    public async Task<int> EnrollNewAsync(int projectId, string name, string gitHubUsername, int? buddyId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await EnrollAsync(db, projectId, ProjectRules.NewNewcomer(name, gitHubUsername), buddyId);
    }

    public async Task SetGitHubUsernameAsync(int userId, string? gitHubUsername)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        ProjectRules.SetGitHubUsername(user, gitHubUsername);
        await db.SaveChangesAsync();
    }

    private async Task<int> EnrollAsync(QuestlineDbContext db, int projectId, User? newcomer, int? buddyId)
    {
        var buddy = buddyId is { } id ? await db.Users.FindAsync(id) : null;
        var project = await db.Projects.FindAsync(projectId);
        List<Enrollment> existing = newcomer is null ? [] : await db.Enrollments.Where(e => e.NewcomerId == newcomer.Id).ToListAsync();
        var enrollment = ProjectRules.Enroll(newcomer, buddy, project, existing, time);
        db.Add(enrollment);
        await db.SaveChangesAsync();
        return enrollment.Id;
    }
}
