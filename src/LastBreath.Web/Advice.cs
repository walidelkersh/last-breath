using System.Text.Json;
using LastBreath.Core.Analysis;
using LastBreath.Core.Dives;

namespace LastBreath.Web;

// What keeping and jettisoning are worth at each offer of Free Dive, in bets, read from the report of the solver that is embedded in the page.
// Solving the dive in the browser blocks the page for about three seconds, so the page reads the table the solver already wrote, and a test
// holds that table to a fresh solve.
public sealed class Advice
{
    private readonly Dictionary<string, Decision> _byOffer;

    private Advice(Dictionary<string, Decision> byOffer) => _byOffer = byOffer;

    public static Advice Load() => Parse(Catalog.Resource("solve-free.json"));

    internal static Advice Parse(string solveJson)
    {
        using var report = JsonDocument.Parse(solveJson);
        var decisions = report.RootElement.GetProperty("decisions").EnumerateArray().Select(row => new Decision(
            new Offer(
                row.GetProperty("crates").GetInt32(),
                row.GetProperty("jettisons_left").GetInt32(),
                [.. row.GetProperty("lowest").EnumerateArray().Select(units => units.GetInt32())]),
            row.GetProperty("keep").GetDouble(),
            row.GetProperty("jettison").GetDouble(),
            row.GetProperty("occupancy").GetDouble(),
            row.GetProperty("occupancy_naive").GetDouble()));
        return new Advice(decisions.ToDictionary(decision => Key(decision.Offer)));
    }

    public Decision At(Offer offer) => _byOffer.TryGetValue(Key(offer), out var decision)
        ? decision
        : throw new ArgumentException($"no offer of {Key(offer)} in the table", nameof(offer));

    private static string Key(Offer offer) => $"{offer.Crates} crates, {offer.JettisonsLeft} left, lowest {string.Join(',', offer.Lowest)}";
}
