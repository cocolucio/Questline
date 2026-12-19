using Questline.Domain;

namespace Questline.Tests;

public class DueDateRulesTests
{
    private static readonly DateTimeOffset Start = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly DueDate = new(2026, 3, 5);

    // Level 1: mission 1 (100 XP, due 3 days after start, quiz), mission 2 (100 XP, due 3 days, manual),
    // mission 3 (20 XP, no deadline). Level 2: mission 4 (100 XP, due 3 days).
    private static Enrollment NewEnrollment(bool dueDatesEnabled = true) => new()
    {
        Id = 7,
        Newcomer = new User(),
        StartedAt = Start,
        Project = new Project
        {
            DueDatesEnabled = dueDatesEnabled,
            Levels =
            [
                new Level
                {
                    Id = 1, Order = 1,
                    Missions =
                    [
                        new Mission { Id = 1, Order = 1, Xp = 100, DueDays = 3, ValidationType = ValidationType.Quiz },
                        new Mission { Id = 2, Order = 2, Xp = 100, DueDays = 3, ValidationType = ValidationType.Manual },
                        new Mission { Id = 3, Order = 3, Xp = 20, ValidationType = ValidationType.Quiz },
                    ],
                },
                new Level { Id = 2, Order = 2, Missions = [new Mission { Id = 4, Order = 1, Xp = 100, DueDays = 3 }] },
            ],
        },
    };

    private static Mission MissionOf(Enrollment e, int id) => QuestRules.Missions(e).Single(m => m.Id == id);

    private static void CompleteOn(Enrollment e, int missionId, DateTimeOffset at) =>
        e.Progress.Add(new MissionProgress { MissionId = missionId, Status = MissionStatus.Completed, CompletedAt = at });

    private static DateTimeOffset Utc(int day, int hour = 12, int minute = 0) => new(2026, 3, day, hour, minute, 0, TimeSpan.Zero);

    private static DateOnly Today(int day) => new(2026, 3, day);

    [Fact]
    public void Due_date_is_the_utc_start_date_plus_the_days_and_the_whole_due_date_is_on_time()
    {
        var e = NewEnrollment();
        Assert.Equal(DueDate, QuestRules.DueDate(e, MissionOf(e, 1)));

        CompleteOn(e, 1, Utc(5, 23, 59));
        Assert.Equal(100, QuestRules.EarnedXp(e, MissionOf(e, 1)));
    }

    [Fact]
    public void Start_date_is_taken_in_utc()
    {
        var e = NewEnrollment();
        e.StartedAt = new DateTimeOffset(2026, 3, 1, 22, 0, 0, TimeSpan.FromHours(-5)); // 2026-03-02 03:00 UTC
        Assert.Equal(DueDate, QuestRules.DueDate(e, MissionOf(e, 1)));
    }

    [Theory]
    [InlineData(4, 105)]
    [InlineData(3, 110)]
    [InlineData(-2, 125)] // 7 days early, capped at +25%
    [InlineData(6, 90)]
    [InlineData(7, 80)]
    [InlineData(14, 50)] // 9 days late, floored at -50%
    public void Xp_scales_with_the_days_early_or_late(int doneDay, int expected) =>
        Assert.Equal(expected, QuestRules.XpFor(100, DueDate, DueDate.AddDays(doneDay - 5)));

    [Fact]
    public void Xp_is_rounded_half_away_from_zero_and_never_below_1()
    {
        Assert.Equal(1, QuestRules.XpFor(1, DueDate, DueDate.AddDays(9)));
        Assert.Equal(16, QuestRules.XpFor(15, DueDate, DueDate.AddDays(-1)));
    }

    [Fact]
    public void Manual_mission_earns_by_its_submission_date_not_its_approval()
    {
        var e = NewEnrollment();
        e.Progress.Add(new MissionProgress
        {
            MissionId = 2, Status = MissionStatus.Completed, SubmittedAt = Utc(5), CompletedAt = Utc(9),
        });
        Assert.Equal(100, QuestRules.EarnedXp(e, MissionOf(e, 2)));

        e.Progress[0].SubmittedAt = Utc(6);
        Assert.Equal(90, QuestRules.EarnedXp(e, MissionOf(e, 2)));
    }

