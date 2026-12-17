namespace Questline.Domain;

/// <summary>
/// Unlock, XP, badge, progress and graduation rules. Pure functions over an enrollment
/// loaded with Newcomer, Project.Levels.Missions, Progress and Redemptions.
/// </summary>
public static class QuestRules
{
    public static IReadOnlyList<Level> Levels(Enrollment enrollment) =>
        enrollment.Project!.Levels.OrderBy(l => l.Order).ToList();

    public static IEnumerable<Mission> Missions(Enrollment enrollment) =>
        enrollment.Project!.Levels.SelectMany(l => l.Missions);

    public static MissionStatus StatusOf(Enrollment enrollment, Mission mission) =>
        enrollment.Progress.FirstOrDefault(p => p.MissionId == mission.Id)?.Status ?? MissionStatus.NotStarted;

    public static bool IsLevelComplete(Enrollment enrollment, Level level) =>
        level.Missions.All(m => StatusOf(enrollment, m) == MissionStatus.Completed);

    /// <summary>The first level is always unlocked; any other unlocks when the previous level is complete.</summary>
    public static bool IsLevelUnlocked(Enrollment enrollment, Level level)
    {
        var previous = Levels(enrollment).LastOrDefault(l => l.Order < level.Order);
        return previous is null || IsLevelComplete(enrollment, previous);
    }

    public static bool IsBadgeEarned(Enrollment enrollment, Level level) => IsLevelComplete(enrollment, level);

    public static int TotalXp(Enrollment enrollment) =>
        Missions(enrollment).Where(m => StatusOf(enrollment, m) == MissionStatus.Completed).Sum(m => m.Xp);

    public static int ProgressPercent(Enrollment enrollment)
    {
        var missions = Missions(enrollment).ToList();
        if (missions.Count == 0) return 0;
        var completed = missions.Count(m => StatusOf(enrollment, m) == MissionStatus.Completed);
        return completed * 100 / missions.Count;
    }

    public static bool IsGraduated(Enrollment enrollment)
    {
        var missions = Missions(enrollment).ToList();
        return missions.Count > 0 && missions.All(m => StatusOf(enrollment, m) == MissionStatus.Completed);
    }

    /// <summary>Calendar days (UTC dates) from start to graduation, minimum 1.</summary>
    public static int DaysTaken(DateTimeOffset startedAt, DateTimeOffset graduatedAt) =>
        Math.Max(1, DateOnly.FromDateTime(graduatedAt.UtcDateTime).DayNumber - DateOnly.FromDateTime(startedAt.UtcDateTime).DayNumber);

    /// <summary>
    /// Marks a mission Completed. Refuses missions in locked levels, is idempotent,
    /// and sets GraduatedAt when the last mission completes.
    /// </summary>
    public static CompletionResult Complete(Enrollment enrollment, int missionId, TimeProvider time)
    {
        var level = enrollment.Project!.Levels.Single(l => l.Missions.Any(m => m.Id == missionId));
        if (!IsLevelUnlocked(enrollment, level)) return CompletionResult.LevelLocked;

        var progress = enrollment.Progress.FirstOrDefault(p => p.MissionId == missionId);
        if (progress?.Status == MissionStatus.Completed) return CompletionResult.AlreadyCompleted;
        if (progress is null)
        {
            progress = new MissionProgress { EnrollmentId = enrollment.Id, MissionId = missionId };
            enrollment.Progress.Add(progress);
        }

        var now = time.GetUtcNow();
        progress.Status = MissionStatus.Completed;
        progress.CompletedAt = now;
        if (IsGraduated(enrollment)) enrollment.GraduatedAt ??= now;
        return CompletionResult.Completed;
    }

    public static QuestState BuildState(Enrollment enrollment)
    {
        var levels = Levels(enrollment)
            .Select(l => new LevelState(
                l,
                IsLevelUnlocked(enrollment, l),
                IsBadgeEarned(enrollment, l),
                l.Missions.OrderBy(m => m.Order).Select(m => new MissionState(m, StatusOf(enrollment, m))).ToList()))
            .ToList();

        return new QuestState(
            enrollment.Id,
            enrollment.Newcomer!.Name,
            enrollment.Project!.Name,
            levels,
            TotalXp(enrollment),
            levels.Where(l => l.BadgeEarned).Select(l => l.Level).ToList(),
            ProgressPercent(enrollment),
            IsGraduated(enrollment),
            enrollment.GraduatedAt,
            enrollment.GraduatedAt is { } graduatedAt ? DaysTaken(enrollment.StartedAt, graduatedAt) : null,
            AwardRules.AvailableXp(enrollment),
            enrollment.Project.AwardsEnabled);
    }
}
