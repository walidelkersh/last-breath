using LastBreath.Core;
using LastBreath.Core.Analysis;
using LastBreath.Core.Dives;
using LastBreath.Web;

namespace LastBreath.Tests;

[Trait("Category", "Client")]
public sealed class DailyTests
{
    private static readonly GameConfig Config = ConfigLoader.LoadDefault();
    private static readonly Advice Table = Advice.Load();

    private static IEnumerable<string> DaysOf(int year) =>
        Enumerable.Range(0, new DateOnly(year, 12, 31).DayOfYear).Select(offset => new DateOnly(year, 1, 1).AddDays(offset).ToString("yyyy-MM-dd"));

    // Keeps every crate until the round asks, as the search for a seed does, and says whether it asked.
    private static bool Asks(ulong seed)
    {
        var free = new FreeRound(Config, Config.Dives["Free"], new Pcg32Random(seed));
        while (free.Offer is null && !free.Round.IsOver) free.Spin(false);
        return free.Offer is not null;
    }

    // FNV-1a 64 of "last-breath-daily-" and the date, worked out apart from the code with a script and checked there against the published value
    // for "a", 0xaf63dc4c8601ec8c.
    [Theory]
    [InlineData("2026-12-05", 6901990384230486243UL)]
    [InlineData("2027-01-01", 4065841820658193352UL)]
    public void TheHashOfADayIsFnvOneA(string day, ulong expected)
    {
        Assert.Equal(expected, Daily.Hash(day));
    }

    [Fact]
    public void ADayHasTheSameSeedEveryTimeAndADifferentSeedFromEveryOtherDayOfTheYear()
    {
        var seeds = DaysOf(2026).Select(day => Daily.Seed(Config, day).Seed).ToArray();

        Assert.Equal(seeds, DaysOf(2026).Select(day => Daily.Seed(Config, day).Seed));
        Assert.Equal(365, seeds.Distinct().Count());
    }

    [Fact]
    public void TheSeedIsTheHashPlusTheRetriesAndTheHashAloneWhenItAsksAtOnce()
    {
        var days = DaysOf(2026).Select(day => (Day: day, Found: Daily.Seed(Config, day))).ToArray();

        foreach (var (day, (seed, retries)) in days)
        {
            Assert.Equal(unchecked(Daily.Hash(day) + (ulong)retries), seed);
            Assert.Equal(retries == 0, Asks(Daily.Hash(day)));
        }
        Assert.Contains(days, found => found.Found.Retries > 0);
    }

    // The count that docs/game-design.md gives. It is a fact of the calendar and of the hash, and not an estimate.
    [Fact]
    public void ALaterSeedIsNeededOnOneHundredAndThirtyThreeDaysOf2026()
    {
        var later = DaysOf(2026).Count(day => Daily.Seed(Config, day).Retries > 0);

        Assert.Equal(133, later);
    }

    [Theory]
    [InlineData(2026)]
    [InlineData(2028)]
    public void EveryDayOfTheYearHasAnOfferBeforeTheFirstAnswer(int year)
    {
        foreach (var day in DaysOf(year))
        {
            var free = Daily.Round(Config, day);
            while (free.Offer is null && !free.Round.IsOver) free.Spin(false);

            Assert.True(free.Offer is not null, $"{day} never asks");
        }
    }

