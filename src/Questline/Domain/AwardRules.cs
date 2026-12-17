namespace Questline.Domain;

/// <summary>
/// Awards catalog and redemption rules. Total XP earned never goes down; spending comes out of AvailableXp.
/// Methods change the given entities in place and throw RuleViolationException, leaving them unchanged,
/// when a rule is broken.
/// </summary>
public static class AwardRules
{
    public const int MinCost = 1;
    public const int MaxCost = 10000;

    /// <summary>Total XP minus the cost of the Requested and Delivered redemptions; rejected ones are refunded.</summary>
    public static int AvailableXp(Enrollment enrollment) =>
        QuestRules.TotalXp(enrollment)
        - enrollment.Redemptions.Where(r => r.Status != RedemptionStatus.Rejected).Sum(r => r.XpCost);

    public static Award AddAward(Project project, string name, string description, string icon, int xpCost, int? stock)
    {
        var award = new Award { ProjectId = project.Id };
        UpdateAward(award, name, description, icon, xpCost, stock);
        project.Awards.Add(award);
        return award;
    }

    /// <summary>A new cost applies to later requests only: a redemption keeps the cost it was requested at.</summary>
    public static void UpdateAward(Award award, string name, string description, string icon, int xpCost, int? stock)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new RuleViolationException("An award needs a name.");
        if (xpCost is < MinCost or > MaxCost)
            throw new RuleViolationException($"An award must cost between {MinCost} and {MaxCost} XP.");
        if (stock < 0) throw new RuleViolationException("Stock can't be negative. Leave it empty for unlimited.");
        award.Name = name.Trim();
        award.Description = description.Trim();
        award.Icon = icon.Trim();
        award.XpCost = xpCost;
        award.Stock = stock;
    }

    /// <summary>Why the enrollment can't redeem the award now, or null when it can.</summary>
    public static string? WhyNotRedeemable(Enrollment enrollment, Award award)
    {
        if (!enrollment.Project!.AwardsEnabled) return "Awards are turned off for this project.";
        if (award.ProjectId != enrollment.ProjectId || !award.IsActive) return $"{award.Name} is no longer available.";
        var available = AvailableXp(enrollment);
        if (available < award.XpCost) return $"You need {award.XpCost - available} more XP for {award.Name}.";
        if (award.Stock == 0) return $"{award.Name} is out of stock.";
        return null;
    }

    /// <summary>Requests the award at its current cost and takes one unit of stock, when stock is set.</summary>
    public static Redemption Redeem(Enrollment enrollment, Award award, TimeProvider time)
    {
        if (WhyNotRedeemable(enrollment, award) is { } reason) throw new RuleViolationException(reason);
        var redemption = new Redemption
        {
            EnrollmentId = enrollment.Id, AwardId = award.Id, Award = award,
            XpCost = award.XpCost, Status = RedemptionStatus.Requested, RequestedAt = time.GetUtcNow(),
        };
        enrollment.Redemptions.Add(redemption);
        award.Stock--;
        return redemption;
    }

    public static void Deliver(Redemption redemption, string? note, TimeProvider time) =>
        Resolve(redemption, RedemptionStatus.Delivered, note, time);

    /// <summary>The XP is available again, since rejected redemptions don't count, and the unit goes back to stock.</summary>
    public static void Reject(Redemption redemption, string? note, TimeProvider time)
    {
        Resolve(redemption, RedemptionStatus.Rejected, note, time);
        redemption.Award!.Stock++;
    }

    private static void Resolve(Redemption redemption, RedemptionStatus status, string? note, TimeProvider time)
    {
        if (redemption.Status != RedemptionStatus.Requested)
            throw new RuleViolationException($"This request was already {redemption.Status.ToString().ToLowerInvariant()}.");
        redemption.Status = status;
        redemption.ResolvedAt = time.GetUtcNow();
        redemption.Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }
}
