using FunMasters.Shared;

namespace FunMasters.Services;

/// <summary>
/// When Lucian names the members still owing a verdict, in one place: the reminder job sends on
/// this schedule and the verdicts panel tells a member when he next will, so the two can never
/// disagree about it.
/// </summary>
public static class VerdictReminders
{
    /// <summary>The morning he sends at: 9 AM UTC+3.</summary>
    public static readonly TimeSpan MorningUtc = TimeSpan.FromHours(6);

    /// <summary>Days after a title concludes before he first chases its verdicts.</summary>
    public const int FirstDay = 3;

    /// <summary>After the first, he chases again on every multiple of this many days.</summary>
    public const int RepeatEveryDays = 5;

    /// <summary>How long after concluding a title is chased at all.</summary>
    public static TimeSpan Window => CycleService.SettlementPeriod;

    /// <summary>Which of Lucian's two verdict-chasing messages are switched on in the Cabinet.</summary>
    public readonly record struct Switches(bool RatingReminderOn, bool GemReminderOn)
    {
        public static async Task<Switches> LoadAsync(LucianGalade lucian) =>
            new(await lucian.IsEnabledAsync(LucianTriggers.RatingReminder),
                await lucian.IsEnabledAsync(LucianTriggers.GemReminder));
    }

    /// <summary>Days 3, 5 and 10 within the current window.</summary>
    public static bool IsReminderDay(int daysSinceFinish) =>
        daysSinceFinish == FirstDay
        || (daysSinceFinish > FirstDay && daysSinceFinish % RepeatEveryDays == 0);

    /// <summary>
    /// Whether that morning's verdicts are chased by the verdicts-and-gems message instead of the
    /// plain rating reminder: on its day, while it is switched on. The job sends by this, and
    /// <see cref="NamesMissingVerdicts"/> predicts by it.
    /// </summary>
    public static bool UsesGemReminder(int daysSinceFinish, Switches switches) =>
        switches.GemReminderOn && daysSinceFinish == LucianTriggers.GemReminderDays;

    /// <summary>
    /// Whether that morning's message names the members still owing a verdict. Both messages name
    /// them; each speaks only while its own trigger is on, and the gem one only on its day.
    /// </summary>
    public static bool NamesMissingVerdicts(int daysSinceFinish, Switches switches) =>
        IsReminderDay(daysSinceFinish)
        && (UsesGemReminder(daysSinceFinish, switches) || switches.RatingReminderOn);

    /// <summary>
    /// The next morning Lucian names the members still owing a verdict on a title that concluded at
    /// <paramref name="finishedAtUtc"/>, or null once he has stopped chasing it.
    /// </summary>
    public static DateTime? NextNamingUtc(DateTime finishedAtUtc, DateTime nowUtc, Switches switches)
    {
        var morning = nowUtc.Date + MorningUtc;
        if (morning <= nowUtc)
            morning = morning.AddDays(1);

        for (; morning - finishedAtUtc <= Window; morning = morning.AddDays(1))
        {
            var daysSinceFinish = (int)(morning - finishedAtUtc).TotalDays;
            if (NamesMissingVerdicts(daysSinceFinish, switches))
                return morning;
        }

        return null;
    }
}
