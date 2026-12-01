using LastBreath.Core;
using LastBreath.Web;

namespace LastBreath.Tests;

[Trait("Category", "Client")]
public sealed class RunTests
{
    private static readonly GameConfig Config = ConfigLoader.LoadDefault();
    private const decimal Smallest = 0.20m;
    private const string Classic = "Classic Dive";

    // A run with the balance set, as one that has been played down or up to it.
    private static Run At(decimal balance) => Run.Fresh with { Balance = balance };

    [Fact]
    public void ARunStartsAtOneThousandWithTheGoalAtTwoThousand()
    {
        var run = Run.Fresh;

        Assert.Equal((1000.00m, 2000.00m), (run.Balance, Run.Goal));
        Assert.Equal((0, 0m, 0m, RunEnd.None), (run.Dives, run.Bet, run.Returned, run.End));
        Assert.False(run.Over);
        Assert.Null(run.Return);
    }

    [Fact]
    public void ABetLeavesTheBalanceAtOnceAndWaitsAsPendingUntilTheRoundSettles()
    {
        var started = Run.Fresh.Begin(4.00m);

        Assert.Equal((996.00m, 1, 4.00m, 4.00m, 0m), (started.Balance, started.Dives, started.Bet, started.Pending, started.Returned));

        var settled = started.Settle(Classic, 10.00m, Smallest);

        Assert.Equal((1006.00m, 0m, 10.00m, RunEnd.None), (settled.Balance, settled.Pending, settled.Returned, settled.End));
        Assert.Equal(10.00 / 4.00, settled.Return!.Value, 10);
    }

    [Fact]
    public void ARoundThatIsNeverSettledPaysNothing()
    {
        var forfeited = Run.Fresh.Begin(10.00m).Forfeit(Smallest);

        Assert.Equal((990.00m, 0m, 0m, 10.00m, 1), (forfeited.Balance, forfeited.Pending, forfeited.Returned, forfeited.Bet, forfeited.Dives));
        Assert.Null(forfeited.Best);
        Assert.False(forfeited.Over);
    }

    [Fact]
    public void AForfeitedRoundCanEndTheRun()
    {
        var forfeited = At(0.20m).Begin(0.20m).Forfeit(Smallest);

        Assert.Equal((0.00m, RunEnd.Bust), (forfeited.Balance, forfeited.End));
    }

    [Theory]
    [InlineData(1999.00, 1.00, 1.99, RunEnd.None)]
    [InlineData(1999.00, 1.00, 2.00, RunEnd.Goal)]
    [InlineData(1999.00, 1.00, 2.01, RunEnd.Goal)]
    [InlineData(1000.00, 10.00, 1010.00, RunEnd.Goal)]
    public void TheRunEndsAtTheGoalAndNotBeforeIt(double balance, double bet, double win, RunEnd end)
    {
        var settled = At((decimal)balance).Begin((decimal)bet).Settle(Classic, (decimal)win, Smallest);

        Assert.Equal(end, settled.End);
    }

    [Theory]
    [InlineData(0.40, 0.20, 0.00, RunEnd.None)]
    [InlineData(0.39, 0.20, 0.00, RunEnd.Bust)]
    [InlineData(0.20, 0.20, 0.00, RunEnd.Bust)]
    [InlineData(10.00, 10.00, 0.00, RunEnd.Bust)]
    [InlineData(10.20, 10.00, 0.00, RunEnd.None)]
    [InlineData(10.00, 10.00, 0.15, RunEnd.Bust)]
    [InlineData(10.00, 10.00, 0.20, RunEnd.None)]
    public void TheRunEndsUnderTheSmallestBetAndNotAtIt(double balance, double bet, double win, RunEnd end)
    {
        var settled = At((decimal)balance).Begin((decimal)bet).Settle(Classic, (decimal)win, Smallest);

        Assert.Equal(end, settled.End);
    }

    [Fact]
    public void TheBestRoundIsTheLargestMultipleOfItsOwnBetAndATieKeepsTheFirst()
    {
        var run = Run.Fresh
            .Begin(4.00m).Settle(Classic, 10.00m, Smallest)
            .Begin(0.20m).Settle("Tank Dive", 1.10m, Smallest)
            .Begin(1.00m).Settle("Drift Dive", 5.50m, Smallest)
            .Begin(2.00m).Settle(Classic, 0m, Smallest);

        Assert.Equal(new BestRound(5.5m, "Tank Dive", 0.20m), run.Best);
        Assert.Equal(4, run.Dives);
        Assert.Equal(7.20m, run.Bet);
        Assert.Equal(16.60m, run.Returned);
    }

    [Fact]
    public void TheProgressToTheGoalIsHalfAtOneThousandAndIsClamped()
    {
        Assert.Equal(0.5, Run.Fresh.Progress);
        Assert.Equal(0.25, At(500m).Progress);
        Assert.Equal(1, At(2000m).Progress);
        Assert.Equal(1, At(31000m).Progress);
        Assert.Equal(0, At(0m).Progress);
    }

