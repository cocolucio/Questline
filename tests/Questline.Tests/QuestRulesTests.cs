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

    private static readonly FixedTimeProvider Clock = new(Start);

    private static Enrollment EnrollmentWith(params Level[] levels) =>
        new() { Id = 7, Newcomer = new User(), Project = new Project { Levels = [.. levels] }, StartedAt = Start };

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
        var state = QuestRules.BuildState(e, Clock);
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

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Five_level_chain_unlocks_exactly_the_next_level(int completedLevels)
    {
        // Level n holds a single mission with Id n.
        var e = EnrollmentWith([.. Enumerable.Range(1, 5).Select(n => new Level { Id = n, Order = n, Missions = [new Mission { Id = n, Xp = 10 }] })]);

        for (var n = 1; n <= completedLevels; n++)
            Assert.Equal(CompletionResult.Completed, QuestRules.Complete(e, n, Clock));

        var unlocked = Enumerable.Range(1, 5).Select(order => QuestRules.IsLevelUnlocked(e, LevelOf(e, order)));
        Assert.Equal(Enumerable.Range(1, 5).Select(order => order <= completedLevels + 1), unlocked);
    }

    [Fact]
    public void Level_after_a_partly_complete_level_stays_locked_down_the_chain()
    {
        var e = EnrollmentWith(
            new Level { Id = 1, Order = 1, Missions = [new Mission { Id = 1, Xp = 10 }] },
            new Level { Id = 2, Order = 2, Missions = [new Mission { Id = 2, Xp = 10 }, new Mission { Id = 3, Xp = 10 }] },
            new Level { Id = 3, Order = 3, Missions = [new Mission { Id = 4, Xp = 10 }] },
            new Level { Id = 4, Order = 4, Missions = [new Mission { Id = 5, Xp = 10 }] },
            new Level { Id = 5, Order = 5, Missions = [new Mission { Id = 6, Xp = 10 }] });
        QuestRules.Complete(e, 1, Clock);
        QuestRules.Complete(e, 2, Clock);

        var unlocked = Enumerable.Range(1, 5).Select(order => QuestRules.IsLevelUnlocked(e, LevelOf(e, order)));

        Assert.Equal([true, true, false, false, false], unlocked);
    }

    [Fact]
    public void Levels_held_out_of_order_unlock_by_order_and_are_listed_by_order()
    {
        var e = EnrollmentWith(
            new Level { Id = 3, Order = 3, Missions = [new Mission { Id = 3, Xp = 10 }] },
            new Level { Id = 1, Order = 1, Missions = [new Mission { Id = 1, Xp = 10 }] },
            new Level { Id = 2, Order = 2, Missions = [new Mission { Id = 2, Xp = 10 }] });
        Assert.True(QuestRules.IsLevelUnlocked(e, LevelOf(e, 1)));
        Assert.False(QuestRules.IsLevelUnlocked(e, LevelOf(e, 2)));
        Assert.False(QuestRules.IsLevelUnlocked(e, LevelOf(e, 3)));

        QuestRules.Complete(e, 1, Clock);
        var state = QuestRules.BuildState(e, Clock);

        Assert.Equal([1, 2, 3], state.Levels.Select(l => l.Level.Order));
        Assert.Equal([true, true, false], state.Levels.Select(l => l.IsUnlocked));
    }

    [Fact]
    public void Complete_refuses_a_mission_in_a_locked_level()
    {
        var e = NewEnrollment();
        QuestRules.Complete(e, 1, Clock);

        var result = QuestRules.Complete(e, 3, Clock);

        Assert.Equal(CompletionResult.LevelLocked, result);
        Assert.DoesNotContain(e.Progress, p => p.MissionId == 3);
        Assert.Single(e.Progress);
        Assert.Equal(10, QuestRules.TotalXp(e));
    }

    [Fact]
    public void Completing_an_already_completed_mission_is_refused_and_gives_no_xp()
    {
        var e = NewEnrollment();
        QuestRules.Complete(e, 1, Clock);

        var result = QuestRules.Complete(e, 1, Clock);

        Assert.Equal(CompletionResult.AlreadyCompleted, result);
        Assert.Single(e.Progress);
        Assert.Equal(10, QuestRules.TotalXp(e));
    }

    [Fact]
    public void Total_xp_is_zero_when_nothing_is_completed()
    {
        var e = NewEnrollment();
        Assert.Equal(0, QuestRules.TotalXp(e));
        Assert.Equal(0, QuestRules.BuildState(e, Clock).TotalXp);
    }

    [Fact]
    public void Total_xp_sums_completed_missions_across_levels()
    {
        var e = EnrollmentWith(
            new Level { Id = 1, Order = 1, Missions = [new Mission { Id = 1, Xp = 10 }, new Mission { Id = 2, Xp = 20 }] },
            new Level { Id = 2, Order = 2, Missions = [new Mission { Id = 3, Xp = 30 }, new Mission { Id = 4, Xp = 40 }] },
            new Level { Id = 3, Order = 3, Missions = [new Mission { Id = 5, Xp = 50 }] });

        foreach (var missionId in new[] { 1, 2, 3, 4 })
            Assert.Equal(CompletionResult.Completed, QuestRules.Complete(e, missionId, Clock));

        Assert.Equal(100, QuestRules.TotalXp(e));
        Assert.Equal(100, QuestRules.BuildState(e, Clock).TotalXp);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 33)]
    [InlineData(2, 66)]
    [InlineData(3, 100)]
    public void Progress_percent_rounds_down(int completed, int expected)
    {
        var e = NewEnrollment();
        for (var missionId = 1; missionId <= completed; missionId++)
            QuestRules.Complete(e, missionId, Clock);

        Assert.Equal(expected, QuestRules.ProgressPercent(e));
    }

    [Fact]
    public void Progress_percent_is_zero_for_a_project_without_missions()
    {
        Assert.Equal(0, QuestRules.ProgressPercent(EnrollmentWith()));
    }
}
