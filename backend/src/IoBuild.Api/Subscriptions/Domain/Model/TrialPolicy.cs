namespace IoBuild.Api.Subscriptions.Domain.Model;

/// <summary>
/// EC-01 / TS08: 14-day free trial of the Professional plan, no automatic charge.
/// A trial lives as a subscription row with status "trial" and becomes
/// "trial_expired" once its end date passes.
/// </summary>
public static class TrialPolicy
{
    public const int TrialDays = 14;
    public const int EndingNoticeDays = 3;
    public const string TrialStatus = "trial";
    public const string ExpiredStatus = "trial_expired";
    public const string TrialPlanName = "Professional";

    // One trial per builder, ever; a builder already paying gets no trial.
    public static bool CanStart(IEnumerable<string> existingStatuses) =>
        !existingStatuses.Any(status => status is TrialStatus or ExpiredStatus or "active");

    public static Subscription Start(int builderId, int planId, DateTimeOffset now) => new()
    {
        BuilderId = builderId,
        PlanId = planId,
        Status = TrialStatus,
        StartDate = now,
        EndDate = now.AddDays(TrialDays)
    };

    // ponytail: expiry is applied lazily on read; add a scheduled sweep only if
    // something other than the trial endpoint needs the expired status in time.
    public static bool ExpireIfDue(Subscription trial, DateTimeOffset now)
    {
        if (trial.Status != TrialStatus || trial.EndDate is null || trial.EndDate > now) return false;
        trial.Status = ExpiredStatus;
        return true;
    }

    public static int DaysRemaining(Subscription trial, DateTimeOffset now) =>
        trial.Status != TrialStatus || trial.EndDate is null
            ? 0
            : Math.Max(0, (int)Math.Ceiling((trial.EndDate.Value - now).TotalDays));

    public static bool ShowEndingNotice(Subscription trial, DateTimeOffset now) =>
        trial.Status == TrialStatus && DaysRemaining(trial, now) <= EndingNoticeDays;
}
