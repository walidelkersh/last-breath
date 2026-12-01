namespace LastBreath.Core;

// A crate the player threw away before a spin in Free Dive: its cell index and its value in units.
public readonly record struct Jettisoned(int Index, int Units);

// The board as it stood once the turn had fully resolved. TurnWin is how much the board total moved,
// leaving out a crate jettisoned before the spin, so it is only what landed.
// An air tank is gone from the board by then, so AirTanks is the only record of where one landed.
public sealed record Turn(Cell[] Cells, int TurnWin, int ClockAfter, Landed[] AirTanks, Jettisoned? Jettison = null);

// State every dive shares. A dive engine fills the board and calls EndTurn once per spin.
public sealed class Round
{
    private readonly GameConfig _config;
    private readonly List<Turn> _turns = [];
    private int _totalBeforeTurn;
    private Jettisoned? _jettison;

    public Round(GameConfig config, DiveConfig dive)
    {
        _config = config;
        Clock = dive.StartingClock;
    }

    public Board Board { get; } = new();

    public int Clock { get; private set; }

    public IReadOnlyList<Turn> Turns => _turns;

    // A full board ends the round at once, with any breaths left forfeit.
    public bool IsOver => Board.IsFull || Clock <= 0;

    public int CoinWin => Board.Total;

    public int GrandWin => Board.IsFull ? _config.Grand : 0;

    public bool Clamped => CoinWin + GrandWin > _config.Cap;

    // The cap never binds with the shipped config. It is applied anyway so a wrong config cannot overpay.
    public int Award => Math.Min(CoinWin + GrandWin, _config.Cap);

    // Empties the cell before the spin and sets the clock. The next EndTurn records the crate.
    public void Jettison(int index, int clock)
    {
        var crate = Board[index];
        Board[index] = default;
        _totalBeforeTurn -= crate.Units;
        _jettison = new Jettisoned(index, crate.Units);
        Clock = clock;
    }

    public void EndTurn(int clockAfter, Landed[]? airTanks = null)
    {
        var total = Board.Total;
        _turns.Add(new Turn(Board.Snapshot(), total - _totalBeforeTurn, clockAfter, airTanks ?? [], _jettison));
        _totalBeforeTurn = total;
        _jettison = null;
        Clock = clockAfter;
    }
}
