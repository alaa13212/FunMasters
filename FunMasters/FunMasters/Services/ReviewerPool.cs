using FunMasters.Data;
using Microsoft.EntityFrameworkCore;

namespace FunMasters.Services;

/// <summary>
/// The members Lucian can wait on for a verdict: those holding a seat in the rotation whose standing
/// obliges them to review. The reminder job chases them, "all verdicts in" fires when the last of
/// them delivers, and the verdicts panel tallies them - all through this one type, so the three can
/// never count differently. The only way to get a pool is <see cref="LoadAsync"/>, so nobody can
/// ask who is awaited of a list that skipped the seat rule.
/// </summary>
public sealed class ReviewerPool
{
    private readonly IReadOnlyList<ApplicationUser> _members;

    private ReviewerPool(IReadOnlyList<ApplicationUser> members) => _members = members;

    public static async Task<ReviewerPool> LoadAsync(ApplicationDbContext db, CancellationToken cancellationToken = default) =>
        new(await db.Users
            .AsNoTracking()
            .Where(u => u.CycleOrder > 0 && CouncilStatusRoles.MustReview.Contains(u.CouncilStatus))
            .ToListAsync(cancellationToken));

    /// <summary>The members Lucian waits on for this title: everyone in the pool who owes it a verdict.</summary>
    public IReadOnlyList<ApplicationUser> AwaitedOn(Suggestion game)
    {
        var cutoff = OffenceRules.Cutoff(game);
        return _members.Where(u => OffenceRules.OwesVerdict(u, cutoff)).ToList();
    }
}
