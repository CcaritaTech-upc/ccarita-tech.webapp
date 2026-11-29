using System.Security.Claims;
using IoBuild.Api.Persistence;
using IoBuild.Api.Subscriptions.Domain.Model;
using Microsoft.EntityFrameworkCore;

namespace IoBuild.Api.Subscriptions.Interfaces.REST;

/// <summary>TS08 (EC-01): free trial lifecycle for builders.</summary>
public static class TrialEndpoints
{
    private static int SelfId(ClaimsPrincipal user) =>
        int.TryParse(user.FindFirst(ClaimTypes.Sid)?.Value, out var id) ? id : 0;

    private static bool IsBuilder(ClaimsPrincipal user) =>
        string.Equals(user.FindFirst(ClaimTypes.Role)?.Value, "Builder", StringComparison.OrdinalIgnoreCase);

    private static object ToResource(Subscription trial, DateTimeOffset now) => new
    {
        trial.Id,
        trial.BuilderId,
        trial.PlanId,
        trial.Status,
        trial.StartDate,
        trial.EndDate,
        DaysRemaining = TrialPolicy.DaysRemaining(trial, now),
        ShowEndingNotice = TrialPolicy.ShowEndingNotice(trial, now)
    };

    public static void MapTrialEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/subscriptions/trial").WithTags("Subscriptions - Free Trial (EC-01)");

        group.MapPost("", async (ClaimsPrincipal user, IoBuildDbContext db, CancellationToken ct) =>
        {
            if (!IsBuilder(user)) return Results.Forbid();
            var builderId = SelfId(user);
            var statuses = await db.Subscriptions.Where(s => s.BuilderId == builderId).Select(s => s.Status).ToListAsync(ct);
            if (!TrialPolicy.CanStart(statuses))
                return Results.Conflict(new { error = "Builder already used the free trial or has an active paid plan." });

            var plan = await db.Plans.FirstOrDefaultAsync(p => p.Name == TrialPolicy.TrialPlanName, ct);
            if (plan is null) return Results.NotFound(new { error = "Professional plan is not configured." });

            var now = DateTimeOffset.UtcNow;
            var trial = TrialPolicy.Start(builderId, plan.Id, now);
            db.Subscriptions.Add(trial);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/subscriptions/{trial.Id}", ToResource(trial, now));
        })
        .RequireAuthorization()
        .WithSummary("Start the 14-day Professional trial (US11)");

        group.MapGet("", async (ClaimsPrincipal user, IoBuildDbContext db, CancellationToken ct) =>
        {
            var builderId = SelfId(user);
            var trial = await db.Subscriptions
                .Where(s => s.BuilderId == builderId && (s.Status == TrialPolicy.TrialStatus || s.Status == TrialPolicy.ExpiredStatus))
                .OrderByDescending(s => s.Id)
                .FirstOrDefaultAsync(ct);
            if (trial is null) return Results.NotFound();

            var now = DateTimeOffset.UtcNow;
            if (TrialPolicy.ExpireIfDue(trial, now)) await db.SaveChangesAsync(ct);
            return Results.Ok(ToResource(trial, now));
        })
        .RequireAuthorization()
        .WithSummary("Trial status, days remaining and end-of-trial notice (US12)");
    }
}
