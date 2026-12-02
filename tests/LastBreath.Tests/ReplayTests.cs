using LastBreath.Core;
using LastBreath.Core.Dives;
using LastBreath.Web;

namespace LastBreath.Tests;

[Trait("Category", "Client")]
public sealed class ReplayTests
{
    private static readonly GameConfig Default = ConfigLoader.LoadDefault();

    // A +2 air tank in cell 0 and a 50-unit crate in cell 1 on the first spin, then five dead spins
    // while the breaths run 5, 4, 3, 2, 1, 0. Cell 0 is empty again once the tank has cleared.
    private static Round TankRoundWithOneTank()
    {
        int[] rolls =
        [
            101_120, .. Rolls.Crate(), .. Rolls.Miss(13),
            .. Rolls.Miss(14), .. Rolls.Miss(14), .. Rolls.Miss(14), .. Rolls.Miss(14), .. Rolls.Miss(14),
        ];
        return TankDive.Play(Default, Default.Dives["Tank"], new ScriptedRandom(rolls));
    }

    [Fact]
    public void EachSpinKnowsWhatLandedAndTheClockEitherSideOfIt()
    {
        var spins = Replay.Of(TankRoundWithOneTank(), Default.Dives["Tank"]);

        Assert.Equal(6, spins.Length);
        Assert.Equal([1], spins[0].NewCells);
        Assert.Equal((4, 5, 2), (spins[0].ClockBefore, spins[0].ClockAfter, spins[0].TanksLeft));
        Assert.Single(spins[0].AirTanks);
        Assert.Empty(spins[1].NewCells);
        Assert.Equal(5, spins[1].ClockBefore);
        Assert.Equal(0, spins[5].ClockAfter);
        Assert.Equal(50, spins[5].BoardUnits);
    }

    // A 250 in cell 0 on the first spin, two dead spins down to the last breath, then the offer is answered with a jettison: the 250 goes, the
    // breaths are set to 2 and the spin lands a 500 in the very cell that was vacated. Three dead spins follow, and the second offer is kept.
    private static Round FreeRoundThatJettisonsOnce()
    {
        int[] rolls =
        [
            .. Rolls.Crate(), .. Rolls.Miss(14),
            .. Rolls.Miss(14), .. Rolls.Miss(14),
            .. Rolls.Crate(60_250), .. Rolls.Miss(14),
            .. Rolls.Miss(14), .. Rolls.Miss(14), .. Rolls.Miss(14),
        ];
        return FreeDive.Play(Default, Default.Dives["Free"], new ScriptedRandom(rolls), offer => offer.JettisonsLeft == 2);
    }

    [Fact]
    public void AJettisonTurnEmptiesTheCellBeforeTheSpinSoANewCrateInItCountsAsLanded()
    {
        var round = FreeRoundThatJettisonsOnce();
        var spins = Replay.Of(round, Default.Dives["Free"]);

        Assert.Equal("250/3 0/2 0/1 500/3(-250@0) 0/2 0/1 0/0", RoundText.Turns(round));
        Assert.Null(spins[2].Jettison);
        Assert.Equal(new Jettisoned(0, 250), spins[3].Jettison);
        Assert.Equal([0], spins[3].NewCells);
        Assert.Equal(500, spins[3].BoardUnits);
        Assert.Equal((2, 3), (spins[3].ClockBefore, spins[3].ClockAfter));
        Assert.Equal([2, 2, 2, 1, 1, 1, 1], spins.Select(spin => spin.JettisonsLeft));
        Assert.Equal(1, Replay.Summary(Default, round).Jettisons);
    }

    [Fact]
    public void AJettisonTurnIsSaidInPlainWordsWithTheCellAndTheBreathsAndJettisonsLeft()
    {
        var spins = Replay.Of(FreeRoundThatJettisonsOnce(), Default.Dives["Free"]);

        Assert.Equal(
            "Spin 3. Nothing landed. Board 0.25 credits. Oxygen 1 of 3. Last breath. Jettisons left 2.",
            Narration.Landing(Default, "Free", 1.00m, spins[2]));
        Assert.Equal(
            "Spin 4. Jettisoned a crate worth 0.25 credits from column 1, row 1. Landed: 1 crate worth 0.50 credits. Board 0.50 credits. Oxygen 3 of 3. Jettisons left 1.",
            Narration.Landing(Default, "Free", 1.00m, spins[3]));
        Assert.Equal(
            "Spin 4. Jettisoned a crate worth 0.50 credits from column 1, row 1. Landed: 1 crate worth 1.00 credits. Board 1.00 credits. Oxygen 3 of 3. Jettisons left 1.",
            Narration.Landing(Default, "Free", 2.00m, spins[3]));
    }

