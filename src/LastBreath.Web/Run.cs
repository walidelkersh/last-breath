using System.Text.Json;
using System.Text.Json.Serialization;
using LastBreath.Core;

namespace LastBreath.Web;

[JsonConverter(typeof(JsonStringEnumConverter<RunEnd>))]
public enum RunEnd { None, Goal, Bust }

// The best round of a run or of the log: how many times its bet it paid, on which dive and at which bet.
public sealed record BestRound(decimal Multiple, string Dive, decimal Bet)
{
    internal bool Valid(GameConfig config) =>
        Multiple > 0 && Multiple <= config.Cap / 1000m && config.Bets.Contains(Bet) && config.Dives.Values.Any(dive => dive.Name == Dive);
}

// One run, from Start until a settled round leaves the balance at the goal or above, or under the smallest bet. It is a value that the page saves
// whole. The bet leaves the balance when a round starts and Pending holds it, so a reload in the middle of a round finds it unsettled and forfeits it.
public sealed record Run(decimal Balance, int Dives, decimal Bet, decimal Returned, BestRound? Best, decimal Pending, RunEnd End, bool NewBest)
{
    public const decimal Start = 1000.00m;
    public const decimal Goal = 2000.00m;

    public static Run Fresh => new(Start, 0, 0, 0, null, 0, RunEnd.None, false);

    [JsonIgnore]
    public bool Over => End != RunEnd.None;

    // The share of everything bet that came back, or null before the first bet.
    [JsonIgnore]
    public double? Return => Bet == 0 ? null : (double)(Returned / Bet);

    // How far the balance is to the goal, from 0 to 1.
    [JsonIgnore]
    public double Progress => (double)Math.Clamp(Balance / Goal, 0, 1);

    public Run Begin(decimal bet) => this with { Balance = Balance - bet, Dives = Dives + 1, Bet = Bet + bet, Pending = bet };

    public Run Settle(string dive, decimal win, decimal smallestBet)
    {
        var multiple = win / Pending;
        var balance = Balance + win;
        return this with
        {
            Balance = balance,
            Returned = Returned + win,
            Best = multiple > (Best?.Multiple ?? 0) ? new BestRound(multiple, dive, Pending) : Best,
            Pending = 0,
            End = balance >= Goal ? RunEnd.Goal : balance < smallestBet ? RunEnd.Bust : RunEnd.None,
        };
    }

    // A round that was started and never settled paid nothing.
    public Run Forfeit(decimal smallestBet) => Settle("", 0, smallestBet);

    public string Save() => JsonSerializer.Serialize(this, Saves.Default.Run);

    // Anything that is missing, unreadable or cannot come from this game gives a fresh run. Storage is the one place where bad input enters.
    public static Run Load(string? json, GameConfig config)
    {
        try
        {
            if (json is not null && JsonSerializer.Deserialize(json, Saves.Default.Run) is { } run && run.Valid(config)) return run;
        }
        catch (JsonException)
        {
        }
        return Fresh;
    }

    internal bool Valid(GameConfig config)
    {
        var smallest = config.Bets.Min();
        var largest = config.Bets.Max();
        return Balance >= 0 && Balance <= Goal + config.Cap * largest / 1000m && decimal.Round(Balance, 2) == Balance
            && Dives >= 0 && Bet >= 0 && Bet <= Dives * largest && Returned >= 0 && Returned <= Bet * config.Cap / 1000m
            && (Pending == 0 || config.Bets.Contains(Pending))
            && (Best is null || Best.Valid(config))
            && End switch
            {
                // A run that is neither over nor in a round must be able to bet, or the page would have nothing to offer.
                RunEnd.None => Balance < Goal && (Balance >= smallest || Pending > 0),
                RunEnd.Goal => Balance >= Goal && Pending == 0,
                RunEnd.Bust => Balance < smallest && Pending == 0,
                _ => false,
            };
    }
}

// What the page keeps between visits: the counts of the runs that ended, the best round ever and the last runs, newest first, the finds and the days of
// Today's dive.
public sealed record Log(int Runs, int Goals, int Dives, BestRound? Best, Run[] Last)
{
    public const int Kept = 10;
    public const int KeptDays = 7;

    public static Log Empty => new(0, 0, 0, null, []);

    // Finds are kept for every round that settles, in a run that ends or in one that is left, so they are not a part of the run. A log stored before
    // there were finds has none, and the empty list is what that gives.
    public Find[] Finds { get; init; } = [];

    // Today's dive is not part of a run, so its days are kept here, newest first, with the best award of them all. A log stored before there was a daily has
    // none, and the empty list is what that gives. Each day holds the streak that it closed, so the days that are dropped do not shorten it.
    public DailyRecord[] Dailies { get; init; } = [];

