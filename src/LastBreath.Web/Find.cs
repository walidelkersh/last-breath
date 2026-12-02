using LastBreath.Core;

namespace LastBreath.Web;

// A find is a jackpot coin or the Grand. This is one of them on one dive: how many dives landed it, and when the first one did. Dive is the key in
// config/dives.json. A dive that lands two Minis counts once, so the count is of dives and matches the chance below.
public sealed record Find(string Dive, string Name, int Count, DateTimeOffset First)
{
    // In the order of their worth.
    public static readonly string[] Names = ["Mini", "Minor", "Major", "Grand"];

    // The chance that one dive lands the find, or null when it cannot be worked out exactly. Zero is a find the dive does not have: Drift has no Major.
    // Every crate of a dive is a jackpot of this name with the chance of its weight, whatever the other crates are, so a dive with m crates lands it
    // with 1 - (1 - weight)^m, and the report holds the chance of each m. The Grand is the chance of a full board in the report.
    public static double? Chance(GameConfig config, DiveInfo info, string name)
    {
        if (name == "Grand") return info.Figures.GrandProbability;

        // shortcut: a Bosun or a Captain does not come from the weight table, so the sum below would not hold for a dive that has one. Give the dive its own sum then.
        // Free Dive does not hold it either: a jettison takes cash crates and never a jackpot coin, so a final board of m crates holds more of them than the sum says.
        var dive = config.Dives[info.Id];
        if (dive.Landing.Any(entry => entry.Outcome is Outcome.Bosun or Outcome.Captain) || dive.JettisonLimit is not null) return null;

        var weight = (double)config.WeightTables[dive.WeightTable][config.CashLadder.Length + Array.IndexOf(Names, name)] / GameConfig.WeightTotal;
        return info.Figures.FinalCrates.Select((chance, crates) => chance * (1 - Math.Pow(1 - weight, crates))).Sum();
    }
}
