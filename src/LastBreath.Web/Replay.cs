using LastBreath.Core;

namespace LastBreath.Web;

// One spin as the round screen shows it. Cells is the board after the spin, NewCells the indices that
// landed in it, and AirTanks the tanks that showed for this spin only. TanksLeft counts what is still spare.
// In Free Dive a crate may have been thrown away before the spin: Jettison is that crate, ClockBefore is the
// clock the spin started with, after the extra breath, and JettisonsLeft counts what is left after this spin.
public sealed record Spin(
    int Number,
    Cell[] Cells,
    int[] NewCells,
    Landed[] AirTanks,
    int ClockBefore,
    int ClockAfter,
    int TanksLeft,
    Jettisoned? Jettison = null,
    int JettisonsLeft = 0)
{
    public int BoardUnits => Cells.Sum(cell => cell.Units);
}

// What the summary says about a finished round. Jettisons counts the crates a Free Dive player threw away.
public sealed record RoundSummary(int Spins, int Crates, string[] Jackpots, bool Grand, int Units, int Jettisons = 0)
{
    // Ten times the bet. A unit is a thousandth of the bet.
    public const int BigWinUnits = 10_000;

    public bool BigWin => Units >= BigWinUnits;

    // The finds the round landed, each once and in the order of their worth. A round with two Minis is one find.
    public string[] Finds => [.. Find.Names.Where(name => name == "Grand" ? Grand : Jackpots.Contains(name))];

    // One bet. The result plate has four states: nothing, less than the bet, the bet or more, and a big win.
    public const int BetUnits = 1_000;

    public string Kind => Units == 0 ? "zero" : BigWin ? "big" : Units < BetUnits ? "under" : "over";
}

public static class Replay
{
    // The engine plays the whole round at once. The screen reveals it a spin at a time from these.
    public static Spin[] Of(Round round, DiveConfig dive)
    {
        var spins = new Spin[round.Turns.Count];
        var before = new Cell[Board.Size];
        var clock = dive.StartingClock;
        var tanksLeft = dive.TankLimit ?? 0;
        var jettisonsLeft = dive.JettisonLimit ?? 0;

        for (var i = 0; i < spins.Length; i++)
        {
            var turn = round.Turns[i];
            tanksLeft -= turn.AirTanks.Length;
            if (turn.Jettison is { } crate)
            {
                // The crate is gone before the spin, so its cell is empty for the landing and can take a crate of its own.
                before = [.. before];
                before[crate.Index] = default;
                clock = dive.JettisonRefillTo ?? clock;
                jettisonsLeft--;
            }
            var landed = Enumerable.Range(0, Board.Size).Where(index => before[index].IsEmpty && !turn.Cells[index].IsEmpty);
            spins[i] = new Spin(i + 1, turn.Cells, [.. landed], turn.AirTanks, clock, turn.ClockAfter, tanksLeft, turn.Jettison, jettisonsLeft);
            before = turn.Cells;
            clock = turn.ClockAfter;
        }

        return spins;
    }

    // The board between a jettison and the spin after it, which the screen holds for a beat: the crate gone, the extra breath in, nothing new yet.
    public static Spin Dropped(Spin last, Jettisoned crate, int clock)
    {
        Cell[] cells = [.. last.Cells];
        cells[crate.Index] = default;
        return last with
        {
            Cells = cells,
            NewCells = [],
            AirTanks = [],
            ClockBefore = last.ClockAfter,
            ClockAfter = clock,
            Jettison = crate,
            JettisonsLeft = last.JettisonsLeft - 1,
        };
    }

    public static RoundSummary Summary(GameConfig config, Round round)
    {
        var cells = Enumerable.Range(0, Board.Size).Select(index => round.Board[index]).ToArray();
        return new RoundSummary(
            round.Turns.Count,
            cells.Count(cell => cell.Kind == CellKind.Cash),
            [.. cells.Where(cell => cell.Kind == CellKind.Jackpot).Select(cell => Narration.Label(config, cell))],
            round.GrandWin > 0,
            round.Award,
            round.Turns.Count(turn => turn.Jettison is not null));
    }
}