    [Theory]
    [InlineData("2026-12-05", true)]
    [InlineData("2028-02-29", true)]
    [InlineData("2027-02-29", false)]
    [InlineData("2026-13-01", false)]
    [InlineData("2026-12-5", false)]
    [InlineData("5 Dec 2026", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyADateInTheFormOfYearMonthDayIsADay(string? text, bool expected)
    {
        Assert.Equal(expected, Daily.IsDay(text));
    }

    [Theory]
    [InlineData("2026-12-05", "2026-12-04")]
    [InlineData("2026-03-01", "2026-02-28")]
    [InlineData("2028-03-01", "2028-02-29")]
    [InlineData("2026-05-01", "2026-04-30")]
    [InlineData("2027-01-01", "2026-12-31")]
    public void TheDayBeforeFollowsTheCalendar(string day, string before)
    {
        Assert.Equal(before, Daily.Before(day));
    }

    // Offers worked by hand in docs/free-dive.md: one 0.25 crate with two jettisons left is worth 0.384 kept and 0.479 jettisoned, and one 0.50 crate
    // with two left 0.373 kept and 0.229 jettisoned.
    private static readonly Offer Quarter = new(1, 2, [250]);
    private static readonly Offer Half = new(1, 2, [500]);

    [Fact]
    public void TheBetterAnswerGivesUpNothingAndTheOtherGivesUpTheGap()
    {
        var jettisonQuarter = new Mark(Table.At(Quarter), true);
        var keepQuarter = new Mark(Table.At(Quarter), false);
        var jettisonHalf = new Mark(Table.At(Half), true);

        Assert.Equal((0.0, true), (jettisonQuarter.Gap, jettisonQuarter.Best));
        Assert.InRange(keepQuarter.Gap, 0.479 - 0.384 - 0.001, 0.479 - 0.384 + 0.001);
        Assert.False(keepQuarter.Best);
        Assert.InRange(jettisonHalf.Gap, 0.373 - 0.229 - 0.001, 0.373 - 0.229 + 0.001);
        Assert.False(jettisonHalf.Best);
    }

    [Fact]
    public void AnExactTieIsABestCallEitherWay()
    {
        var tie = new Decision(new Offer(1, 1, [250]), 0.3, 0.3, 0, 0);

        Assert.True(new Mark(tie, true).Best);
        Assert.True(new Mark(tie, false).Best);
        Assert.Equal(0.0, new Mark(tie, true).Gap);
    }

    [Fact]
    public void CallsCountTheOffersTheBestOnesAndWhatTheOthersGaveUp()
    {
        var calls = new Calls(Table);

        calls.Answer(Quarter, true);
        calls.Answer(Half, true);
        calls.Answer(Half, false);

        Assert.Equal((3, 2), (calls.Offers, calls.Right));
        Assert.InRange(calls.Given, 0.143, 0.145);
        Assert.Equal(new[] { true, true, false }, calls.Marks.Select(mark => mark.Jettisoned));
    }

    [Fact]
    public void CallsThatAreAllBestGiveUpNothing()
    {
        var calls = new Calls(Table);

        calls.Answer(Quarter, true);
        calls.Answer(Half, false);

        Assert.Equal((2, 2, 0.0), (calls.Offers, calls.Right, calls.Given));
    }

    // The log, with days begun and finished.
    private static Log Played(Log log, string day, decimal multiple = 1.00m) => log.Begin(day).Finish(day, multiple, ScoredOnce());

    private static Calls ScoredOnce()
    {
        var calls = new Calls(Table);
        calls.Answer(Quarter, true);
        return calls;
    }

    [Fact]
    public void ABegunDayIsLeftUntilItIsFinished()
    {
        var begun = Log.Empty.Begin("2026-12-05");

        Assert.Equal(new DailyRecord("2026-12-05", 0, 0, 0, 0, true, 1), begun.Played("2026-12-05"));
        Assert.Null(begun.BestDaily);

        var finished = begun.Finish("2026-12-05", 3.20m, ScoredOnce());

        Assert.Equal(new DailyRecord("2026-12-05", 3.20m, 1, 1, 0, false, 1), finished.Played("2026-12-05"));
        Assert.Single(finished.Dailies);
        Assert.Equal(finished.Played("2026-12-05"), finished.BestDaily);
    }

    [Fact]
    public void FinishingADayThatWasNeverBegunIsRefused()
    {
        Assert.Throws<ArgumentException>(() => Log.Empty.Finish("2026-12-05", 1.00m, ScoredOnce()));
    }

    [Fact]
    public void TheBestDailyChangesOnlyForAHigherAward()
    {
        var log = Played(Played(Played(Log.Empty, "2026-12-05", 3.20m), "2026-12-06", 1.00m), "2026-12-07", 5.50m);

        Assert.Equal(("2026-12-07", 5.50m), (log.BestDaily!.Day, log.BestDaily.Multiple));
        Assert.Equal("2026-12-07", Played(log, "2026-12-08", 5.50m).BestDaily!.Day);
        Assert.Null(Log.Empty.Begin("2026-12-05").Finish("2026-12-05", 0m, new Calls(Table)).BestDaily);
    }

    [Fact]
    public void OnlyTheLastSevenDaysAreKeptNewestFirstAndTheBestOneStays()
    {
        var log = Played(Log.Empty, "2026-12-01", 50.00m);
        for (var day = 2; day <= 9; day++) log = Played(log, $"2026-12-{day:00}");

        Assert.Equal(Enumerable.Range(3, 7).Reverse().Select(day => $"2026-12-{day:00}"), log.Dailies.Select(entry => entry.Day));
        Assert.Equal("2026-12-01", log.BestDaily!.Day);
        Assert.Equal(9, log.Streak("2026-12-09"));
    }

    [Fact]
    public void ADailyLeavesTheRunsAndTheBestRoundOfTheLogAsTheyWere()
    {
        var run = (Run.Fresh with { Balance = 2000.00m }).Begin(1.00m).Settle("Classic Dive", 3.00m, 0.20m);
        var before = Log.Empty.Add(run);

        var after = Played(before, "2026-12-05", 9.00m);

        Assert.Equal((before.Runs, before.Goals, before.Dives, before.Best), (after.Runs, after.Goals, after.Dives, after.Best));
        Assert.Equal(before.Last, after.Last);
        Assert.Equal(before.Finds, after.Finds);
    }

    [Fact]
    public void TheStreakCountsConsecutiveDaysAcrossTheEndOfAMonth()
    {
        var log = Log.Empty;
        foreach (var day in new[] { "2026-01-30", "2026-01-31", "2026-02-01" }) log = Played(log, day);

        Assert.Equal(3, log.Streak("2026-02-01"));
    }

    [Theory]
    [InlineData("2026-02-27", "2026-02-28", "2026-03-01")]
    [InlineData("2028-02-28", "2028-02-29", "2028-03-01")]
    [InlineData("2026-12-30", "2026-12-31", "2027-01-01")]
    public void TheStreakRunsOnAcrossTheEndOfAMonthAndOfAYear(string first, string second, string third)
    {
        var log = Played(Played(Played(Log.Empty, first), second), third);

        Assert.Equal(3, log.Streak(third));
        Assert.Equal(new[] { 3, 2, 1 }, log.Dailies.Select(entry => entry.Streak));
    }

    [Fact]
    public void ALeapDayIsNotSkippedAndAMissedDayStartsTheStreakAgain()
    {
        // 2027 has no 29 February, so 28 February and 1 March are neighbours there. 2028 has one, so they are two days apart.
        Assert.Equal(2, Played(Played(Log.Empty, "2027-02-28"), "2027-03-01").Streak("2027-03-01"));
        Assert.Equal(1, Played(Played(Log.Empty, "2028-02-28"), "2028-03-01").Streak("2028-03-01"));
        Assert.Equal(1, Played(Played(Log.Empty, "2026-12-30"), "2027-01-01").Streak("2027-01-01"));
    }

    [Fact]
    public void AStreakIsKeptThroughTheDayAfterTheLastDayPlayedAndThenIsGone()
    {
        var log = Played(Played(Log.Empty, "2026-12-31"), "2027-01-01");

        Assert.Equal(2, log.Streak("2027-01-01"));
        Assert.Equal(2, log.Streak("2027-01-02"));
        Assert.Equal(0, log.Streak("2027-01-03"));
        Assert.Equal(0, Log.Empty.Streak("2027-01-01"));
    }

    [Fact]
    public void ADayThatWasLeftStillCountsAsPlayed()
    {
        var log = Log.Empty.Begin("2026-12-05").Begin("2026-12-06");

        Assert.Equal(2, log.Streak("2026-12-06"));
    }

    [Fact]
    public void TheStreakSurvivesTheDaysThatAreDropped()
    {
        var log = Log.Empty;
        for (var day = 1; day <= 12; day++) log = Played(log, $"2026-12-{day:00}");

        Assert.Equal(Log.KeptDays, log.Dailies.Length);
        Assert.Equal(12, log.Streak("2026-12-12"));
    }

    [Fact]
    public void TheShareLineHoldsTheDateTheAwardTheCallsAndTheAddressOfThePage()
    {
        var record = new DailyRecord("2026-12-05", 3.20m, 2, 2, 0, false, 1);

        Assert.Equal(
            "Last Breath daily, 5 Dec 2026: 3.20× bet, best call 2 of 2. https://walidelkersh.github.io/last-breath/",
            Daily.Share(record, "https://walidelkersh.github.io/last-breath/"));
        Assert.Equal(
            "Last Breath daily, 1 Jan 2027: 0.00× bet, best call 1 of 3. http://localhost:4174/",
            Daily.Share(new DailyRecord("2027-01-01", 0, 3, 1, 0.144, false, 4), "http://localhost:4174/"));
    }

    // A log with a run in it, as the page stored it before there was a daily.
    private const string Before = """
        {"runs":4,"goals":1,"dives":120,"best":{"multiple":21.65,"dive":"Classic Dive","bet":1.00},"last":[{"balance":0.10,"dives":30,"bet":40.00,"returned":38.00,"best":null,"pending":0,"end":"Bust","newBest":false}]}
        """;

    [Fact]
    public void ALogStoredBeforeThereWasADailyLoadsWholeWithNoDays()
    {
        var log = Log.Load(Before, Config);

        Assert.Equal((4, 1, 120), (log.Runs, log.Goals, log.Dives));
        Assert.Single(log.Last);
        Assert.Empty(log.Dailies);
        Assert.Null(log.BestDaily);
        Assert.Equal(0, log.Streak("2026-12-05"));
    }

    [Fact]
    public void DaysSurviveBeingSavedAndLoadedBesideTheRuns()
    {
        var log = Played(Played(Log.Load(Before, Config), "2026-12-05", 3.20m), "2026-12-06", 0.50m);

        var loaded = Log.Load(log.Save(), Config);

        Assert.Equal(log.Dailies, loaded.Dailies);
        Assert.Equal(log.BestDaily, loaded.BestDaily);
        Assert.Equal((4, 1, 120), (loaded.Runs, loaded.Goals, loaded.Dives));
        Assert.Contains("\"dailies\":[{\"day\":\"2026-12-06\"", log.Save());
    }

    [Fact]
    public void ALogWithADayBegunButNotFinishedLoadsItAsLeft()
    {
        var loaded = Log.Load(Log.Empty.Begin("2026-12-05").Save(), Config);

        Assert.True(loaded.Played("2026-12-05")!.Left);
    }

    [Theory]
    [InlineData("\"day\":\"2026-12-06\"", "\"day\":\"2026-02-30\"")]
    [InlineData("\"day\":\"2026-12-06\"", "\"day\":\"6 Dec 2026\"")]
    [InlineData("\"day\":\"2026-12-06\"", "\"day\":\"2026-12-05\"")]
    [InlineData("\"multiple\":0.50", "\"multiple\":-1")]
    [InlineData("\"multiple\":0.50", "\"multiple\":99999")]
    [InlineData("\"right\":1", "\"right\":2")]
    [InlineData("\"given\":0", "\"given\":-0.5")]
    [InlineData("\"streak\":2", "\"streak\":0")]
    [InlineData("\"left\":false", "\"left\":true")]
    public void DaysThatTheGameCouldNeverHaveWrittenAreDroppedAndTheRestOfTheLogIsKept(string from, string to)
    {
        var json = Played(Played(Log.Load(Before, Config), "2026-12-05", 3.20m), "2026-12-06", 0.50m).Save();
        Assert.Contains(from, json);

        var loaded = Log.Load(json.Replace(from, to), Config);

        Assert.Empty(loaded.Dailies);
        Assert.Null(loaded.BestDaily);
        Assert.Equal((4, 1, 120), (loaded.Runs, loaded.Goals, loaded.Dives));
    }

    [Fact]
    public void MoreThanSevenDaysAreRefusedAndAnEmptyListLoads()
    {
        const string day = """{"day":"2026-12-0X","multiple":1.00,"offers":1,"right":1,"given":0,"left":false,"streak":1}""";
        string Stored(int listed) => Before[..^1] + ",\"dailies\":[" + string.Join(",", Enumerable.Range(1, listed).Select(number => day.Replace("X", number.ToString()))) + "]}";

        Assert.Equal(7, Log.Load(Stored(7), Config).Dailies.Length);
        Assert.Empty(Log.Load(Stored(8), Config).Dailies);
        Assert.Equal(4, Log.Load(Stored(8), Config).Runs);
        Assert.Empty(Log.Load(Before[..^1] + ",\"dailies\":[]}", Config).Dailies);
        Assert.Empty(Log.Load(Before[..^1] + ",\"dailies\":null}", Config).Dailies);
    }
}
