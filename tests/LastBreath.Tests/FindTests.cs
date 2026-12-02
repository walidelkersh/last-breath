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

    // A dive whose rounds have 0, 1 or 2 crates with the chances in the report, and a Mini that is 400 of every 100,000 crates in the Classic weights.
    // The chance of at least one Mini is 0.3 × 0.004 + 0.2 × (1 − 0.996²) = 0.0012 + 0.2 × 0.007984 = 0.0027968, worked out by hand.
    private const string Solve = """
        { "dive": "x", "rtp": 0.96, "sd": 6.5, "hit_frequency": 0.5, "mean_spins": 7.5,
          "grand_probability": 0.0001, "mean_crates": 0.7,
          "final_crate_probabilities": [0.5, 0.3, 0.2] }
        """;

    private const string Simulate = """
        { "dive": "x", "rounds": 1000, "seed": 1, "spin_variance": 2.0,
          "mean_award": { "simulated": 0.97, "exact": 0.96, "z": 1.5, "within_three_se": true } }
        """;

    private static DiveInfo Dive(string id) => new(id, Config.Dives[id].Name, "", "", "", 1, Catalog.Parse(Solve, Simulate));

    [Fact]
    public void TheChanceOfAJackpotCoinIsTheChanceOfAtLeastOneInTheCratesOfADive()
    {
        Assert.Equal(0.0027968, Find.Chance(Config, Dive("Classic"), "Mini")!.Value, 12);
        // Minor is 80 and Major 20 of the 100,000: 0.3 × 0.0008 + 0.2 × (1 − 0.9992²), and 0.3 × 0.0002 + 0.2 × (1 − 0.9998²).
        Assert.Equal(0.000559872, Find.Chance(Config, Dive("Classic"), "Minor")!.Value, 12);
        Assert.Equal(0.000139992, Find.Chance(Config, Dive("Classic"), "Major")!.Value, 12);
    }

    [Fact]
    public void TheChanceOfTheGrandIsTheFullBoardChanceOfTheReport()
    {
        Assert.Equal(0.0001, Find.Chance(Config, Dive("Classic"), "Grand"));
    }

    [Fact]
    public void ADiveWithoutAFindInItsWeightsHasChanceZeroForIt()
    {
        Assert.Equal(0, Find.Chance(Config, Dive("Static"), "Major"));
        Assert.True(Find.Chance(Config, Dive("Static"), "Minor") > 0);
    }

    // A jettison takes cash crates and never a jackpot coin, so the crate count of the report does not give the chance of a coin on the final board.
    // The Grand is still the full board chance of the report, which is the one of best play: 1 in 2,624,299.
    [Fact]
    public void FreeDiveHasNoExactChanceForACoinButKeepsTheGrand()
    {
        var free = Catalog.Load(Config).Single(info => info.Id == "Free");

        Assert.All(new[] { "Mini", "Minor", "Major" }, name => Assert.Null(Find.Chance(Config, free, name)));
        Assert.Equal(2_624_299, (long)Math.Round(1 / Find.Chance(Config, free, "Grand")!.Value));
    }

    [Fact]
    public void ADiveWithBosunsHasNoExactChanceForACoinButKeepsTheGrand()
    {
        var crew = Config.Dives["Classic"] with { Landing = [new LandingEntry { Outcome = Outcome.Bosun, Numerator = 20_000 }] };
        var config = Config with { Dives = new Dictionary<string, DiveConfig>(Config.Dives) { ["Classic"] = crew } };

        Assert.Null(Find.Chance(config, Dive("Classic"), "Mini"));
        Assert.Equal(0.0001, Find.Chance(config, Dive("Classic"), "Grand"));
    }

    // The same chances worked out by a second program from the reports, and checked against three million simulated rounds of each dive,
    // where Classic's Mini came 37,180 times, which is 0.01239 against 0.01240 here.
    [Theory]
    [InlineData("Classic", "Mini", 81)]
    [InlineData("Classic", "Minor", 400)]
    [InlineData("Classic", "Major", 1599)]
    [InlineData("Classic", "Grand", 32541)]
    [InlineData("Static", "Mini", 139)]
    [InlineData("Static", "Minor", 666)]
    [InlineData("Tank", "Mini", 146)]
    [InlineData("Tank", "Minor", 697)]
    [InlineData("Tank", "Major", 3483)]
    [InlineData("Tank", "Grand", 65370)]
    public void TheShippedDivesLandAFindOnceInAboutThisManyDives(string id, string name, long every)
    {
        var chance = Find.Chance(Config, Catalog.Load(Config).First(info => info.Id == id), name)!.Value;

        Assert.Equal(every, (long)Math.Round(1 / chance));
    }
}
