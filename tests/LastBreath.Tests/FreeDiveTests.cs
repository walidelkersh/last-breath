using LastBreath.Core;
using LastBreath.Core.Dives;

namespace LastBreath.Tests;

// Heavy table tier rolls used below: 0 is 250 units, 60,250 is 500, 85,250 is 1,000 and 99,250 is the
// Mini (5,000 units). The heavy table has no crate below 250 units.
[Trait("Category", "Free")]
public sealed class FreeDiveTests
{
    private const int Million = 1_000_000;

    private static readonly GameConfig Default = ConfigLoader.LoadDefault();

    private static Round Play(IRandomSource random, Func<Offer, bool> jettison) =>
        FreeDive.Play(Default, Default.Dives["Free"], random, jettison);

    // A policy that answers every offer the same way and keeps what it was offered.
    private sealed class Answer(bool jettison)
    {
        public List<Offer> Offers { get; } = [];

        public bool Decide(Offer offer)
        {
            Offers.Add(offer);
            return jettison;
        }
    }

    [Fact]
    public void AnOfferComesOnlyOnTheLastBreathBeforeASpinAndNeverAfterTheFinalOne()
    {
        int[] rolls =
        [
            .. Rolls.Crate(), .. Rolls.Miss(14),                                     // spin 1, cell 0 lands 250, breaths 3
            .. Rolls.Miss(14), .. Rolls.Miss(14),                                    // spins 2 and 3, breaths 2 and 1
            .. Rolls.Miss(14),                                                       // the offer is kept, spin 4 ends the round
        ];
        var keep = new Answer(false);

        var round = Play(new ScriptedRandom(rolls), keep.Decide);

        Assert.Equal("250/3 0/2 0/1 0/0", RoundText.Turns(round));
        var offer = Assert.Single(keep.Offers);
        Assert.Equal((1, 2), (offer.Crates, offer.JettisonsLeft));
        Assert.Equal([250], offer.Lowest);
        Assert.Equal(250, round.Award);
    }

    [Fact]
    public void AnEmptyBoardOnTheLastBreathGetsNoOffer()
    {
        var always = new Answer(true);

        var round = Play(new ScriptedRandom(Rolls.Miss(45)), always.Decide);

        Assert.Equal("0/2 0/1 0/0", RoundText.Turns(round));
        Assert.Empty(always.Offers);
    }

    [Fact]
    public void JettisoningTheOnlyCrateEmptiesTheBoardRefillsToTwoAndCanEndPayingNothing()
    {
        int[] rolls =
        [
            .. Rolls.Crate(), .. Rolls.Miss(14),                                     // spin 1, cell 0 lands 250
            .. Rolls.Miss(14), .. Rolls.Miss(14),                                    // spins 2 and 3, breaths down to 1
            .. Rolls.Miss(15),                                                       // jettison: breaths 2, all 15 cells draw, breaths 1
            .. Rolls.Miss(15),                                                       // nothing to offer on an empty board, the round ends
        ];
        var random = new ScriptedRandom(rolls);

        var round = Play(random, new Answer(true).Decide);

        Assert.Equal("250/3 0/2 0/1 0/1(-250@0) 0/0", RoundText.Turns(round));
        Assert.Equal(0, round.Board.Occupied);
        Assert.Equal(0, round.Award);
        Assert.Equal(0, random.Remaining);
        Assert.Equal(15 + 14 + 14 + 15 + 15, random.Bounds.Count(bound => bound == Million));
    }

    [Fact]
    public void JettisonsCanComeBackToBackUpToTheLimitOfTwo()
    {
        int[] rolls =
        [
            .. Rolls.Crate(), .. Rolls.Crate(60_250), .. Rolls.Miss(13),             // spin 1, 250 in cell 0 and 500 in cell 1
            .. Rolls.Miss(13), .. Rolls.Miss(13),                                    // spins 2 and 3
            .. Rolls.Miss(14),                                                       // the 250 goes, a dead spin, breaths 1
            .. Rolls.Miss(15),                                                       // the 500 goes, a dead spin, breaths 1
            .. Rolls.Miss(15),                                                       // no jettisons left, the round ends
        ];
        var always = new Answer(true);

        var round = Play(new ScriptedRandom(rolls), always.Decide);

        Assert.Equal("750/3 0/2 0/1 0/1(-250@0) 0/1(-500@1) 0/0", RoundText.Turns(round));
        Assert.Equal(
            [(2, 2, "250,500"), (1, 1, "500")],
            always.Offers.Select(offer => (offer.Crates, offer.JettisonsLeft, string.Join(',', offer.Lowest))));
        Assert.Equal(0, round.Award);
    }

