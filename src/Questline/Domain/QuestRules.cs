namespace Questline.Domain;

/// <summary>
/// Unlock, XP, badge, progress and graduation rules. Pure functions over an enrollment
/// loaded with Newcomer, Project.Levels.Missions, Progress and Redemptions.
/// </summary>
public static class QuestRules
{
    public const int EarlyBonusPercentPerDay = 5;
    public const int MaxEarlyBonusPercent = 25;
    public const int LatePenaltyPercentPerDay = 10;
    public const int MaxLatePenaltyPercent = 50;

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

    /// <summary>
    /// Sum of the earned XP of completed missions. Computed, not stored: changing the due-dates switch or a
    /// mission's DueDays changes existing totals, as a changed XP does.
    /// </summary>
    public static int TotalXp(Enrollment enrollment) =>
        Missions(enrollment).Where(m => StatusOf(enrollment, m) == MissionStatus.Completed).Sum(m => EarnedXp(enrollment, m));

    /// <summary>UTC date of the start plus DueDays; null when the switch is off or the mission has no deadline.</summary>
    public static DateOnly? DueDate(Enrollment enrollment, Mission mission) =>
        enrollment.Project!.DueDatesEnabled && mission.DueDays is { } days ? UtcDate(enrollment.StartedAt).AddDays(days) : null;

    /// <summary>
    /// UTC date the mission was done: submitted for manual missions, so a slow review can't make it late;
    /// completed for the others (and for a manual mission completed without a submission).
    /// </summary>
    public static DateOnly? DoneOn(Enrollment enrollment, Mission mission)
    {
        var progress = enrollment.Progress.FirstOrDefault(p => p.MissionId == mission.Id);
        var at = mission.ValidationType == ValidationType.Manual ? progress?.SubmittedAt ?? progress?.CompletedAt : progress?.CompletedAt;
        return at is { } value ? UtcDate(value) : null;
    }

    /// <summary>Base XP scaled by the day it was done; base XP without a deadline. For a completed mission.</summary>
    public static int EarnedXp(Enrollment enrollment, Mission mission) =>
        ScaledXp(enrollment, mission, DoneOn(enrollment, mission));

    /// <summary>What the mission gives if done on today, or on the day it was already submitted.</summary>
    public static int XpIfDoneOn(Enrollment enrollment, Mission mission, DateOnly today) =>
        ScaledXp(enrollment, mission, DoneOn(enrollment, mission) ?? today);

    /// <summary>
    /// Base XP × (1 + 5% per day early, up to +25%) or × (1 − 10% per day late, down to −50%), rounded half away
    /// from zero, at least 1. Done any time on the due date is on time.
    /// </summary>
    public static int XpFor(int xp, DateOnly dueDate, DateOnly doneOn)
    {
        var daysEarly = dueDate.DayNumber - doneOn.DayNumber;
        var percent = daysEarly >= 0
            ? Math.Min(EarlyBonusPercentPerDay * daysEarly, MaxEarlyBonusPercent)
            : -Math.Min(LatePenaltyPercentPerDay * -daysEarly, MaxLatePenaltyPercent);
        var factor = 1 + percent / 100m;
        return Math.Max(1, (int)Math.Round(xp * factor, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// Past its due date, not completed and not submitted (still pending) on or before the due date.
    /// Missions in locked levels follow the same rule.
    /// </summary>
    public static bool IsOverdue(Enrollment enrollment, Mission mission, DateOnly today) =>
        DueDate(enrollment, mission) is { } due
        && StatusOf(enrollment, mission) != MissionStatus.Completed
        && today > due
        && !(DoneOn(enrollment, mission) is { } done && done <= due);

    private static int ScaledXp(Enrollment enrollment, Mission mission, DateOnly? doneOn) =>
        DueDate(enrollment, mission) is { } due && doneOn is { } done ? XpFor(mission.Xp, due, done) : mission.Xp;

    private static DateOnly UtcDate(DateTimeOffset at) => DateOnly.FromDateTime(at.UtcDateTime);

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

    public static QuestState BuildState(Enrollment enrollment, TimeProvider time)
    {
        var today = UtcDate(time.GetUtcNow());
        var levels = Levels(enrollment)
            .Select(l => new LevelState(
                l,
                IsLevelUnlocked(enrollment, l),
                IsBadgeEarned(enrollment, l),
                l.Missions.OrderBy(m => m.Order).Select(m => new MissionState(
                    m,
                    StatusOf(enrollment, m),
                    DueDate(enrollment, m),
                    IsOverdue(enrollment, m, today),
                    StatusOf(enrollment, m) == MissionStatus.Completed ? EarnedXp(enrollment, m) : XpIfDoneOn(enrollment, m, today))).ToList()))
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
            enrollment.Project.AwardsEnabled,
            enrollment.Project.DueDatesEnabled);
    }
}
