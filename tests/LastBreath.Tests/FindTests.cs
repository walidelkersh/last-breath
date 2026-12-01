using LastBreath.Core;
using LastBreath.Web;

namespace LastBreath.Tests;

[Trait("Category", "Client")]
public sealed class FindTests
{
    private static readonly GameConfig Config = ConfigLoader.LoadDefault();
    private static readonly DateTimeOffset Monday = new(2026, 12, 7, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Friday = Monday.AddDays(4);

    [Fact]
    public void AFindIsCountedOnceWhenItFirstLandsAndKeepsThatDate()
    {
        var log = Log.Empty.Record("Classic", ["Mini"], Monday);

        Assert.Equal(new Find("Classic", "Mini", 1, Monday), log.Landed("Classic", "Mini"));
        Assert.Null(log.Landed("Classic", "Minor"));
        Assert.Null(log.Landed("Classic", "Grand"));
    }

    [Fact]
    public void ARepeatAddsOneAndTheDateStaysThatOfTheFirst()
    {
        var log = Log.Empty.Record("Classic", ["Mini"], Monday).Record("Classic", ["Mini"], Friday).Record("Classic", ["Mini"], Friday);

        Assert.Equal(new Find("Classic", "Mini", 3, Monday), log.Landed("Classic", "Mini"));
        Assert.Single(log.Finds);
    }

    [Fact]
    public void EachDiveKeepsItsOwnFinds()
    {
        var log = Log.Empty.Record("Classic", ["Mini"], Monday).Record("Tank", ["Mini", "Minor"], Friday).Record("Tank", ["Mini"], Friday);

        Assert.Equal(new Find("Classic", "Mini", 1, Monday), log.Landed("Classic", "Mini"));
        Assert.Equal(new Find("Tank", "Mini", 2, Friday), log.Landed("Tank", "Mini"));
        Assert.Equal(new Find("Tank", "Minor", 1, Friday), log.Landed("Tank", "Minor"));
        Assert.Null(log.Landed("Classic", "Minor"));
        Assert.Null(log.Landed("Static", "Mini"));
        Assert.Equal(3, log.Finds.Length);
    }

    [Fact]
    public void AFinishedRunDoesNotTouchTheFinds()
    {
        var run = (Run.Fresh with { Balance = 1999.50m }).Begin(1.00m).Settle("Classic Dive", 2.00m, 0.20m);
        var log = Log.Empty.Record("Classic", ["Major"], Monday).Add(run);

        Assert.Equal(1, log.Runs);
        Assert.Equal(1, log.Landed("Classic", "Major")?.Count);
    }

    [Fact]
    public void ARoundLandsEachFindOnceInTheOrderOfItsWorthWhateverTheOrderOnTheBoard()
    {
        Assert.Equal(["Mini", "Major", "Grand"], new RoundSummary(15, 9, ["Major", "Mini", "Mini"], true, 1_200_000).Finds);
        Assert.Equal(["Minor"], new RoundSummary(7, 3, ["Minor"], false, 21_000).Finds);
        Assert.Empty(new RoundSummary(7, 3, [], false, 1_500).Finds);
    }

    [Fact]
    public void TheLineOnThePlateNamesTheNewFindsAndIsAbsentWithoutOne()
    {
        Assert.Null(Narration.NewFinds([]));
        Assert.Equal("New find: Major.", Narration.NewFinds(["Major"]));
        Assert.Equal("New finds: Mini and Grand.", Narration.NewFinds(["Mini", "Grand"]));
        Assert.Equal("New finds: Mini, Minor and Major.", Narration.NewFinds(["Mini", "Minor", "Major"]));
    }

    [Fact]
    public void FindsSurviveBeingSavedAndLoaded()
    {
        var log = Log.Empty.Record("Classic", ["Mini"], Monday).Record("Tank", ["Grand"], Friday).Record("Classic", ["Mini"], Friday);

        var loaded = Log.Load(log.Save(), Config);

        Assert.Equal(log.Finds, loaded.Finds);
        Assert.Equal(new Find("Classic", "Mini", 2, Monday), loaded.Landed("Classic", "Mini"));
    }

    [Fact]
    public void FindsAreStoredWithTheLogUnderTheirOwnName()
    {
        var stored = Log.Empty.Record("Static", ["Minor"], Monday).Save();

        Assert.Contains("\"finds\":[{\"dive\":\"Static\",\"name\":\"Minor\",\"count\":1,\"first\":\"2026-12-07T09:30:00+00:00\"}]", stored);
    }

    // A log as the page stored it before there were finds.
    private const string Before = """
        {"runs":4,"goals":1,"dives":120,"best":{"multiple":21.65,"dive":"Classic Dive","bet":1.00},"last":[{"balance":0.10,"dives":30,"bet":40.00,"returned":38.00,"best":null,"pending":0,"end":"Bust","newBest":false}]}
        """;

    // The same log with finds in it, written by hand.
    private const string After = """
        {"runs":4,"goals":1,"dives":120,"best":{"multiple":21.65,"dive":"Classic Dive","bet":1.00},"last":[{"balance":0.10,"dives":30,"bet":40.00,"returned":38.00,"best":null,"pending":0,"end":"Bust","newBest":false}],"finds":[{"dive":"Classic","name":"Mini","count":3,"first":"2026-12-07T09:30:00+00:00"},{"dive":"Tank","name":"Grand","count":1,"first":"2026-12-11T09:30:00+00:00"}]}
        """;

    [Fact]
    public void ALogStoredBeforeThereWereFindsLoadsWholeWithNoFinds()
    {
        var log = Log.Load(Before, Config);

        Assert.Equal((4, 1, 120, new BestRound(21.65m, "Classic Dive", 1.00m)), (log.Runs, log.Goals, log.Dives, log.Best));
        Assert.Single(log.Last);
        Assert.Empty(log.Finds);
    }

    [Fact]
    public void ALogWithFindsIsReadFromItsStoredForm()
    {
        var log = Log.Load(After, Config);

        Assert.Equal(4, log.Runs);
        Assert.Equal(new Find("Classic", "Mini", 3, Monday), log.Landed("Classic", "Mini"));
        Assert.Equal(new Find("Tank", "Grand", 1, Friday), log.Landed("Tank", "Grand"));
        Assert.Equal(2, log.Finds.Length);
    }

    [Theory]
    [InlineData("\"finds\":null")]
    [InlineData("\"finds\":[null]")]
    [InlineData("\"finds\":[{}]")]
    [InlineData("\"finds\":[{\"dive\":\"Classic\",\"name\":\"Mini\",\"count\":3}]")]
    [InlineData("\"finds\":[{\"dive\":\"Classic\",\"name\":\"Mini\",\"count\":0,\"first\":\"2026-12-07T09:30:00+00:00\"}]")]
    [InlineData("\"finds\":[{\"dive\":\"Classic\",\"name\":\"Mini\",\"count\":-2,\"first\":\"2026-12-07T09:30:00+00:00\"}]")]
    [InlineData("\"finds\":[{\"dive\":\"Moon\",\"name\":\"Mini\",\"count\":1,\"first\":\"2026-12-07T09:30:00+00:00\"}]")]
    [InlineData("\"finds\":[{\"dive\":\"Classic\",\"name\":\"Jackpot\",\"count\":1,\"first\":\"2026-12-07T09:30:00+00:00\"}]")]
    [InlineData("\"finds\":[{\"dive\":\"Classic\",\"name\":\"Mini\",\"count\":1,\"first\":\"0001-01-01T00:00:00+00:00\"}]")]
    [InlineData("\"finds\":[{\"dive\":\"Classic\",\"name\":\"Mini\",\"count\":1,\"first\":\"2026-12-07T09:30:00+00:00\"},{\"dive\":\"Classic\",\"name\":\"Mini\",\"count\":2,\"first\":\"2026-12-08T09:30:00+00:00\"}]")]
    public void FindsThatTheGameCouldNeverHaveWrittenAreDroppedAndTheRestOfTheLogStays(string finds)
    {
        var log = Log.Load(Before[..^1] + "," + finds + "}", Config);

        Assert.Empty(log.Finds);
        Assert.Equal((4, 1, 120), (log.Runs, log.Goals, log.Dives));
        Assert.Single(log.Last);
    }

    [Theory]
    [InlineData("\"finds\":\"many\"")]
    [InlineData("\"finds\":{}")]
    [InlineData("\"finds\":[{\"dive\":\"Classic\",\"name\":\"Mini\",\"count\":\"3\",\"first\":\"2026-12-07T09:30:00+00:00\"}]")]
    [InlineData("\"finds\":[{\"dive\":\"Classic\",\"name\":\"Mini\",\"count\":3,\"first\":\"yesterday\"}]")]
    public void FindsThatCannotBeReadMakeTheStoredLogUnreadableAndItIsEmpty(string finds)
    {
        var log = Log.Load(Before[..^1] + "," + finds + "}", Config);

        Assert.Equal(0, log.Runs);
        Assert.Empty(log.Finds);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("junk")]
    [InlineData("{\"finds\":[{\"dive\":\"Classic\",\"name\":\"Mini\",\"count\":1,\"first\":\"2026-12-07T09:30:00+00:00\"}]}")]
    public void AStoredLogThatIsMissingOrJunkHasNoFinds(string? stored)
    {
        Assert.Empty(Log.Load(stored, Config).Finds);
    }

    [Fact]
    public void ALastRunThatIsNullIsRefusedAndDoesNotThrow()
    {
        Assert.Equal(0, Log.Load("{\"runs\":4,\"goals\":1,\"dives\":120,\"best\":null,\"last\":[null]}", Config).Runs);
    }
}
