using System.Security.Claims;
using IoBuild.Api.Devices.Application.Internal.CommandServices;
using IoBuild.Api.Devices.Domain.Model;
using IoBuild.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace IoBuild.Api.Devices.Interfaces.REST;

public sealed record PushTokenRequest(string Token, string? Platform);
public sealed record UpdateAlertRequest(bool Enabled, double? Threshold);
public sealed record ActivateSceneResult(int DeviceId, string DeviceName, string DeviceType, string Status, string? Error);

/// <summary>Shared owner helpers for the To-Be experiment endpoints.</summary>
internal static class OwnerScope
{
    public static int SelfId(ClaimsPrincipal user) =>
        int.TryParse(user.FindFirst(ClaimTypes.Sid)?.Value, out var id) ? id : 0;

    public static bool IsOwner(ClaimsPrincipal user) =>
        string.Equals(user.FindFirst(ClaimTypes.Role)?.Value, "Owner", StringComparison.OrdinalIgnoreCase);

    // Same boundary as DevicesEndpoints.CanAccessDeviceAsync: owners reach devices of their units.
    public static async Task<List<Device>> DevicesAsync(IoBuildDbContext db, int ownerId, CancellationToken ct)
    {
        var unitIds = await db.UnitOwnerProjections.Where(u => u.OwnerUserId == ownerId).Select(u => u.UnitId).ToListAsync(ct);
        return await db.Devices.Where(d => d.UnitId.HasValue && unitIds.Contains(d.UnitId.Value)).ToListAsync(ct);
    }
}

/// <summary>TS09 / US15 / US16 (EC-03): configurable alerts and push notifications.</summary>
public static class AlertsEndpoints
{
    public static void MapAlertsEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/alerts").WithTags("Alerts & Notifications (EC-03)").RequireAuthorization();

        group.MapPut("/push-token", async (PushTokenRequest request, ClaimsPrincipal user, IoBuildDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Token) || request.Token.Length > 512) return Results.BadRequest(new { error = "token is required (max 512 chars)." });
            var userId = OwnerScope.SelfId(user);
            var row = await db.PushTokens.FindAsync([userId], ct);
            if (row is null) db.PushTokens.Add(row = new PushToken { UserId = userId });
            row.Token = request.Token;
            row.Platform = string.IsNullOrWhiteSpace(request.Platform) ? "android" : request.Platform;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).WithSummary("Register the FCM token of the user's device");

        group.MapGet("", async (ClaimsPrincipal user, IoBuildDbContext db, CancellationToken ct) =>
        {
            if (!OwnerScope.IsOwner(user)) return Results.Forbid();
            var ownerId = OwnerScope.SelfId(user);
            var saved = await db.OwnerAlerts.Where(a => a.OwnerId == ownerId).ToDictionaryAsync(a => a.Type, ct);
            return Results.Ok(AlertEvaluator.Types.Select(type => saved.TryGetValue(type, out var a)
                ? new { a.Type, a.Enabled, a.Threshold, a.LastTriggeredAt }
                : new { Type = type, Enabled = false, Threshold = (double?)null, LastTriggeredAt = (DateTimeOffset?)null }));
        }).WithSummary("List the two predefined alerts and their configuration (US15)");

        group.MapPut("/{type}", async (string type, UpdateAlertRequest request, ClaimsPrincipal user, IoBuildDbContext db, CancellationToken ct) =>
        {
            if (!OwnerScope.IsOwner(user)) return Results.Forbid();
            if (!AlertEvaluator.IsKnownType(type)) return Results.NotFound(new { error = $"Unknown alert type '{type}'." });
            if (type == AlertEvaluator.HighConsumption && request.Enabled && request.Threshold is not > 0)
                return Results.BadRequest(new { error = "threshold (kWh) must be greater than 0." });

            var ownerId = OwnerScope.SelfId(user);
            var alert = await db.OwnerAlerts.FirstOrDefaultAsync(a => a.OwnerId == ownerId && a.Type == type, ct);
            if (alert is null) db.OwnerAlerts.Add(alert = new OwnerAlert { OwnerId = ownerId, Type = type });
            alert.Enabled = request.Enabled;
            alert.Threshold = type == AlertEvaluator.HighConsumption ? request.Threshold : null;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { alert.Type, alert.Enabled, alert.Threshold });
        }).WithSummary("Enable/disable an alert and set its threshold (US15)");

        group.MapPost("/evaluate", async (ClaimsPrincipal user, IoBuildDbContext db, ILogger<OwnerAlert> logger, CancellationToken ct) =>
        {
            if (!OwnerScope.IsOwner(user)) return Results.Forbid();
            var ownerId = OwnerScope.SelfId(user);
            var now = DateTimeOffset.UtcNow;
            var devices = await OwnerScope.DevicesAsync(db, ownerId, ct);
            var ids = devices.Select(d => d.Id).ToList();
            var latest = await db.DeviceTelemetry.Where(t => ids.Contains(t.DeviceId))
                .GroupBy(t => t.DeviceId)
                .Select(g => g.OrderByDescending(t => t.OccurredAt).First())
                .ToListAsync(ct);
            var readings = latest.Select(t => new DeviceReading(t.DeviceId, devices.First(d => d.Id == t.DeviceId).Name, t.EnergyKwh, t.OccurredAt)).ToList();

            var notifications = new List<AlertNotification>();
            foreach (var alert in await db.OwnerAlerts.Where(a => a.OwnerId == ownerId).ToListAsync(ct))
            {
                var fired = AlertEvaluator.Evaluate(alert, readings, now);
                if (fired.Count == 0) continue;
                alert.LastTriggeredAt = now;
                notifications.AddRange(fired);
            }
            await db.SaveChangesAsync(ct);

            var token = await db.PushTokens.FindAsync([ownerId], ct);
            // ponytail: FCM delivery is logged, not sent; plug FirebaseAdmin here once the
            // project's service-account JSON is configured. Event alert_received is logged client-side.
            foreach (var n in notifications)
                logger.LogInformation("[FCM] to user {OwnerId} token={HasToken}: {Title} - {Body}", ownerId, token is not null, n.Title, n.Body);

            return Results.Ok(new { evaluatedAt = now, devicesEvaluated = readings.Count, pushTokenRegistered = token is not null, notifications });
        }).WithSummary("Evaluate the owner's alerts against latest telemetry and dispatch push notifications (TS09)");
    }
}

