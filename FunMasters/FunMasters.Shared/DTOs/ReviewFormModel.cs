using FunMasters.Shared;

namespace FunMasters.Shared.DTOs;

[Serializable]
public class ReviewFormModel
{
    private decimal _score = 10m;

    /// <summary>
    /// Assigning a score marks it as chosen, so loading an existing verdict for editing counts as
    /// assigned while a fresh form does not — the field initialiser bypasses this setter.
    /// </summary>
    public decimal Score
    {
        get => _score;
        set
        {
            _score = value;
            HasScore = true;
        }
    }

    /// <summary>False until the member has actually picked a score; the dial reads "--" until then.</summary>
    public bool HasScore { get; set; }

    public string? Comment { get; set; }

    /// <summary>Lifetime playtime, in hours.</summary>
    public decimal? PlaytimeHours { get; set; }

    /// <summary>
    /// Playtime inside the title's active window, in hours. Only meaningful while the title is
    /// before the Council or at the moment it concluded, so forms that have nothing to say about
    /// that window leave <see cref="ShowPlaytime2Weeks"/> off and never show the field.
    /// </summary>
    public decimal? Playtime2WeeksHours { get; set; }

    /// <summary>Whether this form offers the active-window playtime field alongside the lifetime one.</summary>
    public bool ShowPlaytime2Weeks { get; set; }

    /// <summary>When the title went before the Council and when it left, if known; the active-window field names them.</summary>
    public DateTime? ActiveFromUtc { get; set; }
    public DateTime? ActiveToUtc { get; set; }

    public bool IsSubmitting { get; set; }

    /// <summary>
    /// A blank form for a title in this state: the active-window field appears once the title has
    /// gone before the Council, and names the dates it was there.
    /// </summary>
    public static ReviewFormModel ForTitle(SuggestionStatus status, DateTime? activeFromUtc, DateTime? activeToUtc) => new()
    {
        ShowPlaytime2Weeks = HasActiveWindow(status),
        ActiveFromUtc = activeFromUtc,
        ActiveToUtc = activeToUtc
    };

    /// <summary>Fills the form with a verdict already delivered, so it can be revised.</summary>
    public void LoadVerdict(decimal score, string? comment, int? playtimeMinutes, int? activeWindowMinutes)
    {
        Score = score;
        Comment = comment;
        PlaytimeHours = ToHours(playtimeMinutes);
        Playtime2WeeksHours = ToHours(activeWindowMinutes);
    }

    /// <summary>The score as the server keeps it: 1 to 100.</summary>
    private int ScorePoints => (int)(Score * 10);

    public string GetRatingLabel() => RatingUtils.GetRatingLabel(ScorePoints);

    /// <summary>This form as a new verdict on the given title.</summary>
    public CreateRatingRequest ToCreateRequest(Guid suggestionId) => new()
    {
        SuggestionId = suggestionId,
        Score = ScorePoints,
        Comment = Comment,
        ManualPlaytimeMinutes = ToMinutes(PlaytimeHours),
        ManualPlaytime2WeeksMinutes = ActiveWindowMinutes
    };

    /// <summary>This form as a revision of a verdict already delivered.</summary>
    public UpdateRatingRequest ToUpdateRequest() => new()
    {
        Score = ScorePoints,
        Comment = Comment,
        ManualPlaytimeMinutes = ToMinutes(PlaytimeHours),
        ManualPlaytime2WeeksMinutes = ActiveWindowMinutes
    };

    /// <summary>A form that never offered the active-window field has nothing to say about it.</summary>
    private int? ActiveWindowMinutes => ShowPlaytime2Weeks ? ToMinutes(Playtime2WeeksHours) : null;

    private static int? ToMinutes(decimal? hours) => hours.HasValue ? (int)(hours.Value * 60) : null;

    private static decimal? ToHours(int? minutes) => minutes.HasValue ? Math.Round(minutes.Value / 60m, 1) : null;

    /// <summary>
    /// Whether a title's active window - the stretch the Council gave it to be played - has begun.
    /// Only then can anyone say how much playtime fell inside it, so only then is the field offered.
    /// </summary>
    public static bool HasActiveWindow(SuggestionStatus status) =>
        status is SuggestionStatus.Active or SuggestionStatus.Finished;
}
