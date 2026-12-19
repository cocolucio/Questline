using Questline.Domain;

namespace Questline.Tests;

public class AwardRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly FixedTimeProvider Clock = new(Now);

    /// <summary>Project 1 with Awards on; missions of 100 + 300 XP, both completed: 400 XP.</summary>
    private static Enrollment NewEnrollment()
    {
        var project = new Project
        {
            Id = 1, AwardsEnabled = true,
            Levels = [new Level { Id = 1, Order = 1, Missions = [new Mission { Id = 1, Xp = 100 }, new Mission { Id = 2, Xp = 300 }] }],
        };
        var enrollment = new Enrollment { Id = 7, ProjectId = 1, Project = project, Newcomer = new User(), StartedAt = Now };
        enrollment.Progress.Add(new MissionProgress { MissionId = 1, Status = MissionStatus.Completed });
        enrollment.Progress.Add(new MissionProgress { MissionId = 2, Status = MissionStatus.Completed });
        return enrollment;
    }

    private static Award NewAward(int xpCost = 100, int? stock = null) =>
        new() { Id = 5, ProjectId = 1, Name = "Cap", XpCost = xpCost, Stock = stock };

    private static Redemption Redemption(int xpCost, RedemptionStatus status, Award? award = null) =>
        new() { XpCost = xpCost, Status = status, Award = award };

    [Fact]
    public void Requested_and_delivered_redemptions_come_out_of_available_xp_but_not_total_xp()
    {
        var e = NewEnrollment();
        e.Redemptions.Add(Redemption(100, RedemptionStatus.Requested));
        e.Redemptions.Add(Redemption(150, RedemptionStatus.Delivered));

        Assert.Equal(150, AwardRules.AvailableXp(e));
        Assert.Equal(400, QuestRules.TotalXp(e));
        var state = QuestRules.BuildState(e, TimeProvider.System);
        Assert.Equal(400, state.TotalXp);
        Assert.Equal(150, state.AvailableXp);
        Assert.True(state.AwardsEnabled);
        Assert.Equal(100, state.ProgressPercent);
        Assert.True(state.IsGraduated);
    }

    [Fact]
    public void A_rejected_redemption_does_not_count_against_available_xp()
    {
        var e = NewEnrollment();
        e.Redemptions.Add(Redemption(300, RedemptionStatus.Rejected));
        Assert.Equal(400, AwardRules.AvailableXp(e));
    }

    [Fact]
    public void Redeem_requests_the_award_at_its_current_cost_and_takes_one_from_stock()
    {
        var e = NewEnrollment();
        var award = NewAward(xpCost: 250, stock: 3);

        var redemption = AwardRules.Redeem(e, award, Clock);

        Assert.Equal(RedemptionStatus.Requested, redemption.Status);
        Assert.Equal(250, redemption.XpCost);
        Assert.Equal(5, redemption.AwardId);
        Assert.Equal(Now, redemption.RequestedAt);
        Assert.Null(redemption.ResolvedAt);
        Assert.Same(redemption, Assert.Single(e.Redemptions));
        Assert.Equal(2, award.Stock);
        Assert.Equal(150, AwardRules.AvailableXp(e));

        award.XpCost = 50;
        Assert.Equal(250, redemption.XpCost);
        Assert.Equal(150, AwardRules.AvailableXp(e));
    }

    [Fact]
    public void Redeem_leaves_unlimited_stock_unlimited()
    {
        var award = NewAward();
        AwardRules.Redeem(NewEnrollment(), award, Clock);
        Assert.Null(award.Stock);
    }

    [Fact]
    public void Redeem_is_refused_when_the_project_has_awards_off()
    {
        var e = NewEnrollment();
        e.Project!.AwardsEnabled = false;
        AssertRefused(e, NewAward(), "Awards are turned off for this project.");
    }

    [Fact]
    public void Redeem_is_refused_for_an_archived_award()
    {
        var award = NewAward();
        award.IsActive = false;
        AssertRefused(NewEnrollment(), award, "Cap is no longer available.");
    }

    [Fact]
    public void Redeem_is_refused_for_an_award_of_another_project()
    {
        var award = NewAward();
        award.ProjectId = 2;
        AssertRefused(NewEnrollment(), award, "Cap is no longer available.");
    }

    [Fact]
    public void Redeem_is_refused_when_available_xp_is_lower_than_the_cost()
    {
        var e = NewEnrollment();
        e.Redemptions.Add(Redemption(350, RedemptionStatus.Delivered));
        AssertRefused(e, NewAward(xpCost: 100), "You need 50 more XP for Cap.");
        Assert.Single(e.Redemptions);
    }

    [Fact]
    public void Redeem_is_refused_when_the_award_is_out_of_stock()
    {
        var award = NewAward(stock: 0);
        AssertRefused(NewEnrollment(), award, "Cap is out of stock.");
        Assert.Equal(0, award.Stock);
    }

    private static void AssertRefused(Enrollment e, Award award, string message)
    {
        var before = e.Redemptions.Count;
        var ex = Assert.Throws<RuleViolationException>(() => AwardRules.Redeem(e, award, Clock));
        Assert.Equal(message, ex.Message);
        Assert.Equal(message, AwardRules.WhyNotRedeemable(e, award));
        Assert.Equal(before, e.Redemptions.Count);
    }

    [Fact]
    public void Deliver_marks_a_requested_redemption_delivered_with_the_note()
    {
        var r = Redemption(100, RedemptionStatus.Requested, NewAward(stock: 2));
        AwardRules.Deliver(r, "  At the front desk. ", Clock);
        Assert.Equal(RedemptionStatus.Delivered, r.Status);
        Assert.Equal(Now, r.ResolvedAt);
        Assert.Equal("At the front desk.", r.Note);
        Assert.Equal(2, r.Award!.Stock);
    }

    [Fact]
    public void Reject_restores_stock_and_makes_the_xp_available_again()
    {
        var e = NewEnrollment();
        var award = NewAward(xpCost: 400, stock: 1);
        var r = AwardRules.Redeem(e, award, Clock);
        Assert.Equal(0, AwardRules.AvailableXp(e));

        AwardRules.Reject(r, "Out of sizes.", Clock);

        Assert.Equal(RedemptionStatus.Rejected, r.Status);
        Assert.Equal(Now, r.ResolvedAt);
        Assert.Equal("Out of sizes.", r.Note);
        Assert.Equal(1, award.Stock);
        Assert.Equal(400, AwardRules.AvailableXp(e));
    }

    [Fact]
    public void Reject_leaves_unlimited_stock_unlimited()
    {
        var r = Redemption(100, RedemptionStatus.Requested, NewAward());
        AwardRules.Reject(r, null, Clock);
        Assert.Null(r.Award!.Stock);
        Assert.Null(r.Note);
    }

    [Theory]
    [InlineData(RedemptionStatus.Delivered)]
    [InlineData(RedemptionStatus.Rejected)]
    public void Resolving_a_redemption_that_is_not_requested_is_refused(RedemptionStatus status)
    {
        var r = Redemption(100, status, NewAward(stock: 1));
        Assert.Throws<RuleViolationException>(() => AwardRules.Deliver(r, null, Clock));
        Assert.Throws<RuleViolationException>(() => AwardRules.Reject(r, null, Clock));
        Assert.Equal(status, r.Status);
        Assert.Null(r.ResolvedAt);
        Assert.Equal(1, r.Award!.Stock);
    }

    [Theory]
    [InlineData("", 100, null, "An award needs a name.")]
    [InlineData("Cap", AwardRules.MinCost - 1, null, "An award must cost between 1 and 10000 XP.")]
    [InlineData("Cap", AwardRules.MaxCost + 1, null, "An award must cost between 1 and 10000 XP.")]
    [InlineData("Cap", 100, -1, "Stock can't be negative. Leave it empty for unlimited.")]
    public void Invalid_awards_are_refused(string name, int xpCost, int? stock, string message)
    {
        var project = new Project { Id = 1 };
        var ex = Assert.Throws<RuleViolationException>(() => AwardRules.AddAward(project, name, "", "🧢", xpCost, stock));
        Assert.Equal(message, ex.Message);
        Assert.Empty(project.Awards);
    }

    [Fact]
    public void A_valid_award_is_added_trimmed()
    {
        var project = new Project { Id = 1 };
        var award = AwardRules.AddAward(project, " Cap ", " Logo cap ", " 🧢 ", AwardRules.MaxCost, 0);
        Assert.Same(award, Assert.Single(project.Awards));
        Assert.Equal(("Cap", "Logo cap", "🧢", AwardRules.MaxCost, (int?)0, true),
            (award.Name, award.Description, award.Icon, award.XpCost, award.Stock, award.IsActive));
    }
}
