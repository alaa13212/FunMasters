using FunMasters.Shared.DTOs;

namespace FunMasters.Shared.Services;

public interface IRatingApiService
{
    /// <summary>The concluded titles the current member has yet to judge.</summary>
    Task<VerdictDocketDto> GetVerdictDocketAsync();
    Task<List<UserRatingDto>> GetMyRatingsAsync();
    Task<ApiResult<Guid>> CreateRatingAsync(CreateRatingRequest request);
    Task<ApiResult> UpdateRatingAsync(Guid id, UpdateRatingRequest request);
}