    [Fact]
    public void TheLowestCrateGoesAndATieGoesToTheLowestCellIndex()
    {
        int[] rolls =
        [
            .. Rolls.Crate(60_250), .. Rolls.Crate(), .. Rolls.Crate(), .. Rolls.Miss(12), // spin 1, 500, 250 and 250 in cells 0 to 2
            .. Rolls.Miss(12), .. Rolls.Miss(12),                                    // spins 2 and 3
            .. Rolls.Miss(13),                                                       // the 250 in cell 1 goes
            .. Rolls.Miss(13),                                                       // the second offer is kept
        ];
        var first = new Answer(true);

        var round = Play(new ScriptedRandom(rolls), offer => offer.JettisonsLeft == 2 && first.Decide(offer));

        Assert.Equal("1000/3 0/2 0/1 0/1(-250@1) 0/0", RoundText.Turns(round));
        Assert.Equal("0:500 2:250", RoundText.Cells(round));
        Assert.Equal([250, 250], first.Offers[0].Lowest);
    }

    [Fact]
    public void ABoardOfOnlyJackpotCoinsGetsNoOffer()
    {
        int[] rolls =
        [
            .. Rolls.Crate(99_250), .. Rolls.Miss(14),                               // spin 1, a Mini in cell 0
            .. Rolls.Miss(14), .. Rolls.Miss(14), .. Rolls.Miss(14),                 // spins 2 to 4
        ];
        var always = new Answer(true);

        var round = Play(new ScriptedRandom(rolls), always.Decide);

        Assert.Equal("5000/3 0/2 0/1 0/0", RoundText.Turns(round));
        Assert.Empty(always.Offers);
        Assert.Equal(5_000, round.Award);
    }

    [Fact]
    public void AJackpotCoinIsNeverOfferedBesideACashCrate()
    {
        int[] rolls =
        [
            .. Rolls.Crate(99_250), .. Rolls.Crate(60_250), .. Rolls.Miss(13),       // spin 1, a Mini in cell 0 and 500 in cell 1
            .. Rolls.Miss(13), .. Rolls.Miss(13),                                    // spins 2 and 3
            .. Rolls.Miss(14), .. Rolls.Miss(14),                                    // the 500 goes, then the Mini is kept with no offer
        ];
        var always = new Answer(true);

        var round = Play(new ScriptedRandom(rolls), always.Decide);

        Assert.Equal("5500/3 0/2 0/1 0/1(-500@1) 0/0", RoundText.Turns(round));
        var offer = Assert.Single(always.Offers);
        Assert.Equal(2, offer.Crates);
        Assert.Equal([500], offer.Lowest);
        Assert.Equal(5_000, round.Award);
    }

    [Fact]
    public void JettisoningFromFourteenCratesLeavesThirteenAndTwoEmptyCells()
    {
        int[] rolls =
        [
            .. Rolls.Crates(14), .. Rolls.Miss(1),                                   // spin 1, cells 0 to 13 land 250
            .. Rolls.Miss(1), .. Rolls.Miss(1),                                      // spins 2 and 3
            .. Rolls.Miss(2),                                                        // the crate in cell 0 goes, cells 0 and 14 draw
            .. Rolls.Miss(2),                                                        // the second offer is kept
        ];
        var random = new ScriptedRandom(rolls);

        var round = Play(random, offer => offer.JettisonsLeft == 2);

        Assert.Equal("3500/3 0/2 0/1 0/1(-250@0) 0/0", RoundText.Turns(round));
        Assert.Equal(13, round.Board.Occupied);
        Assert.Equal(3_250, round.Award);
        Assert.Equal(0, random.Remaining);
    }

    [Fact]
    public void TheVacatedCellCanLandOnTheNextSpinAndFillTheBoardForTheGrand()
    {
        int[] rolls =
        [
            .. Rolls.Crates(14), .. Rolls.Miss(1),                                   // spin 1, cells 0 to 13 land 250
            .. Rolls.Miss(1), .. Rolls.Miss(1),                                      // spins 2 and 3
            .. Rolls.Crate(60_250), .. Rolls.Crate(),                                // the 250 in cell 0 goes, cell 0 lands 500 and cell 14 lands 250
        ];
        var random = new ScriptedRandom(rolls);

        var round = Play(random, new Answer(true).Decide);

        Assert.Equal("3500/3 0/2 0/1 750/3(-250@0)", RoundText.Turns(round));
        Assert.True(round.Board.IsFull);
        Assert.Equal(4_000, round.CoinWin);
        Assert.Equal(1_004_000, round.Award);
        Assert.Equal(0, random.Remaining);
    }

    [Fact]
    public void AFullBoardEndsTheRoundAtOnceAndForfeitsTheBreathsLeft()
    {
        var random = new ScriptedRandom(Rolls.Crates(15));

        var round = Play(random, new Answer(true).Decide);

        Assert.Single(round.Turns);
        Assert.Equal(3, round.Clock);
        Assert.Equal(1_003_750, round.Award);
        Assert.Equal(0, random.Remaining);
    }

