using LastBreath.Core;
using LastBreath.Core.Analysis;
using LastBreath.Core.Dives;
using LastBreath.Web;

namespace LastBreath.Tests;

// The page reads what each answer is worth from the report of the solver, because solving Free Dive in the browser takes about three seconds.
[Trait("Category", "Client")]
public sealed class AdviceTests
{
    private static readonly Advice Table = Advice.Load();

    // Worked by hand in docs/free-dive.md: one 0.25 crate with two jettisons left is worth 0.384 kept and -0.25 + 0.729 = 0.479 jettisoned.
    [Fact]
    public void OneQuarterCrateIsWorthJettisoningAndOneHalfCrateIsNot()
    {
        var quarter = Table.At(new Offer(1, 2, [250]));
        var half = Table.At(new Offer(1, 2, [500]));

        Assert.Equal((0.384, 0.479, true), (Math.Round(quarter.Keep, 3), Math.Round(quarter.Jettison, 3), quarter.Jettisons));
        Assert.Equal((0.373, 0.229, false), (Math.Round(half.Keep, 3), Math.Round(half.Jettison, 3), half.Jettisons));
    }

    [Fact]
    public void KeepingFourteenCratesIsOneSpinOfTheLastCellAndWinsByALongWay()
    {
        var full = Table.At(new Offer(14, 1, [250]));

        Assert.Equal(22.034, full.Keep, 3);
        Assert.False(full.Jettisons);
    }

    [Fact]
    public void AnOfferThatCannotHappenIsNotInTheTable()
    {
        Assert.Throws<ArgumentException>(() => Table.At(new Offer(15, 2, [250])));
    }

    // The table the page reads is the frozen report, so it must be what a fresh solve of the config gives for every one of the 335 offers.
    [Fact]
    public void TheReportHoldsTheValuesOfAFreshSolveAtEveryOffer()
    {
        var config = ConfigLoader.LoadDefault();
        var solved = FreeSolver.Solve(config, config.Dives["Free"]);

        Assert.Equal(335, solved.Decisions.Length);
        foreach (var decision in solved.Decisions)
        {
            var read = Table.At(decision.Offer);
            Assert.Equal(decision.Keep, read.Keep, 12);
            Assert.Equal(decision.Jettison, read.Jettison, 12);
            Assert.Equal(solved.BestPlay(decision.Offer), read.Jettisons);
        }
    }
}
