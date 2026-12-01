using LastBreath.Core;
using LastBreath.Web;

namespace LastBreath.Tests;

[Trait("Category", "Client")]
public sealed class LogTests
{
    private static readonly GameConfig Config = ConfigLoader.LoadDefault();
    private const decimal Smallest = 0.20m;

    // A run that reached the goal exactly on one round, and one that went under on one round.
    private static Run Won(string dive, decimal bet, decimal win) =>
        (Run.Fresh with { Balance = Run.Goal - win + bet }).Begin(bet).Settle(dive, win, Smallest);

    private static Run Lost(decimal bet) =>
        (Run.Fresh with { Balance = bet }).Begin(bet).Settle("Classic Dive", 0, Smallest);

    [Fact]
    public void AnEmptyLogHasNothingInIt()
    {
        var log = Log.Empty;

        Assert.Equal((0, 0, 0), (log.Runs, log.Goals, log.Dives));
        Assert.Null(log.Best);
        Assert.Empty(log.Last);
    }

    [Fact]
    public void AFinishedRunAddsToTheCountsAndTheBestRound()
    {
        var log = Log.Empty.Add(Won("Classic Dive", 1.00m, 3.00m)).Add(Lost(10.00m));

        Assert.Equal((2, 1, 2), (log.Runs, log.Goals, log.Dives));
        Assert.Equal(new BestRound(3.00m, "Classic Dive", 1.00m), log.Best);
    }

    [Fact]
    public void ALaterRunTakesTheBestRoundOnlyWithAHigherMultiple()
    {
        var first = Log.Empty.Add(Won("Classic Dive", 1.00m, 3.00m));

        Assert.True(first.Beats(Won("Tank Dive", 0.20m, 1.00m)));
        Assert.False(first.Beats(Won("Tank Dive", 0.20m, 0.60m)));
        Assert.False(first.Beats(Won("Tank Dive", 2.00m, 6.00m)));
        Assert.False(first.Beats(Lost(1.00m)));
        Assert.Equal(new BestRound(3.00m, "Classic Dive", 1.00m), first.Add(Won("Tank Dive", 2.00m, 6.00m)).Best);
        Assert.Equal(new BestRound(5.00m, "Tank Dive", 0.20m), first.Add(Won("Tank Dive", 0.20m, 1.00m)).Best);
    }

    [Fact]
    public void AnyRunWithAPayingRoundBeatsAnEmptyLog()
    {
        Assert.True(Log.Empty.Beats(Won("Classic Dive", 1.00m, 1.00m)));
        Assert.False(Log.Empty.Beats(Lost(1.00m)));
    }

    [Fact]
    public void OnlyTheLastTenRunsAreKeptNewestFirst()
    {
        var log = Log.Empty;
        for (var number = 1; number <= 12; number++) log = log.Add(Lost(1.00m) with { Dives = number });

        Assert.Equal(12, log.Runs);
        Assert.Equal(Enumerable.Range(3, 10).Reverse(), log.Last.Select(run => run.Dives));
        Assert.Equal(Enumerable.Range(1, 12).Sum(), log.Dives);
    }

    [Fact]
    public void ALogSurvivesBeingSavedAndLoaded()
    {
        var log = Log.Empty.Add(Won("Tank Dive", 0.20m, 1.00m)).Add(Lost(0.40m));

        var loaded = Log.Load(log.Save(), Config);

        Assert.Equal((log.Runs, log.Goals, log.Dives, log.Best), (loaded.Runs, loaded.Goals, loaded.Dives, loaded.Best));
        Assert.Equal(log.Last, loaded.Last);
    }

    // A log with one run in it, written by hand.
    private const string Json = """
        {"runs":4,"goals":1,"dives":120,"best":{"multiple":21.65,"dive":"Classic Dive","bet":1.00},"last":[{"balance":0.10,"dives":30,"bet":40.00,"returned":38.00,"best":null,"pending":0,"end":"Bust","newBest":false}]}
        """;

    [Fact]
    public void ALogIsReadFromItsStoredForm()
    {
        var log = Log.Load(Json, Config);

        Assert.Equal((4, 1, 120, new BestRound(21.65m, "Classic Dive", 1.00m)), (log.Runs, log.Goals, log.Dives, log.Best));
        Assert.Equal((30, RunEnd.Bust), (log.Last[0].Dives, log.Last[0].End));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("junk")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"runs\":1,\"goals\":0,\"dives\":0,\"best\":null}")]
    [InlineData("{\"runs\":\"many\"}")]
    public void ALogThatIsMissingOrJunkIsEmpty(string? stored)
    {
        Assert.Equal(Log.Empty.Runs, Log.Load(stored, Config).Runs);
        Assert.Empty(Log.Load(stored, Config).Last);
    }

    [Theory]
    [InlineData("\"runs\":4", "\"runs\":-4")]
    [InlineData("\"goals\":1", "\"goals\":5")]
    [InlineData("\"dives\":120", "\"dives\":-1")]
    [InlineData("\"multiple\":21.65", "\"multiple\":9999")]
    [InlineData("\"dive\":\"Classic Dive\"", "\"dive\":\"Moon Dive\"")]
    [InlineData("\"runs\":4", "\"runs\":0")]
    [InlineData("\"end\":\"Bust\"", "\"end\":\"None\"")]
    [InlineData("\"balance\":0.10", "\"balance\":5000.00")]
    public void AValueThatTheGameCouldNeverHaveWrittenGivesAnEmptyLog(string from, string to)
    {
        Assert.Equal(0, Log.Load(Json.Replace(from, to), Config).Runs);
        Assert.Equal(4, Log.Load(Json, Config).Runs);
    }

    [Fact]
    public void AListOfMoreThanTenRunsIsRefused()
    {
        const string ended = """{"balance":0.10,"dives":30,"bet":40.00,"returned":38.00,"best":null,"pending":0,"end":"Bust","newBest":false}""";
        string Stored(int listed) => "{\"runs\":20,\"goals\":0,\"dives\":600,\"best\":null,\"last\":[" + string.Join(",", Enumerable.Repeat(ended, listed)) + "]}";

        Assert.Equal(10, Log.Load(Stored(10), Config).Last.Length);
        Assert.Equal(0, Log.Load(Stored(11), Config).Runs);
    }
}
