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

// What the page keeps between visits about the runs that ended: the counts, the best round ever and the last runs, newest first.
public sealed record Log(int Runs, int Goals, int Dives, BestRound? Best, Run[] Last)
{
    public const int Kept = 10;

    public static Log Empty => new(0, 0, 0, null, []);

    // Whether the best round of this run is better than the best one so far.
    public bool Beats(Run run) => run.Best is { } best && best.Multiple > (Best?.Multiple ?? 0);

    public Log Add(Run run) => new(
        Runs + 1,
        Goals + (run.End == RunEnd.Goal ? 1 : 0),
        Dives + run.Dives,
        Beats(run) ? run.Best : Best,
        [run, .. Last.Take(Kept - 1)]);

    public string Save() => JsonSerializer.Serialize(this, Saves.Default.Log);

    public static Log Load(string? json, GameConfig config)
    {
        try
        {
            if (json is not null && JsonSerializer.Deserialize(json, Saves.Default.Log) is { } log && log.Valid(config)) return log;
        }
        catch (JsonException)
        {
        }
        return Empty;
    }

    private bool Valid(GameConfig config) =>
        Runs >= 0 && Goals >= 0 && Goals <= Runs && Dives >= 0 && (Best is null || Best.Valid(config))
        && Last is { Length: <= Kept } && Last.Length <= Runs && Last.All(run => run.Over && run.Valid(config));
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Run))]
[JsonSerializable(typeof(Log))]
internal sealed partial class Saves : JsonSerializerContext
{
}