    [Fact]
    public void ARoundPlayedOneSpinAtATimeWaitsAtEachOfferAndMatchesTheWholeRound()
    {
        // The answer comes from a list read only once the round has stopped at its offer, as a player's would.
        foreach (var seed in Enumerable.Range(1, 300).Select(seed => (ulong)seed))
        {
            var whole = Play(new Pcg32Random(seed), FreePolicy.DumpTheCheapest);
            var free = new FreeRound(Default, Default.Dives["Free"], new Pcg32Random(seed));
            while (!free.Round.IsOver)
            {
                var offer = free.Offer;
                if (offer is not null)
                    Assert.Equal((1, free.JettisonsLeft), (free.Round.Clock, offer.JettisonsLeft));
                free.Spin(offer is not null && FreePolicy.DumpTheCheapest(offer));
            }

            Assert.Equal(RoundText.Turns(whole), RoundText.Turns(free.Round));
            Assert.Equal(RoundText.Cells(whole), RoundText.Cells(free.Round));
        }
    }

    [Fact]
    public void ASpinThatJettisonsWithNoOfferOrAfterTheEndIsRefused()
    {
        var free = new FreeRound(Default, Default.Dives["Free"], new ScriptedRandom(Rolls.Miss(45)));

        Assert.Null(free.Offer);
        Assert.Throws<InvalidOperationException>(() => free.Spin(true));
        free.Spin(false);
        free.Spin(false);
        free.Spin(false);
        Assert.True(free.Round.IsOver);
        Assert.Throws<InvalidOperationException>(() => free.Spin(false));
    }

    [Fact]
    public void TheEngineTableHasFreeWithBestPlayByDefaultAndRefusesAnUnknownPolicy()
    {
        var heuristic = Engines.For("Free", FreePolicy.Heuristic)(Default, Default.Dives["Free"], new Pcg32Random(1));
        var best = Engines.For("Free")(Default, Default.Dives["Free"], new Pcg32Random(1));

        Assert.Equal("0/2 500/3 0/2 1500/3 0/2 0/1 250/3(-250@4) 0/2 0/1 0/1(-250@7) 0/0", RoundText.Turns(heuristic));
        Assert.True(best.IsOver);
        Assert.Throws<ArgumentException>(() => Engines.For("Free", "greedy"));
    }

    [Theory]
    [InlineData(250, true)]
    [InlineData(500, false)]
    [InlineData(3_000, false)]
    public void TheHeuristicDumpsOnlyAQuarterBetCrate(int lowest, bool jettison)
    {
        Assert.Equal(jettison, FreePolicy.DumpTheCheapest(new Offer(3, 2, [lowest, 3_000])));
    }

    [Fact]
    public void ADiveWithoutAJettisonLimitIsRejected()
    {
        var noLimit = Default.Dives["Free"] with { JettisonLimit = null };

        Assert.Throws<ArgumentException>(() => FreeDive.Play(Default, noLimit, new ScriptedRandom(), FreePolicy.Keep));
    }

    // Expected rounds come from a separate Python model of the draw order, not from this engine, playing
    // the heuristic policy. Each turn reads "win/breaths left" with "(-units@cell)" for a jettison, each cell "index:units".
    [Theory]
    [InlineData(1UL,
        "0/2 500/3 0/2 1500/3 0/2 0/1 250/3(-250@4) 0/2 0/1 0/1(-250@7) 0/0",
        "10:250 13:1000 14:500", 1_750)]
    [InlineData(7UL, "500/3 0/2 0/1 0/1(-250@0) 0/1(-250@9) 0/0", "", 0)]
    [InlineData(8UL, "0/2 1000/3 0/2 0/1 500/3 0/2 0/1 0/0", "5:1000 13:500", 1_500)]
    [InlineData(12UL,
        "250/3 500/3 0/2 250/3 500/3 1000/3 0/2 1000/3 0/2 0/1 500/3(-250@6) 0/2 2000/3 0/2 0/1 250/3(-250@13) 0/2 0/1 0/0",
        "1:500 3:1000 5:500 7:250 11:1000 12:2000 14:500", 5_750)]
    [InlineData(25UL,
        "1250/3 250/3 0/2 0/1 750/3(-250@2) 0/2 0/1 500/3(-250@2) 0/2 250/3 0/2 0/1 0/0",
        "4:250 5:250 6:500 10:500 11:1000", 2_500)]
    public void GoldenRoundsFromFixedSeeds(ulong seed, string turns, string cells, int award)
    {
        var round = Play(new Pcg32Random(seed), FreePolicy.DumpTheCheapest);

        Assert.Equal(turns, RoundText.Turns(round));
        Assert.Equal(cells, RoundText.Cells(round));
        Assert.Equal(award, round.Award);
    }
}
