using System.Globalization;
using System.Text;
using LastBreath.Core;
using LastBreath.Core.Analysis;
using LastBreath.Core.Dives;

namespace LastBreath.Web;

// One day of Today's dive in the log: the award as a multiple of the bet, how the calls at the offers went, and the streak that the day closed.
// A dive that was started and not finished is Left, and it has no award and no calls.
public sealed record DailyRecord(string Day, decimal Multiple, int Offers, int Right, double Given, bool Left, int Streak)
{
    internal bool Valid(GameConfig config) =>
        Daily.IsDay(Day) && Multiple >= 0 && Multiple <= config.Cap / 1000m && Offers >= 0 && Right >= 0 && Right <= Offers && Given >= 0 && Streak >= 1
        && (!Left || (Multiple == 0 && Offers == 0 && Given == 0));
}

// One call at an offer, marked against best play with the values of the solver's table. The gap is what the call gave up in bets, so a call that took
// the better answer has none, and an exact tie is a best call whichever way it went.
public sealed record Mark(Decision Offered, bool Jettisoned)
{
    public double Gap => Math.Max(Offered.Keep, Offered.Jettison) - (Jettisoned ? Offered.Jettison : Offered.Keep);

    public bool Best => Gap == 0;
}

// The calls a player makes in one dive. They are marked as they are made, and they say nothing of the award: the sea decides that, and the calls are
// scored against what best play would have answered at the same offers.
public sealed class Calls
{
    private readonly Advice _table;
    private readonly List<Mark> _marks = [];

    public Calls(Advice table) => _table = table;

    public IReadOnlyList<Mark> Marks => _marks;

    public int Offers => _marks.Count;

    public int Right => _marks.Count(mark => mark.Best);

    // The expected value given up by the calls that were not the best, in bets.
    public double Given => _marks.Sum(mark => mark.Gap);

    public void Answer(Offer offer, bool jettison) => _marks.Add(new Mark(_table.At(offer), jettison));
}

// Today's dive: one Free Dive sea that every player meets on the same local date.
public static class Daily
{
    // The bet of a daily. It never leaves the balance, so a bet of one makes every credit on the board read as a multiple of it.
    public const decimal Bet = 1.00m;

    private const string DayFormat = "yyyy-MM-dd";

    // FNV-1a over the bytes of the text, 64 bits.
    public static ulong Hash(string day)
    {
        var hash = 14695981039346656037UL;
        foreach (var octet in Encoding.UTF8.GetBytes("last-breath-daily-" + day))
            hash = unchecked((hash ^ octet) * 1099511628211UL);
        return hash;
    }

    // The seed of the day is its hash, or the first hash plus k, for k from 1, that gives a round that reaches an offer, so that every day has a call
    // to make. Retries is that k.
    public static (ulong Seed, int Retries) Seed(GameConfig config, string day)
    {
        var start = Hash(day);
        var retries = 0;
        while (!Asks(config, unchecked(start + (ulong)retries))) retries++;
        return (unchecked(start + (ulong)retries), retries);
    }

    public static FreeRound Round(GameConfig config, string day) =>
        new(config, config.Dives["Free"], new Pcg32Random(Seed(config, day).Seed));

    // The first offer comes before any answer, so a round that keeps every crate meets it whatever the player would have answered.
    private static bool Asks(GameConfig config, ulong seed)
    {
        var free = new FreeRound(config, config.Dives["Free"], new Pcg32Random(seed));
        while (free.Offer is null && !free.Round.IsOver) free.Spin(false);
        return free.Offer is not null;
    }

    public static bool IsDay(string? text) => DateOnly.TryParseExact(text, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    // The day before, as the same kind of text. The month and the year turn over as the calendar does.
    public static string Before(string day) => DateOnly.ParseExact(day, DayFormat, CultureInfo.InvariantCulture).AddDays(-1).ToString(DayFormat, CultureInfo.InvariantCulture);

    // 5 Dec 2026.
    public static string Written(string day) => DateOnly.ParseExact(day, DayFormat, CultureInfo.InvariantCulture).ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    // The line a player can copy. It holds what the player earned and the address of the page, and nothing of the sea or of the calls that would have been best.
    public static string Share(DailyRecord record, string url) =>
        $"Last Breath daily, {Written(record.Day)}: {Format.Bets(record.Multiple)}× bet, best call {record.Right} of {record.Offers}. {url}";
}
