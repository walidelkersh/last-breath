using LastBreath.Core;
using LastBreath.Core.Analysis;

namespace LastBreath.Web;

// The words for the live region, for tile names and for the summary. Money is credits at the bet in play.
public static class Narration
{
    public static string Label(GameConfig config, Cell cell)
    {
        if (cell.Kind == CellKind.Cash) return "Crate";
        if (cell.Units == config.Jackpots.Mini) return "Mini";
        return cell.Units == config.Jackpots.Minor ? "Minor" : "Major";
    }

    public static string Credits(int units, decimal bet) => $"{Format.Credits(Settlement.Credits(units, bet))} credits";

    // The cell as a tile is named. In a sentence it reads in lower case after the first word.
    public static string Place(int index) => $"Column {index / Board.Rows + 1}, row {index % Board.Rows + 1}";

    // What the offer of a jettison asks, in the same words on the page and in the live region. The crate is named by its value and its cell.
    public static string Ask(decimal bet, int units, int index) =>
        $"Last breath. Drop your {Format.Credits(Settlement.Credits(units, bet))} crate ({Place(index).ToLowerInvariant()}) for one more breath?";

    // The value of each answer to an offer in bets, as the solver's table has them.
    public static string Values(Decision decision) =>
        $"Keep: {Format.Signed(decision.Keep)} · Jettison: {Format.Signed(decision.Jettison)}";

    public static string Landing(GameConfig config, string diveId, decimal bet, Spin spin)
    {
        var parts = new[]
        {
            $"Spin {spin.Number}.",
            Thrown(bet, spin) is { } thrown ? $"{thrown}." : null,
            Placed(config, bet, spin) is { } placed ? $"Landed: {placed}." : "Nothing landed.",
            Tanks(spin) is { } tanks ? $"{tanks}." : null,
            $"Board {Credits(spin.BoardUnits, bet)}.",
            Clock(config, diveId, spin),
        };
        return string.Join(' ', parts.OfType<string>());
    }

    // The short line the ticker shows for one spin. A spin that only landed an air tank did land something.
    public static string Brief(GameConfig config, decimal bet, Spin spin)
    {
        var parts = new List<string>();
        if (spin.Jettison is { } thrown) parts.Add($"Dropped crate, {Format.Credits(Settlement.Credits(thrown.Units, bet))}");
        var crates = spin.NewCells.Where(index => spin.Cells[index].Kind == CellKind.Cash).ToArray();
        if (crates.Length > 0)
            parts.Add($"{Plural(crates.Length, "crate")}, {Format.Credits(Settlement.Credits(crates.Sum(index => spin.Cells[index].Units), bet))}");
        parts.AddRange(spin.NewCells.Where(index => spin.Cells[index].Kind == CellKind.Jackpot)
            .Select(index => $"{Label(config, spin.Cells[index])}, {Format.Credits(Settlement.Credits(spin.Cells[index].Units, bet))}"));
        if (Tanks(spin, spoken: false) is { } tanks) parts.Add(tanks);
        if (spin.Jettison is not null && parts.Count == 1) parts.Add("nothing landed");
        return parts.Count == 0 ? "Nothing landed" : string.Join("; ", parts);
    }

    // A spin that landed nothing at all, not even an air tank, and threw nothing away.
    public static bool IsEmpty(Spin spin) => spin.NewCells.Length == 0 && spin.AirTanks.Length == 0 && spin.Jettison is null;

    public sealed record TickerRow(string Key, string Label, string What);

    // The rows of the ticker, newest first. A spin that landed something has a row of its own, and a run of spins that landed nothing is one row.
    public static IEnumerable<TickerRow> Ticker(GameConfig config, decimal bet, Spin[] spins, int shown)
    {
        var number = shown;
        while (number >= 1)
        {
            if (!IsEmpty(spins[number - 1]))
            {
                yield return new TickerRow($"spin{number}", $"Spin {number}", Brief(config, bet, spins[number - 1]));
                number--;
                continue;
            }

            var last = number;
            while (number >= 1 && IsEmpty(spins[number - 1])) number--;
            var first = number + 1;
            yield return new TickerRow($"empty{first}", first == last ? $"Spin {first}" : $"Spins {first} to {last}", "Nothing landed");
        }
    }

    private static string? Thrown(decimal bet, Spin spin) => spin.Jettison is { } crate
        ? $"Jettisoned a crate worth {Credits(crate.Units, bet)} from {Place(crate.Index).ToLowerInvariant()}"
        : null;

