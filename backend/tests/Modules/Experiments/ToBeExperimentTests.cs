using IoBuild.Api.Devices.Domain.Model;
using IoBuild.Api.Devices.Domain.Model.Entities;
using IoBuild.Api.Subscriptions.Domain.Model;

namespace IoBuild.Modules.Tests.Experiments;

public sealed class TrialPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void New_builder_gets_a_14_day_trial()
    {
        Assert.True(TrialPolicy.CanStart([]));
        var trial = TrialPolicy.Start(7, 2, Now);
        Assert.Equal("trial", trial.Status);
        Assert.Equal(Now.AddDays(14), trial.EndDate);
        Assert.Equal(14, TrialPolicy.DaysRemaining(trial, Now));
        Assert.False(TrialPolicy.ShowEndingNotice(trial, Now));
    }

    [Theory]
    [InlineData("trial")]
    [InlineData("trial_expired")]
    [InlineData("active")]
    public void Trial_is_refused_when_already_used_or_paying(string status) =>
        Assert.False(TrialPolicy.CanStart([status]));

    [Fact]
    public void Notice_shows_in_last_3_days_and_trial_expires_without_charge()
    {
        var trial = TrialPolicy.Start(7, 2, Now);
        Assert.True(TrialPolicy.ShowEndingNotice(trial, Now.AddDays(11)));
        Assert.True(TrialPolicy.ExpireIfDue(trial, Now.AddDays(14)));
        Assert.Equal("trial_expired", trial.Status);
        Assert.Equal(0, TrialPolicy.DaysRemaining(trial, Now.AddDays(14)));
        Assert.False(TrialPolicy.ExpireIfDue(trial, Now.AddDays(15)));
    }
}

public sealed class AlertEvaluatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
    private static readonly DeviceReading Fresh = new(1, "Aire sala", 3.5, Now.AddMinutes(-2));
    private static readonly DeviceReading Stale = new(2, "Luz cocina", 0.2, Now.AddMinutes(-30));

    [Fact]
    public void High_consumption_fires_only_above_threshold()
    {
        var alert = new OwnerAlert { Type = AlertEvaluator.HighConsumption, Enabled = true, Threshold = 3 };
        var fired = AlertEvaluator.Evaluate(alert, [Fresh, Stale], Now);
        Assert.Equal(1, Assert.Single(fired).DeviceId);
    }

    [Fact]
    public void Offline_fires_after_10_minutes_without_signal()
    {
        var alert = new OwnerAlert { Type = AlertEvaluator.DeviceOffline, Enabled = true };
        Assert.Equal(2, Assert.Single(AlertEvaluator.Evaluate(alert, [Fresh, Stale], Now)).DeviceId);
    }

    [Fact]
    public void Disabled_or_cooling_down_alerts_do_not_repeat()
    {
        var disabled = new OwnerAlert { Type = AlertEvaluator.DeviceOffline, Enabled = false };
        var recent = new OwnerAlert { Type = AlertEvaluator.DeviceOffline, Enabled = true, LastTriggeredAt = Now.AddMinutes(-20) };
        Assert.Empty(AlertEvaluator.Evaluate(disabled, [Stale], Now));
        Assert.Empty(AlertEvaluator.Evaluate(recent, [Stale], Now));
    }
}

public sealed class SceneTemplatesTests
{
    [Fact]
    public void Three_templates_exist_and_unknown_is_null()
    {
        Assert.Equal(["night", "saving", "away"], SceneTemplates.All.Select(t => t.Id));
        Assert.Null(SceneTemplates.Find("party"));
    }
}
