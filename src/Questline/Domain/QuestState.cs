namespace Questline.Domain;

public enum CompletionResult { Completed, AlreadyCompleted, LevelLocked }

public record QuestState(
    int EnrollmentId,
    IReadOnlyList<LevelState> Levels,
    int TotalXp,
    IReadOnlyList<Level> EarnedBadges,
    int ProgressPercent,
    bool IsGraduated,
    int? DaysTaken);

public record LevelState(Level Level, bool IsUnlocked, bool BadgeEarned, IReadOnlyList<MissionState> Missions);

public record MissionState(Mission Mission, MissionStatus Status);
