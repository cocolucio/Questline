namespace Questline.Domain;

/// <summary>A business rule refused the change; the message is meant for the user.</summary>
public class RuleViolationException(string message) : Exception(message);

/// <summary>
/// Project, level, mission and enrollment editing rules. Methods change the given entities in place
/// and throw RuleViolationException, leaving them unchanged, when a rule is broken.
/// </summary>
public static class ProjectRules
{
    public const int LevelCount = 5;
    public const int MinXp = 1;
    public const int MaxXp = 1000;
    public const int MinDueDays = 1;
    public const int MaxDueDays = 365;

    /// <summary>Deep copy of the template's levels, badges, missions and quiz questions under a new name.</summary>
    public static Project CreateFromTemplate(Project template, string name)
    {
        if (!template.IsTemplate) throw new RuleViolationException($"'{template.Name}' is not a template.");
        Require(name, "A project needs a name.");
        var project = new Project
        {
            Name = name.Trim(),
            Levels = template.Levels.Select(l => new Level
            {
                Order = l.Order, Title = l.Title, BadgeName = l.BadgeName, BadgeIcon = l.BadgeIcon,
                Missions = l.Missions.Select(m => new Mission
                {
                    Order = m.Order, Title = m.Title, Description = m.Description, Xp = m.Xp, ValidationType = m.ValidationType, DueDays = m.DueDays,
                    QuizQuestions = m.QuizQuestions.Select(q => new QuizQuestion
                    {
                        Order = q.Order, Text = q.Text, Options = [.. q.Options], CorrectOptionIndex = q.CorrectOptionIndex,
                    }).ToList(),
                }).ToList(),
            }).ToList(),
        };
        EnsureLevels(project);
        return project;
    }

    /// <summary>A project has exactly 5 levels, ordered 1 to 5, each with at least one mission.</summary>
    public static void EnsureLevels(Project project)
    {
        if (!project.Levels.Select(l => l.Order).Order().SequenceEqual(Enumerable.Range(1, LevelCount)))
            throw new RuleViolationException($"A project must have exactly {LevelCount} levels, ordered 1 to {LevelCount}.");
        if (project.Levels.Any(l => l.Missions.Count == 0))
            throw new RuleViolationException("Every level needs at least one mission.");
    }

    public static void UpdateLevel(Level level, string title, string badgeName, string badgeIcon)
    {
        Require(title, "A level needs a title.");
        Require(badgeName, "A badge needs a name.");
        Require(badgeIcon, "A badge needs an icon.");
        level.Title = title.Trim();
        level.BadgeName = badgeName.Trim();
        level.BadgeIcon = badgeIcon.Trim();
    }

    /// <summary>Adds the mission at the end of the level.</summary>
    public static Mission AddMission(Level level, string title, string description, int xp, ValidationType type, int? dueDays)
    {
        EnsureMission(title, xp, dueDays);
        var mission = new Mission
        {
            Order = level.Missions.Count == 0 ? 1 : level.Missions.Max(m => m.Order) + 1,
            Title = title.Trim(), Description = description.Trim(), Xp = xp, ValidationType = type, DueDays = dueDays,
        };
        level.Missions.Add(mission);
        return mission;
    }

    /// <summary>
    /// A changed XP or DueDays applies to every newcomer's total, since totals are computed from the missions
    /// (earned XP depends on the deadline). A null dueDays clears the deadline.
    /// </summary>
    public static void UpdateMission(Mission mission, string title, string description, int xp, ValidationType type, int? dueDays)
    {
        EnsureMission(title, xp, dueDays);
        mission.Title = title.Trim();
        mission.Description = description.Trim();
        mission.Xp = xp;
        mission.ValidationType = type;
        mission.DueDays = dueDays;
    }

    /// <summary>Moves the mission one place up (-1) or down (+1) within its level; does nothing at either end.</summary>
    public static void MoveMission(Level level, Mission mission, int direction)
    {
        var ordered = level.Missions.OrderBy(m => m.Order).ToList();
        var from = ordered.IndexOf(mission);
        var to = from + Math.Sign(direction);
        if (from < 0 || to < 0 || to >= ordered.Count) return;
        (ordered[from], ordered[to]) = (ordered[to], ordered[from]);
        Renumber(ordered);
    }

    /// <summary>
    /// Removes the mission from its level. A level keeps at least one mission: an empty level would count as
    /// complete and unlock the next one with nothing done. The mission's progress records go with it.
    /// </summary>
    public static void RemoveMission(Level level, Mission mission)
    {
        if (level.Missions.Count <= 1)
            throw new RuleViolationException("A level must keep at least one mission. Add another mission before deleting this one.");
        level.Missions.Remove(mission);
        Renumber(level.Missions.OrderBy(m => m.Order).ToList());
    }

    public static User NewNewcomer(string name, string gitHubUsername)
    {
        Require(name, "A newcomer needs a name.");
        Require(gitHubUsername, "A new newcomer needs a GitHub username.");
        return new User { Name = name.Trim(), Role = UserRole.Newcomer, GitHubUsername = gitHubUsername.Trim() };
    }

    /// <summary>An empty username clears it.</summary>
    public static void SetGitHubUsername(User user, string? gitHubUsername) =>
        user.GitHubUsername = string.IsNullOrWhiteSpace(gitHubUsername) ? null : gitHubUsername.Trim();

    /// <summary>Enrolls a newcomer with a buddy, starting now. A newcomer is enrolled in a project only once.</summary>
    public static Enrollment Enroll(
        User? newcomer, User? buddy, Project? project, IEnumerable<Enrollment> existingEnrollments, TimeProvider time)
    {
        if (newcomer is null) throw new RuleViolationException("Choose a newcomer.");
        if (buddy is null) throw new RuleViolationException("Choose a buddy.");
        if (project is null) throw new RuleViolationException("Choose a project.");
        if (newcomer.Role != UserRole.Newcomer) throw new RuleViolationException($"{newcomer.Name} is not a newcomer.");
        if (buddy.Role != UserRole.Buddy) throw new RuleViolationException($"{buddy.Name} is not a buddy.");
        if (project.IsTemplate) throw new RuleViolationException("Newcomers are enrolled in projects, not templates.");
        if (newcomer.Id != 0 && existingEnrollments.Any(e => e.NewcomerId == newcomer.Id && e.ProjectId == project.Id))
            throw new RuleViolationException($"{newcomer.Name} is already enrolled in {project.Name}.");

        return new Enrollment
        {
            Newcomer = newcomer, NewcomerId = newcomer.Id,
            Buddy = buddy, BuddyId = buddy.Id,
            Project = project, ProjectId = project.Id,
            StartedAt = time.GetUtcNow(),
        };
    }

    private static void EnsureMission(string title, int xp, int? dueDays)
    {
        Require(title, "A mission needs a title.");
        if (xp is < MinXp or > MaxXp) throw new RuleViolationException($"XP must be between {MinXp} and {MaxXp}.");
        if (dueDays is < MinDueDays or > MaxDueDays)
            throw new RuleViolationException(
                $"A deadline must be between {MinDueDays} and {MaxDueDays} days after the start. Leave it empty for no deadline.");
    }

    private static void Require(string? value, string message)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new RuleViolationException(message);
    }

    private static void Renumber(List<Mission> ordered)
    {
        for (var i = 0; i < ordered.Count; i++) ordered[i].Order = i + 1;
    }
}