    [Fact]
    public void AJettisonThatLandsNothingIsStillARowOfTheTickerAndSaysSo()
    {
        int[] rolls =
        [
            .. Rolls.Crate(), .. Rolls.Miss(14), .. Rolls.Miss(14), .. Rolls.Miss(14),
            .. Rolls.Miss(15), .. Rolls.Miss(15),
        ];
        var round = FreeDive.Play(Default, Default.Dives["Free"], new ScriptedRandom(rolls), _ => true);
        var spins = Replay.Of(round, Default.Dives["Free"]);

        Assert.False(Narration.IsEmpty(spins[3]));
        Assert.Equal("Dropped crate, 0.25; nothing landed", Narration.Brief(Default, 1.00m, spins[3]));
        Assert.Equal(["Spin 5", "Spin 4", "Spins 2 to 3", "Spin 1"], Narration.Ticker(Default, 1.00m, spins, 5).Select(row => row.Label));
    }

    [Fact]
    public void TheBoardBetweenAJettisonAndItsSpinHasTheCrateGoneAndTheExtraBreathIn()
    {
        var spins = Replay.Of(FreeRoundThatJettisonsOnce(), Default.Dives["Free"]);

        var between = Replay.Dropped(spins[2], new Jettisoned(0, 250), Default.Dives["Free"].JettisonRefillTo!.Value);

        Assert.Equal(0, between.BoardUnits);
        Assert.Empty(between.NewCells);
        Assert.Equal((1, 2, 1), (between.ClockBefore, between.ClockAfter, between.JettisonsLeft));
        Assert.Equal(250, spins[2].BoardUnits);
    }

    [Fact]
    public void TheResultOfARoundSaysHowManyCratesWentOnlyWhenSomeDid()
    {
        var some = new RoundSummary(7, 3, [], false, 1_000, Jettisons: 2);

        Assert.Equal(
            "Round over after 7 spins. Crates 3, jackpots none. 2 crates jettisoned this round. Grand not won. Total win 1.00 credits, 1 times the bet.",
            Narration.Result(Default, 1.00m, some, skipped: false));
        Assert.DoesNotContain("jettisoned", Narration.Result(Default, 1.00m, some with { Jettisons = 0 }, skipped: false));
        Assert.Equal("1 crate jettisoned this round.", Narration.Jettisons(1));
    }

    [Fact]
    public void TheQuestionNamesTheCrateByItsValueInCreditsAndItsCell()
    {
        Assert.Equal("Last breath. Drop your 0.25 crate (column 4, row 3) for one more breath?", Narration.Ask(1.00m, 250, 11));
        Assert.Equal("Last breath. Drop your 1.00 crate (column 1, row 2) for one more breath?", Narration.Ask(4.00m, 250, 1));
    }

    [Theory]
    [InlineData(0.374, "+0.374")]
    [InlineData(0.2294, "+0.229")]
    [InlineData(-2.271, "−2.271")]
    [InlineData(-0.0004, "+0.000")]
    public void AValueIsShownWithItsSignToThreePlaces(double value, string shown)
    {
        Assert.Equal(shown, Format.Signed(value));
    }

    [Fact]
    public void ATablesTwoValuesAreShownAsKeepAndJettisonInBets()
    {
        var decision = new LastBreath.Core.Analysis.Decision(new Offer(1, 2, [250]), 0.38436, 0.47900, 0.1, 0.1);

        Assert.Equal("Keep: +0.384 · Jettison: +0.479", Narration.Values(decision));
    }

    [Fact]
    public void ATankSpinIsDescribedWithItsBreathsAndTheSpareTanksLeft()
    {
        var spins = Replay.Of(TankRoundWithOneTank(), Default.Dives["Tank"]);

        Assert.Equal(
            "Spin 1. Landed: 1 crate worth 0.05 credits. Air tank, plus 2 breaths. Board 0.05 credits. Air 5. Spare tanks 2 of 3.",
            Narration.Landing(Default, "Tank", 1.00m, spins[0]));
    }