    [Fact]
    public void Unfinished_mission_past_its_due_date_is_overdue_until_completed()
    {
        var e = NewEnrollment();
        var mission = MissionOf(e, 1);
        Assert.False(QuestRules.IsOverdue(e, mission, Today(5)));
        Assert.True(QuestRules.IsOverdue(e, mission, Today(6)));

        CompleteOn(e, 1, Utc(7));
        Assert.False(QuestRules.IsOverdue(e, mission, Today(8)));
    }

    [Fact]
    public void Pending_manual_mission_submitted_on_time_is_not_overdue_but_one_submitted_late_is()
    {
        var e = NewEnrollment();
        var progress = new MissionProgress { MissionId = 2, Status = MissionStatus.PendingApproval, SubmittedAt = Utc(5) };
        e.Progress.Add(progress);
        Assert.False(QuestRules.IsOverdue(e, MissionOf(e, 2), Today(9)));

        progress.SubmittedAt = Utc(6);
        Assert.True(QuestRules.IsOverdue(e, MissionOf(e, 2), Today(9)));
    }

    [Fact]
    public void Missions_in_locked_levels_can_be_overdue_and_missions_without_days_never_are()
    {
        var e = NewEnrollment();
        Assert.True(QuestRules.IsOverdue(e, MissionOf(e, 4), Today(6)));
        Assert.False(QuestRules.IsOverdue(e, MissionOf(e, 3), Today(30)));
        Assert.Null(QuestRules.DueDate(e, MissionOf(e, 3)));
    }

    [Fact]
    public void With_the_switch_off_there_are_no_due_dates_and_xp_is_the_base_xp()
    {
        var e = NewEnrollment(dueDatesEnabled: false);
        CompleteOn(e, 1, Utc(20));
        CompleteOn(e, 3, Utc(20));

        Assert.All(QuestRules.Missions(e), m => Assert.Null(QuestRules.DueDate(e, m)));
        Assert.All(QuestRules.Missions(e), m => Assert.False(QuestRules.IsOverdue(e, m, Today(30))));
        Assert.Equal(120, QuestRules.TotalXp(e));
        var state = QuestRules.BuildState(e, new FixedTimeProvider(Utc(30)));
        Assert.False(state.DueDatesEnabled);
        Assert.All(state.Levels.SelectMany(l => l.Missions), m => Assert.Equal(m.Mission.Xp, m.Xp));
    }

    [Fact]
    public void Total_available_and_state_xp_use_earned_xp_when_the_switch_is_on()
    {
        var e = NewEnrollment();
        CompleteOn(e, 1, Utc(6)); // 1 day late: 90
        CompleteOn(e, 3, Utc(6)); // no deadline: 20
        e.Redemptions.Add(new Redemption { XpCost = 50, Status = RedemptionStatus.Requested });

        Assert.Equal(110, QuestRules.TotalXp(e));
        Assert.Equal(60, AwardRules.AvailableXp(e));

        var state = QuestRules.BuildState(e, new FixedTimeProvider(Utc(7)));
        Assert.True(state.DueDatesEnabled);
        Assert.Equal(110, state.TotalXp);
        Assert.Equal(60, state.AvailableXp);
        var missions = state.Levels.SelectMany(l => l.Missions).ToDictionary(m => m.Mission.Id);
        Assert.Equal((DueDate, false, 90), (missions[1].DueDate!.Value, missions[1].IsOverdue, missions[1].Xp));
        Assert.Equal((DueDate, true, 80), (missions[2].DueDate!.Value, missions[2].IsOverdue, missions[2].Xp)); // if done today, 2 days late
        Assert.Equal((null, false, 20), (missions[3].DueDate, missions[3].IsOverdue, missions[3].Xp));
    }
}