    public DailyRecord? BestDaily { get; init; }

    // Whether the best round of this run is better than the best one so far.
    public bool Beats(Run run) => run.Best is { } best && best.Multiple > (Best?.Multiple ?? 0);

    public Log Add(Run run) => this with
    {
        Runs = Runs + 1,
        Goals = Goals + (run.End == RunEnd.Goal ? 1 : 0),
        Dives = Dives + run.Dives,
        Best = Beats(run) ? run.Best : Best,
        Last = [run, .. Last.Take(Kept - 1)],
    };

    // The find on that dive, or null when it has never landed.
    public Find? Landed(string dive, string name) => Finds.FirstOrDefault(find => find.Dive == dive && find.Name == name);

    // A round that landed these finds on that dive. A repeat adds one to its count and keeps the date of the first.
    public Log Record(string dive, string[] names, DateTimeOffset when) => this with
    {
        Finds =
        [
            .. Finds.Where(find => find.Dive != dive || !names.Contains(find.Name)),
            .. names.Select(name => Landed(dive, name) is { } had ? had with { Count = had.Count + 1 } : new Find(dive, name, 1, when)),
        ],
    };

    public DailyRecord? Played(string day) => Dailies.FirstOrDefault(entry => entry.Day == day);

    // The days in a row that were played, as of this day: nothing when the last day played is older than yesterday. A day that has been played counts.
    public int Streak(string day) => Dailies.FirstOrDefault() is { } last && (last.Day == day || last.Day == Daily.Before(day)) ? last.Streak : 0;

    // A dive begins. It is written as left at once, which is what a reload in the middle of it finds, and the end of the dive replaces it.
    public Log Begin(string day) => Enter(new DailyRecord(day, 0, 0, 0, 0, true,
        Dailies.FirstOrDefault() is { } last && last.Day == Daily.Before(day) ? last.Streak + 1 : 1));

    public Log Finish(string day, decimal multiple, Calls calls)
    {
        var began = Played(day) ?? throw new ArgumentException($"no dive of {day} was begun", nameof(day));
        var done = began with { Multiple = multiple, Offers = calls.Offers, Right = calls.Right, Given = calls.Given, Left = false };
        return Enter(done) with { BestDaily = multiple > (BestDaily?.Multiple ?? 0) ? done : BestDaily };
    }

    private Log Enter(DailyRecord entry) => this with { Dailies = [entry, .. Dailies.Where(kept => kept.Day != entry.Day).Take(KeptDays - 1)] };

    public string Save() => JsonSerializer.Serialize(this, Saves.Default.Log);

    // Finds or days that are damaged cost the player those and nothing else.
    public static Log Load(string? json, GameConfig config)
    {
        try
        {
            if (json is not null && JsonSerializer.Deserialize(json, Saves.Default.Log) is { } log && log.Valid(config))
            {
                var kept = log.ValidFinds(config) ? log : log with { Finds = [] };
                return kept.ValidDailies(config) ? kept : kept with { Dailies = [], BestDaily = null };
            }
        }
        catch (JsonException)
        {
        }
        return Empty;
    }

    private bool Valid(GameConfig config) =>
        Runs >= 0 && Goals >= 0 && Goals <= Runs && Dives >= 0 && (Best is null || Best.Valid(config))
        && Last is { Length: <= Kept } && Last.Length <= Runs && Last.All(run => run is not null && run.Over && run.Valid(config));

    // Each find is of a dive and a name that exist, has landed, and is there once. A first landing is after 1970, which a missing date is not.
    private bool ValidFinds(GameConfig config) =>
        Finds is not null
        && Finds.All(find => find is not null && find.Dive is { } dive && config.Dives.ContainsKey(dive) && Find.Names.Contains(find.Name) && find.Count > 0 && find.First > DateTimeOffset.UnixEpoch)
        && Finds.Select(find => (find.Dive, find.Name)).Distinct().Count() == Finds.Length;

    // Each day is one that the calendar has, once, within the days kept. The best one is a dive that was finished.
    private bool ValidDailies(GameConfig config) =>
        Dailies is { Length: <= KeptDays } && Dailies.All(entry => entry is not null && entry.Valid(config))
        && Dailies.Select(entry => entry.Day).Distinct().Count() == Dailies.Length
        && (BestDaily is null || (BestDaily.Valid(config) && !BestDaily.Left && BestDaily.Multiple > 0));
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Run))]
[JsonSerializable(typeof(Log))]
internal sealed partial class Saves : JsonSerializerContext
{
}
