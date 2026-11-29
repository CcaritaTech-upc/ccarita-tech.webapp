namespace IoBuild.Api.Devices.Domain.Model.Entities;

/// <summary>EC-03 / US15: one row per owner and alert type.</summary>
public sealed class OwnerAlert
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public string Type { get; set; } = string.Empty;
    public double? Threshold { get; set; }
    public bool Enabled { get; set; }
    public DateTimeOffset? LastTriggeredAt { get; set; }
}

/// <summary>EC-03 / TS09: FCM registration token of a user's device.</summary>
public sealed class PushToken
{
    public int UserId { get; set; }
    public string Token { get; set; } = string.Empty;
    public string Platform { get; set; } = "android";
    public DateTimeOffset UpdatedAt { get; set; }
}