/// <summary>TS10 / US18 (EC-05): predefined scene templates.</summary>
public static class ScenesEndpoints
{
    public static void MapScenesEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/scenes").WithTags("Scenes (EC-05)");

        group.MapGet("/templates", () => Results.Ok(SceneTemplates.All.Select(t => new
        {
            t.Id,
            t.Name,
            t.Description,
            Actions = t.Actions.Select(a => new { a.DeviceType, a.Attribute, a.Value })
        }))).AllowAnonymous().WithSummary("List the three predefined scene templates");

        group.MapPost("/{templateId}/activate", async (string templateId, ClaimsPrincipal user, IoBuildDbContext db, DeviceCommandService commands, CancellationToken ct) =>
        {
            if (!OwnerScope.IsOwner(user)) return Results.Forbid();
            var template = SceneTemplates.Find(templateId);
            if (template is null) return Results.NotFound(new { error = $"Scene template '{templateId}' does not exist." });

            var ownerId = OwnerScope.SelfId(user);
            var role = user.FindFirst(ClaimTypes.Role)?.Value;
            var results = new List<ActivateSceneResult>();
            foreach (var device in await OwnerScope.DevicesAsync(db, ownerId, ct))
            {
                var actions = template.Actions.Where(a => a.DeviceType == device.Type).ToList();
                if (actions.Count == 0) continue;
                try
                {
                    foreach (var action in actions)
                        await commands.SendAuthorizedAsync(device.Id, ownerId, role, action.Attribute, action.Value, ct);
                    results.Add(new(device.Id, device.Name, device.Type, "applied", null));
                }
                catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or KeyNotFoundException or InvalidOperationException or HttpRequestException)
                {
                    results.Add(new(device.Id, device.Name, device.Type, "failed", ex.Message));
                }
            }
            return Results.Ok(new { templateId = template.Id, template.Name, results });
        }).RequireAuthorization().WithSummary("Apply a scene template to the owner's compatible devices");
    }
}
