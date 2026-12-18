using System.Security.Claims;
using FunMasters.Data;
using FunMasters.Shared;
using FunMasters.Shared.DTOs;
using FunMasters.Shared.Services;
using Microsoft.EntityFrameworkCore;

namespace FunMasters.Services;

public class RatingService(
    ApplicationDbContext db,
    AvatarStorage avatarStorage,
    GameCoverStorage coverStorage,
    LucianGalade lucianGalade,
    IHttpContextAccessor httpContextAccessor) : IRatingApiService
{
    public async Task<VerdictDocketDto> GetVerdictDocketAsync()
    {
        var userId = GetCurrentUserId();
        ApplicationUser user = (await db.Users.FindAsync(userId))!;

        var unrated = await OffenceRules.TitlesOpenToJudge(db, user)
            .Include(s => s.SuggestedBy)
            .Include(s => s.Ratings)
            .OrderByDescending(s => s.FinishedAtUtc)
            .ToListAsync();

        if (unrated.Count == 0)
            return new VerdictDocketDto();

        var pool = await ReviewerPool.LoadAsync(db);
        var switches = await VerdictReminders.Switches.LoadAsync(lucianGalade);
        var now = FunMastersTime.UtcNow;

        var entries = unrated.Select(game =>
        {
            var awaited = pool.AwaitedOn(game).Select(u => u.Id).ToHashSet();
            var awaitsYou = awaited.Contains(userId);

            return new DocketEntryDto
            {
                Game = MapToDto(game),
                VerdictsAwaited = awaited.Count,
                VerdictsDelivered = game.Ratings.Count(r => awaited.Contains(r.RaterId)),
                AwaitsYou = awaitsYou,
                NextReminderAtUtc = awaitsYou
                    ? VerdictReminders.NextNamingUtc(game.FinishedAtUtc!.Value, now, switches)
                    : null
            };
        }).ToList();

        return new VerdictDocketDto
        {
            Entries = entries,
            LucianRemarks = LucianRemarks.ForDocket(entries.Count)
        };
    }

    public async Task<List<UserRatingDto>> GetMyRatingsAsync()
    {
        var userId = GetCurrentUserId();
        var ratings = await db.Ratings
            .Include(r => r.Suggestion)
            .ThenInclude(s => s!.SuggestedBy)
            .Include(r => r.Rater)
            .Where(r => r.RaterId == userId)
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToListAsync();

        var suggestionIds = ratings.Select(r => r.SuggestionId).ToHashSet();
        var playtimes = await db.SteamPlaytimes
            .Where(sp => sp.UserId == userId && suggestionIds.Contains(sp.SuggestionId))
            .ToDictionaryAsync(sp => sp.SuggestionId);

        var ratingIds = ratings.Select(r => r.Id).ToList();
        var gemsByRating = await db.Gems
            .Where(g => ratingIds.Contains(g.RatingId))
            .GroupBy(g => g.RatingId)
            .Select(x => new { RatingId = x.Key, Count = x.Count() })
            .ToDictionaryAsync(x => x.RatingId, x => x.Count);

        return ratings.Select(r =>
        {
            playtimes.TryGetValue(r.SuggestionId, out var pt);
            return new UserRatingDto
            {
                RatingId = r.Id,
                Score = r.Score,
                Comment = r.Comment,
                CreatedAtUtc = r.CreatedAtUtc,
                RatingLabel = RatingUtils.GetRatingLabel(r.Score),
                SuggestionId = r.SuggestionId,
                Title = r.Suggestion?.Title ?? "",
                CoverImageUrl = coverStorage.GetPublicUrl(r.SuggestionId),
                ActiveAtUtc = r.Suggestion?.ActiveAtUtc,
                FinishedAtUtc = r.Suggestion?.FinishedAtUtc,
                Status = r.Suggestion?.Status ?? SuggestionStatus.Pending,
                PlaytimeForeverMinutes = pt?.PlaytimeForeverMinutes,
                Playtime2WeeksMinutes = pt?.Playtime2WeeksMinutes,
                GemCount = gemsByRating.GetValueOrDefault(r.Id),
                RaterId = r.RaterId,
                RaterUserName = r.Rater?.UserName,
                RaterAvatarUrl = avatarStorage.GetPublicUrl(r.RaterId)
            };
        }).ToList();
    }

    public async Task<ApiResult<Guid>> CreateRatingAsync(CreateRatingRequest request)
    {
        var userId = GetCurrentUserId();
        // Check if suggestion exists
        var suggestion = await db.Suggestions.FindAsync(request.SuggestionId);
        if (suggestion == null)
            return ApiResult<Guid>.Fail("Suggestion not found");

        // Check if user already rated this suggestion
        var existingRating = await db.Ratings
            .FirstOrDefaultAsync(r => r.SuggestionId == request.SuggestionId && r.RaterId == userId);

        if (existingRating != null)
            return ApiResult<Guid>.Fail("You have already rated this game");

        // Validate score range (1-100)
        if (request.Score < 1 || request.Score > 100)
            return ApiResult<Guid>.Fail("Score must be between 1 and 100");

        var rating = new Rating
        {
            Id = Guid.NewGuid(),
            SuggestionId = request.SuggestionId,
            RaterId = userId,
            Score = request.Score,
            Comment = request.Comment,
            CreatedAtUtc = DateTime.UtcNow
        };

        db.Ratings.Add(rating);
        await db.SaveChangesAsync();

        if (request.ManualPlaytimeMinutes.HasValue || request.ManualPlaytime2WeeksMinutes.HasValue)
            await UpsertManualPlaytimeAsync(userId, request.SuggestionId,
                request.ManualPlaytimeMinutes, request.ManualPlaytime2WeeksMinutes);

        await AnnounceIfNewlyLongAsync(rating, suggestion, wasLong: false);
        await CheckAllRatingsInAsync(request.SuggestionId);

        return ApiResult<Guid>.Ok(rating.Id);
    }

    public async Task<ApiResult> UpdateRatingAsync(Guid id, UpdateRatingRequest request)
    {
        var userId = GetCurrentUserId();
        var rating = await db.Ratings.FindAsync(id);
        if (rating == null)
            return ApiResult.Fail("Rating not found");

        // Only owner can update their own rating
        if (rating.RaterId != userId)
            return ApiResult.Fail("You can only update your own ratings");

        // Validate score range (1-100)
        if (request.Score < 1 || request.Score > 100)
            return ApiResult.Fail("Score must be between 1 and 100");

        var wasLong = ReviewRules.IsLong(rating.Comment);
        var oldScore = rating.Score;

        rating.Score = request.Score;
        rating.Comment = request.Comment;

        await db.SaveChangesAsync();

        if (request.ManualPlaytimeMinutes.HasValue || request.ManualPlaytime2WeeksMinutes.HasValue)
            await UpsertManualPlaytimeAsync(userId, rating.SuggestionId,
                request.ManualPlaytimeMinutes, request.ManualPlaytime2WeeksMinutes);

        var suggestion = await db.Suggestions.FindAsync(rating.SuggestionId);
        if (suggestion != null)
        {
            await AnnounceIfNewlyLongAsync(rating, suggestion, wasLong);

            // A full point either way on a concluded title is news; nudging a score is not.
            if (suggestion.Status == SuggestionStatus.Finished
                && Math.Abs(rating.Score - oldScore) >= VerdictRevisedThreshold)
            {
                await lucianGalade.SendVerdictRevisedAsync(
                    await GetUserNameAsync(userId), suggestion.Title, oldScore / 10m, rating.Score / 10m);
            }
        }

        return ApiResult.Ok();
    }

    /// <summary>Score points (1 to 100) a revision must move by before Lucian mentions it: one full point.</summary>
    private const int VerdictRevisedThreshold = 10;

    /// <summary>
    /// Lucian announces a review the moment it becomes long: on delivery, or on the edit that takes it
    /// past the threshold. A review that was already long is left alone, which keeps reviews written
    /// before he listened from being announced over a typo fix. Reviews of a title still in
    /// deliberation wait: gems open only once it concludes, and QueueManager announces them then.
    /// </summary>
    private async Task AnnounceIfNewlyLongAsync(Rating rating, Suggestion suggestion, bool wasLong)
    {
        if (wasLong || !ReviewRules.IsLong(rating.Comment))
            return;

        if (suggestion.Status != SuggestionStatus.Finished)
            return;

        await lucianGalade.AnnounceLongReviewAsync(rating, await GetUserNameAsync(rating.RaterId), suggestion.Title);
    }

    private async Task<string> GetUserNameAsync(Guid userId) =>
        await db.Users.Where(u => u.Id == userId).Select(u => u.UserName).FirstOrDefaultAsync() ?? "Unknown";

    private async Task CheckAllRatingsInAsync(Guid suggestionId)
    {
        var suggestion = await db.Suggestions
            .Include(s => s.Ratings)
            .FirstOrDefaultAsync(s => s.Id == suggestionId);

        if (suggestion == null || suggestion.Status != SuggestionStatus.Finished)
            return;

        // Counted from the same pool as the panel's tally, so "all verdicts in" lands exactly when
        // the tally fills.
        var raterIds = suggestion.Ratings.Select(r => r.RaterId).ToHashSet();
        var unratedCount = (await ReviewerPool.LoadAsync(db))
            .AwaitedOn(suggestion)
            .Count(u => !raterIds.Contains(u.Id));

        if (unratedCount > 0) return;

        var avg = suggestion.Ratings.Average(r => r.DecimalScore);
        var label = RatingUtils.GetRatingLabel((int)Math.Round(avg * 10));

        await lucianGalade.SendAllRatingsInAsync(
            suggestion.Title, avg, label, suggestion.Ratings.Count);
    }

    private async Task UpsertManualPlaytimeAsync(
        Guid userId, Guid suggestionId, int? foreverMinutes, int? activeWindowMinutes)
    {
        if (!foreverMinutes.HasValue && !activeWindowMinutes.HasValue)
            return;

        var existing = await db.SteamPlaytimes
            .FirstOrDefaultAsync(sp => sp.UserId == userId && sp.SuggestionId == suggestionId);

        if (existing == null)
        {
            existing = new Data.SteamPlaytime
            {
                SuggestionId = suggestionId,
                UserId = userId,
                CapturedAtUtc = DateTime.UtcNow
            };
            db.SteamPlaytimes.Add(existing);
        }

        // Taken as given, including downward: a member editing their own verdict is correcting the
        // record, not topping it up, and a form that refused to lower a figure would not be editing.
        // Never clobbering a higher stored value is the Steam refresh path's concern, and it lives there.
        if (foreverMinutes.HasValue)
        {
            existing.PlaytimeForeverMinutes = foreverMinutes.Value;
            existing.ErrorMessage = null;
        }

        if (activeWindowMinutes.HasValue)
            existing.Playtime2WeeksMinutes = activeWindowMinutes.Value;

        await db.SaveChangesAsync();
    }

    private SuggestionDto MapToDto(Suggestion suggestion)
    {
        return new SuggestionDto
        {
            Id = suggestion.Id,
            Title = suggestion.Title,
            IsHidden = suggestion.IsHidden,
            Order = suggestion.Order,
            SuggestedById = suggestion.SuggestedById,
            SuggestedByAvatarUrl = avatarStorage.GetPublicUrl(suggestion.SuggestedById),
            SuggestedByUserName = suggestion.SuggestedBy?.UserName ?? "",
            CreatedAtUtc = suggestion.CreatedAtUtc,
            SteamLink = suggestion.SteamLink,
            ActiveAtUtc = suggestion.ActiveAtUtc,
            FinishedAtUtc = suggestion.FinishedAtUtc,
            CycleNumber = suggestion.CycleNumber,
            Status = suggestion.Status,
            AverageRating = suggestion.AverageRating,
            RatingsCount = suggestion.RatingsCount,
            CoverImageUrl = coverStorage.GetPublicUrl(suggestion.Id),
        };
    }

    private Guid GetCurrentUserId()
    {
        var userIdClaim = httpContextAccessor.HttpContext?.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (userIdClaim == null || !Guid.TryParse(userIdClaim, out var userId))
            throw new UnauthorizedAccessException("User is not authenticated");
        return userId;
    }
}
