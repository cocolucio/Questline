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
    bool AwardsEnabled);

public record LevelState(Level Level, bool IsUnlocked, bool BadgeEarned, IReadOnlyList<MissionState> Missions);

public record MissionState(Mission Mission, MissionStatus Status);