    [Fact]
    public void TheTickerNamesWhatLandedAndDoesNotCallAnAirTankNothing()
    {
        var spins = Replay.Of(TankRoundWithOneTank(), Default.Dives["Tank"]);
        var tankOnly = new Spin(1, new Cell[Board.Size], [], spins[0].AirTanks, 4, 5, 2);
        var cells = new Cell[Board.Size];
        cells[3] = new Cell(CellKind.Jackpot, 5_000);
        cells[4] = new Cell(CellKind.Cash, 250);
        cells[7] = new Cell(CellKind.Cash, 100);
        var mixed = new Spin(2, cells, [3, 4, 7], [], 3, 3, 0);

        Assert.Equal("1 crate, 0.05; Air tank, +2 breaths", Narration.Brief(Default, 1.00m, spins[0]));
        Assert.Equal("Air tank, +2 breaths", Narration.Brief(Default, 1.00m, tankOnly));
        Assert.Equal("Nothing landed", Narration.Brief(Default, 1.00m, spins[1]));
        Assert.Equal("2 crates, 0.70; Mini, 10.00", Narration.Brief(Default, 2.00m, mixed));
    }

    [Fact]
    public void ADeadSpinOnTheLastBreathSaysSo()
    {
        var spin = new Spin(3, new Cell[Board.Size], [], [], 2, 1, 0);

        Assert.Equal(
            "Spin 3. Nothing landed. Board 0.00 credits. Oxygen 1 of 3. Last breath.",
            Narration.Landing(Default, "Classic", 1.00m, spin));
    }

    [Fact]
    public void AJackpotIsNamedAndPricedAtTheBet()
    {
        var cells = new Cell[Board.Size];
        cells[0] = new Cell(CellKind.Jackpot, 20_000);
        var spin = new Spin(1, cells, [0], [], 6, 5, 0);

        Assert.Equal(
            "Spin 1. Landed: a Minor worth 40.00 credits. Board 40.00 credits. Spins left 5 of 6.",
            Narration.Landing(Default, "Static", 2.00m, spin));
    }

    [Fact]
    public void TheResultStatesTheWinInCreditsAndAsAMultipleOfTheBet()
    {
        var outcome = new RoundSummary(7, 3, ["Mini"], false, 5_150);

        Assert.Equal(
            "Round over after 7 spins. Crates 3, jackpots Mini. Grand not won. Total win 10.30 credits, 5.15 times the bet.",
            Narration.Result(Default, 2.00m, outcome, skipped: false));
        Assert.StartsWith("Skipped to the end. ", Narration.Result(Default, 2.00m, outcome, skipped: true));
    }

    [Theory]
    [InlineData(9_950, false)]
    [InlineData(10_000, true)]
    [InlineData(21_650, true)]
    public void ARoundIsABigWinFromTenTimesTheBet(int units, bool bigWin)
    {
        Assert.Equal(bigWin, new RoundSummary(7, 3, [], false, units).BigWin);
    }

    [Theory]
    [InlineData(0, "zero")]
    [InlineData(50, "under")]
    [InlineData(950, "under")]
    [InlineData(1_000, "over")]
    [InlineData(9_950, "over")]
    [InlineData(10_000, "big")]
    public void TheResultPlateIsInOneOfFourStates(int units, string kind)
    {
        Assert.Equal(kind, new RoundSummary(7, 3, [], false, units).Kind);
    }

    [Fact]
    public void AFullBoardIsSummarisedWithTheGrand()
    {
        var round = ClassicDive.Play(Default, Default.Dives["Classic"], new ScriptedRandom(Rolls.Crates(15)));

        var outcome = Replay.Summary(Default, round);

        Assert.Equal((1, 15, true, 1_000_750), (outcome.Spins, outcome.Crates, outcome.Grand, outcome.Units));
        Assert.Empty(outcome.Jackpots);
        Assert.Equal(
            "Round over after 1 spin. Crates 15, jackpots none. Grand won, 1,000.00 credits. Total win 1,000.75 credits, 1,000.75 times the bet.",
            Narration.Result(Default, 1.00m, outcome, skipped: false));
    }
}
