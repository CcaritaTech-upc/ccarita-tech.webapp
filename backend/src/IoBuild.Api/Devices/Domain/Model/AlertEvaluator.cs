using IoBuild.Api.Devices.Domain.Model.Entities;

namespace IoBuild.Api.Devices.Domain.Model;

public sealed record DeviceReading(int DeviceId, string DeviceName, double EnergyKwh, DateTimeOffset OccurredAt);
public sealed record AlertNotification(string AlertType, int DeviceId, string Title, string Body);

/// <summary>
/// EC-03 / TS09: decides which alerts fire for an owner given the latest
/// reading of each device. Pure logic so it can be unit-tested.
/// </summary>
public static class AlertEvaluator
{
    public const string HighConsumption = "high_consumption";
    public const string DeviceOffline = "device_offline";
    public static readonly string[] Types = [HighConsumption, DeviceOffline];
    public static readonly TimeSpan OfflineAfter = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan Cooldown = TimeSpan.FromHours(1);

    public static bool IsKnownType(string type) => Types.Contains(type);

    // Devices that never reported are "waiting for first measurement" (US23),
    // not offline, so callers pass only devices that have at least one reading.
    public static IReadOnlyList<AlertNotification> Evaluate(OwnerAlert alert, IReadOnlyList<DeviceReading> latestReadings, DateTimeOffset now)
    {
        if (!alert.Enabled) return [];
        if (alert.LastTriggeredAt is { } last && now - last < Cooldown) return []; // avoid repeated pushes

        return alert.Type switch
        {
            HighConsumption when alert.Threshold is { } threshold => latestReadings
                .Where(r => r.EnergyKwh > threshold)
                .Select(r => new AlertNotification(HighConsumption, r.DeviceId, "Consumo elevado",
                    $"{r.DeviceName} registró {r.EnergyKwh:0.##} kWh (umbral {threshold:0.##} kWh)."))
                .ToList(),
            DeviceOffline => latestReadings
                .Where(r => now - r.OccurredAt > OfflineAfter)
                .Select(r => new AlertNotification(DeviceOffline, r.DeviceId, "Dispositivo desconectado",
                    $"{r.DeviceName} no envía señal desde {r.OccurredAt:HH:mm} UTC."))
                .ToList(),
            _ => []
        };
    }
}
