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

// A Free round played one spin at a time, so a client can stop at an offer and wait for the answer.
public sealed class FreeRound
{
    private readonly GameConfig _config;
    private readonly DiveConfig _dive;
    private readonly IRandomSource _random;
    private readonly int _refill;

    public FreeRound(GameConfig config, DiveConfig dive, IRandomSource random)
    {
        _refill = dive.RefillTo
            ?? throw new ArgumentException("a free dive needs a refill value", nameof(dive));
        JettisonsLeft = dive.JettisonLimit
            ?? throw new ArgumentException("a free dive needs a jettison limit", nameof(dive));
        (_config, _dive, _random) = (config, dive, random);
        Round = new Round(config, dive);
    }

    public Round Round { get; }

    public int JettisonsLeft { get; private set; }

    // The offer the next spin waits on, or null when there is none: the clock is not on its last breath,
    // no jettisons are left, the board holds no cash crate, or the round is over.
    public Offer? Offer => !Round.IsOver && Round.Clock == 1 ? FreeDive.OfferOn(Round.Board, JettisonsLeft) : null;

    // Plays the next spin, after the jettison if the answer to the offer was to jettison.
    public void Spin(bool jettison)
    {
        if (Round.IsOver)
            throw new InvalidOperationException("the round is over");
        if (jettison && Offer is null)
            throw new InvalidOperationException("there is no offer to jettison on");

        // A jettison draws no random numbers, so the spin after it reads the stream as any spin does.
        if (jettison)
        {
            Round.Jettison(FreeDive.LowestCash(Round.Board), _dive.JettisonRefillTo!.Value);
            JettisonsLeft--;
        }

        var landed = Landing.Draw(_config, _dive, Round.Board, 0, _random);
        foreach (var crate in landed)
            Round.Board[crate.Index] = crate.Cell;
        Round.EndTurn(landed.Count > 0 ? _refill : Round.Clock - 1);
    }
}

public static class FreeDive
{
    public static Round Play(GameConfig config, DiveConfig dive, IRandomSource random, Func<Offer, bool> jettison)
    {
        var free = new FreeRound(config, dive, random);
        while (!free.Round.IsOver)
            free.Spin(free.Offer is { } offer && jettison(offer));
        return free.Round;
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
