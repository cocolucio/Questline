using Questline.Domain;

namespace Questline.Tests;

public class QuestRulesTests
{
    private static readonly DateTimeOffset Start = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    // Level 1: missions 1 (10 XP), 2 (20 XP). Level 2: mission 3 (30 XP).
    private static Enrollment NewEnrollment()
    {
        var project = new Project
        {
            Levels =
            [
                new Level { Id = 1, Order = 1, Missions = [new Mission { Id = 1, Xp = 10 }, new Mission { Id = 2, Xp = 20 }] },
                new Level { Id = 2, Order = 2, Missions = [new Mission { Id = 3, Xp = 30 }] },
            ],
        };
        return new Enrollment { Id = 7, Newcomer = new User(), Project = project, StartedAt = Start };
    }

    private static void SetStatus(Enrollment e, int missionId, MissionStatus status) =>
        e.Progress.Add(new MissionProgress { MissionId = missionId, Status = status });

    private static Level LevelOf(Enrollment e, int order) => e.Project!.Levels.Single(l => l.Order == order);

    [Fact]
    public void Level_1_is_unlocked_from_the_start()
    {
        var e = NewEnrollment();
        Assert.True(QuestRules.IsLevelUnlocked(e, LevelOf(e, 1)));
        Assert.False(QuestRules.IsLevelUnlocked(e, LevelOf(e, 2)));
    }

    [Fact]
    public void Level_2_unlocks_only_when_every_level_1_mission_is_completed()
    {
        var e = NewEnrollment();
        SetStatus(e, 1, MissionStatus.Completed);
        SetStatus(e, 2, MissionStatus.PendingApproval);
        Assert.False(QuestRules.IsLevelUnlocked(e, LevelOf(e, 2)));

        e.Progress.Single(p => p.MissionId == 2).Status = MissionStatus.Completed;
        Assert.True(QuestRules.IsLevelUnlocked(e, LevelOf(e, 2)));
    }

    [Fact]
    public void Xp_counts_only_completed_missions()
    {
        var e = NewEnrollment();
        SetStatus(e, 1, MissionStatus.Completed);
        SetStatus(e, 2, MissionStatus.PendingApproval);
        Assert.Equal(10, QuestRules.TotalXp(e));
    }

    [Fact]
    public void Badge_is_earned_only_when_its_level_is_complete()
    {
        var e = NewEnrollment();
        SetStatus(e, 1, MissionStatus.Completed);
        Assert.False(QuestRules.IsBadgeEarned(e, LevelOf(e, 1)));

        SetStatus(e, 2, MissionStatus.Completed);
        Assert.True(QuestRules.IsBadgeEarned(e, LevelOf(e, 1)));
        Assert.False(QuestRules.IsBadgeEarned(e, LevelOf(e, 2)));
    }

    [Fact]
    public void Quest_state_reports_progress_and_graduation()
    {
        var e = NewEnrollment();
        SetStatus(e, 1, MissionStatus.Completed);
        var state = QuestRules.BuildState(e);
        Assert.Equal(33, state.ProgressPercent);
        Assert.False(state.IsGraduated);
        Assert.Null(state.DaysTaken);
        Assert.Equal([true, false], state.Levels.Select(l => l.IsUnlocked));
    }

    [Fact]
    public void Days_taken_is_at_least_one()
    {
        Assert.Equal(1, QuestRules.DaysTaken(Start, Start.AddHours(3)));
    }

    [Fact]
    public void Days_taken_counts_calendar_days()
    {
        var lateEvening = new DateTimeOffset(2026, 3, 2, 23, 0, 0, TimeSpan.Zero);
        Assert.Equal(1, QuestRules.DaysTaken(lateEvening, lateEvening.AddHours(2)));
        Assert.Equal(3, QuestRules.DaysTaken(Start, new DateTimeOffset(2026, 3, 5, 8, 0, 0, TimeSpan.Zero)));
    }
}
