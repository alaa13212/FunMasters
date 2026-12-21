namespace FunMasters.Shared.DTOs;

/// <summary>A concluded title the member has yet to judge, and where its verdicts stand.</summary>
public class DocketEntryDto
{
    public SuggestionDto Game { get; set; } = null!;

    /// <summary>Members whose verdicts Lucian waits on for this title.</summary>
    public int VerdictsAwaited { get; set; }

    /// <summary>How many of them have delivered.</summary>
    public int VerdictsDelivered { get; set; }

    /// <summary>
    /// Whether this member is one of them. A member who joined after the title went before the
    /// Council may still judge it, but nobody is waiting on them.
    /// </summary>
    public bool AwaitsYou { get; set; }

    /// <summary>
    /// The next morning Lucian names this member in the group chat for the missing verdict, or null
    /// when he will not: the title is past chasing, the member is not awaited, or the reminder is off.
    /// </summary>
    public DateTime? NextReminderAtUtc { get; set; }
}
