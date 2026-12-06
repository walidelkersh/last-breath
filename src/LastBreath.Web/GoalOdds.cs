using System.Text.Json;

namespace LastBreath.Web;

// The chance of reaching the goal from a balance when one bet is kept on one dive until the run ends, read from reports/goal.json, which lab goal
// writes. The page does not solve it. The chance it shows, in tenths of a percent, rises with the balance, so for each dive and bet the report
// holds the tenths at a balance of one bet and how far up, in twentieths of the bet, each next tenth is first reached. The page counts those
// steps, so it shows the exact chance rounded, as the solver rounded it, and nothing is interpolated.
public sealed class GoalOdds
{
    // A twentieth of the bet is the unit of the lattice the chance was solved on, so a balance of one bet is 20 units.
    private const int BetUnits = 20;

    private readonly Dictionary<(string Dive, decimal Bet), (int First, int[] Reached)> _tables;

    private GoalOdds(Dictionary<(string Dive, decimal Bet), (int First, int[] Reached)> tables) => _tables = tables;

    public static GoalOdds Load() => Parse(Catalog.Resource("goal.json"));

    internal static GoalOdds Parse(string json)
    {
        using var report = JsonDocument.Parse(json);
        var tables = new Dictionary<(string Dive, decimal Bet), (int First, int[] Reached)>();
        foreach (var dive in report.RootElement.GetProperty("dives").EnumerateArray())
        {
            foreach (var bet in dive.GetProperty("bets").EnumerateArray())
            {
                var tenths = bet.GetProperty("tenths");
                var at = BetUnits;
                int[] reached = [.. tenths.GetProperty("steps").EnumerateArray().Select(step => at += step.GetInt32())];
                tables[(dive.GetProperty("dive").GetString()!, bet.GetProperty("bet").GetDecimal())] = (tenths.GetProperty("first").GetInt32(), reached);
            }
        }
        return new GoalOdds(tables);
    }

    // The chance in tenths of a percent, or null for a dive the report does not cover, which is Free Dive, whose award the calls change.
    // A balance that cannot pay the bet has no chance at it.
    public int? Tenths(string diveId, decimal bet, decimal balance)
    {
        if (!_tables.TryGetValue((diveId.ToLowerInvariant(), bet), out var table)) return null;
        if (balance < bet) return 0;
        var units = (int)decimal.Floor(balance * BetUnits / bet);
        var (first, reached) = table;
        var low = 0;
        var high = reached.Length;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (reached[middle] <= units) low = middle + 1;
            else high = middle;
        }
        return first + low;
    }

    // The chance as text. From a balance that can pay the bet a Grand can always come, so a chance that rounds to nothing is under 0.1%, which a
    // bet chip has room for only as <0.1%.
    public static string Shown(int tenths, decimal bet, decimal balance, bool brief = false) =>
        balance < bet ? "0%" : tenths > 0 ? Format.Percent(tenths / 1000.0, 1) : brief ? "<0.1%" : "under 0.1%";
}
