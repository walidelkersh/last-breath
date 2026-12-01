namespace LastBreath.Core.Dives;

// What the player is offered before a spin on the last breath: the crates on the board, the jettisons
// left, and the values in units of the lowest cash crates, lowest first, as many as there are
// jettisons left. The future of the round depends on nothing else, so a policy needs nothing else.
public sealed record Offer(int Crates, int JettisonsLeft, int[] Lowest);

// The fixed ways of answering an offer. The optimal one comes from the exact solver.
public static class FreePolicy
{
    public const string Optimal = "optimal";
    public const string Heuristic = "heuristic";
    public const string Naive = "naive";
    public const string Always = "always";

    public static readonly string[] Names = [Optimal, Heuristic, Naive, Always];

    // "Dump the cheapest crate": jettison when the lowest crate is worth 0.25x of the bet or less.
    public static bool DumpTheCheapest(Offer offer) => offer.Lowest[0] <= 250;

    public static bool Keep(Offer offer) => false;

    public static bool Jettison(Offer offer) => true;
}

public static class FreeDive
{
    public static Round Play(GameConfig config, DiveConfig dive, IRandomSource random, Func<Offer, bool> jettison)
    {
        var refill = dive.RefillTo
            ?? throw new ArgumentException("a free dive needs a refill value", nameof(dive));
        var left = dive.JettisonLimit
            ?? throw new ArgumentException("a free dive needs a jettison limit", nameof(dive));
        var round = new Round(config, dive);

        while (!round.IsOver)
        {
            // A jettison draws no random numbers, so the spin after it reads the stream as any spin does.
            if (round.Clock == 1 && OfferOn(round.Board, left) is { } offer && jettison(offer))
            {
                round.Jettison(LowestCash(round.Board), dive.JettisonRefillTo!.Value);
                left--;
            }

            var landed = Landing.Draw(config, dive, round.Board, 0, random);
            foreach (var crate in landed)
                round.Board[crate.Index] = crate.Cell;
            round.EndTurn(landed.Count > 0 ? refill : round.Clock - 1);
        }

        return round;
    }

    // Null when there is nothing to offer: no jettisons left, or no cash crate, since jackpot coins are never thrown away.
    public static Offer? OfferOn(Board board, int jettisonsLeft)
    {
        int[] lowest = [.. CashCells(board).Select(index => board[index].Units).Order().Take(jettisonsLeft)];
        return lowest.Length == 0 ? null : new Offer(board.Occupied, jettisonsLeft, lowest);
    }

    // The cash crate a jettison removes: the lowest value, and on a tie the lowest cell index.
    public static int LowestCash(Board board) => CashCells(board).MinBy(index => board[index].Units);

    private static IEnumerable<int> CashCells(Board board) =>
        Enumerable.Range(0, Board.Size).Where(index => board[index].Kind == CellKind.Cash);
}