    // A run in the middle of a round, written by hand.
    private const string Json = """
        {"balance":1250.50,"dives":3,"bet":3.00,"returned":6.50,"best":{"multiple":5.5,"dive":"Tank Dive","bet":0.20},"pending":1.00,"end":"None","newBest":false}
        """;

    [Fact]
    public void ARunIsReadFromItsStoredForm()
    {
        var run = Run.Load(Json, Config);

        Assert.Equal((1250.50m, 3, 3.00m, 6.50m, 1.00m, RunEnd.None), (run.Balance, run.Dives, run.Bet, run.Returned, run.Pending, run.End));
        Assert.Equal(new BestRound(5.5m, "Tank Dive", 0.20m), run.Best);
    }

    [Fact]
    public void ARunSurvivesBeingSavedAndLoaded()
    {
        var run = Run.Fresh.Begin(4.00m).Settle(Classic, 10.00m, Smallest).Begin(1.00m);

        Assert.Equal(run, Run.Load(run.Save(), Config));
        Assert.Equal(Run.Fresh, Run.Load(Run.Fresh.Save(), Config));
    }

    [Fact]
    public void AnEndedRunIsStoredWithItsEnd()
    {
        var run = At(1999.00m).Begin(1.00m).Settle(Classic, 2.00m, Smallest);

        Assert.Contains("\"end\":\"Goal\"", run.Save());
        Assert.Equal(RunEnd.Goal, Run.Load(run.Save(), Config).End);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("\"1000\"")]
    [InlineData("{}")]
    [InlineData("{\"balance\":\"lots\"}")]
    [InlineData("{\"balance\":1e400}")]
    public void ANoteThatIsMissingOrJunkGivesAFreshRun(string? stored)
    {
        Assert.Equal(Run.Fresh, Run.Load(stored, Config));
    }

    [Theory]
    [InlineData("\"balance\":1250.50", "\"balance\":-1")]
    [InlineData("\"balance\":1250.50", "\"balance\":1250.505")]
    [InlineData("\"balance\":1250.50", "\"balance\":2000.00")]
    [InlineData("\"balance\":1250.50", "\"balance\":999999.00")]
    [InlineData("\"dives\":3", "\"dives\":-3")]
    [InlineData("\"dives\":3", "\"dives\":0")]
    [InlineData("\"bet\":3.00", "\"bet\":-3.00")]
    [InlineData("\"bet\":3.00", "\"bet\":30.01")]
    [InlineData("\"returned\":6.50", "\"returned\":-1")]
    [InlineData("\"returned\":6.50", "\"returned\":15000.01")]
    [InlineData("\"pending\":1.00", "\"pending\":1.50")]
    [InlineData("\"pending\":1.00", "\"pending\":-1.00")]
    [InlineData("\"end\":\"None\"", "\"end\":\"Goal\"")]
    [InlineData("\"end\":\"None\"", "\"end\":\"Bust\"")]
    [InlineData("\"end\":\"None\"", "\"end\":\"Never\"")]
    [InlineData("\"end\":\"None\"", "\"end\":7")]
    [InlineData("\"multiple\":5.5", "\"multiple\":0")]
    [InlineData("\"multiple\":5.5", "\"multiple\":5000.1")]
    [InlineData("\"dive\":\"Tank Dive\"", "\"dive\":\"Moon Dive\"")]
    [InlineData("\"bet\":0.20", "\"bet\":0.30")]
    public void AValueThatTheGameCouldNeverHaveWrittenGivesAFreshRun(string from, string to)
    {
        Assert.Equal(Run.Fresh, Run.Load(Json.Replace(from, to), Config));
        Assert.NotEqual(Run.Fresh, Run.Load(Json, Config));
    }

    [Fact]
    public void ARunThatCannotBetAndIsNotInARoundIsRefusedOrThePageWouldHaveNothingToOffer()
    {
        var stuck = Json.Replace("\"balance\":1250.50", "\"balance\":0.10").Replace("\"pending\":1.00", "\"pending\":0");

        Assert.Equal(Run.Fresh, Run.Load(stuck, Config));
        Assert.NotEqual(Run.Fresh, Run.Load(stuck.Replace("\"pending\":0", "\"pending\":0.20"), Config));
    }

    [Fact]
    public void ABustIsKeptUnderTheSmallestBetAndRefusedAtIt()
    {
        var bust = At(0.19m) with { Dives = 1, Bet = 1.00m, End = RunEnd.Bust };
        var notBust = At(0.20m) with { Dives = 1, Bet = 1.00m, End = RunEnd.Bust };

        Assert.Equal(bust, Run.Load(bust.Save(), Config));
        Assert.Equal(Run.Fresh, Run.Load(notBust.Save(), Config));
    }
}