    private static string? Placed(GameConfig config, decimal bet, Spin spin)
    {
        var landed = new List<string>();
        var crates = spin.NewCells.Where(index => spin.Cells[index].Kind == CellKind.Cash).ToArray();
        if (crates.Length > 0)
            landed.Add($"{Plural(crates.Length, "crate")} worth {Credits(crates.Sum(index => spin.Cells[index].Units), bet)}");
        foreach (var index in spin.NewCells.Where(index => spin.Cells[index].Kind == CellKind.Jackpot))
            landed.Add($"a {Label(config, spin.Cells[index])} worth {Credits(spin.Cells[index].Units, bet)}");
        return landed.Count == 0 ? null : string.Join(" and ", landed);
    }

    // The words for a tank that landed. The live region says "plus 1 and plus 2 breaths", which reads well aloud, and the list on the page says
    // "+1 and +2 breaths", which is shorter to read.
    private static string? Tanks(Spin spin, bool spoken = true)
    {
        if (spin.AirTanks.Length == 0) return null;
        var breaths = spin.AirTanks.Select(tank => tank.Outcome.Breaths()).ToArray();
        var plus = spoken ? "plus " : "+";
        return $"{(breaths.Length == 1 ? "Air tank" : "Air tanks")}, {plus}{string.Join($" and {plus}", breaths)} {(breaths.Sum() == 1 ? "breath" : "breaths")}";
    }

    // The line on the result plate for finds the player never had on this dive, or null when there are none.
    public static string? NewFinds(string[] names) => names.Length switch
    {
        0 => null,
        1 => $"New find: {names[0]}.",
        _ => $"New finds: {string.Join(", ", names[..^1])} and {names[^1]}.",
    };

    // What the result of a Free Dive round says of the crates the player threw away. It is left out when none went.
    public static string Jettisons(int count) => $"{Plural(count, "crate")} jettisoned this round.";

    // The score of the calls in Today's dive. It is the same words on the plate, on the entry and in what a player copies.
    public static string BestCall(int right, int offers) => $"Best call {right} of {offers}";

    // What one call was worth, for the maths view: the answer given, the values of both answers in bets, and what the call gave up.
    public static string Call(Mark mark) =>
        $"{(mark.Jettisoned ? "Jettisoned" : "Kept")}. {Values(mark.Offered)} in bets. {(mark.Best ? "Best call." : $"Gave up {Format.Number(mark.Gap, 3)}.")}";

    public static string DailyResult(RoundSummary outcome, Calls calls) =>
        $"Today's dive is over after {Plural(outcome.Spins, "spin")}. Award {Format.Bets(outcome.Units / 1000m)} times the bet. {BestCall(calls.Right, calls.Offers)}.";

    public static string Result(GameConfig config, decimal bet, RoundSummary outcome, bool skipped)
    {
        var jackpots = outcome.Jackpots.Length == 0 ? "none" : string.Join(", ", outcome.Jackpots);
        var grand = outcome.Grand ? $"Grand won, {Credits(config.Grand, bet)}" : "Grand not won";
        var times = Format.Multiple(outcome.Units);
        return $"{(skipped ? "Skipped to the end. " : "")}Round over after {Plural(outcome.Spins, "spin")}. "
            + $"Crates {outcome.Crates}, jackpots {jackpots}. {(outcome.Jettisons > 0 ? $"{Jettisons(outcome.Jettisons)} " : "")}{grand}. "
            + $"Total win {Credits(outcome.Units, bet)}, {times} times the bet.";
    }

    private static string Clock(GameConfig config, string diveId, Spin spin)
    {
        var dive = config.Dives[diveId];
        var last = spin.ClockAfter == 1 ? " Last breath." : "";
        return diveId switch
        {
            "Classic" => $"Oxygen {spin.ClockAfter} of {dive.RefillTo}.{last}",
            "Free" => $"Oxygen {spin.ClockAfter} of {dive.RefillTo}.{last} Jettisons left {spin.JettisonsLeft}.",
            "Static" => $"Spins left {spin.ClockAfter} of {dive.StartingClock}.",
            _ => $"Air {spin.ClockAfter}. Spare tanks {spin.TanksLeft} of {dive.TankLimit}.{last}",
        };
    }

    public static string Plural(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";
}
