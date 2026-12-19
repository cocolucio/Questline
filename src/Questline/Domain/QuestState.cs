namespace Questline.Domain;

public enum CompletionResult { Completed, AlreadyCompleted, LevelLocked }

public record QuestState(
    int EnrollmentId,
    string NewcomerName,
    string ProjectName,
    IReadOnlyList<LevelState> Levels,
    int TotalXp,
    IReadOnlyList<Level> EarnedBadges,
    int ProgressPercent,
    bool IsGraduated,
    DateTimeOffset? GraduatedAt,
    int? DaysTaken,
    int AvailableXp,
    bool AwardsEnabled,
    bool DueDatesEnabled);

public record LevelState(Level Level, bool IsUnlocked, bool BadgeEarned, IReadOnlyList<MissionState> Missions);

/// <param name="DueDate">The newcomer's deadline for the mission, or null when it has none or due dates are off.</param>
/// <param name="Xp">The XP it earned when completed; otherwise the XP it would give if done today.</param>
public record MissionState(Mission Mission, MissionStatus Status, DateOnly? DueDate, bool IsOverdue, int Xp);
