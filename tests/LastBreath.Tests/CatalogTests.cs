using LastBreath.Core;
using LastBreath.Web;

namespace LastBreath.Tests;

[Trait("Category", "Client")]
public sealed class CatalogTests
{
    private const string Solve = """
        { "dive": "x", "rtp": 0.96, "sd": 6.5, "hit_frequency": 0.8, "mean_spins": 7.5,
          "grand_probability": 0.0001, "mean_crates": 3,
          "final_crate_probabilities": [0.5, 0.3, 0.2] }
        """;

    private const string Simulate = """
        { "dive": "x", "rounds": 10000000, "seed": 1, "spin_variance": 2.0,
          "mean_award": { "simulated": 0.97, "exact": 0.96, "z": 1.5, "within_three_se": true } }
        """;

    [Fact]
    public void FiguresComeFromTheSolveAndSimulateReports()
    {
        var figures = Catalog.Parse(Solve, Simulate);

        Assert.Equal(0.96, figures.Rtp);
        Assert.Equal(6.5, figures.Sd);
        Assert.Equal(0.8, figures.HitFrequency);
        Assert.Equal(0.97, figures.SimulatedRtp);
        Assert.Equal(1.5, figures.SimulatedZ);
        Assert.Equal(10_000_000, figures.SimulatedRounds);
        Assert.Equal([0.5, 0.3, 0.2], figures.FinalCrates);
    }

    [Fact]
    public void TheGrandOddsAreOneOverTheProbabilityAndTheLengthRoundsHalvesUp()
    {
        var figures = Catalog.Parse(Solve, Simulate);

        Assert.Equal(10_000, figures.GrandOdds);
        Assert.Equal("about 8 spins", figures.TypicalLength);
    }

    // Drift always plays six spins, so its variance is 0. Tank's mean is 5.0089 and yet its rounds vary (variance 2.02), so it is about 5.
    [Theory]
    [InlineData(0.0, 6.0, "6 spins")]
    [InlineData(0.005, 6.0, "6 spins")]
    [InlineData(0.01, 6.0, "about 6 spins")]
    [InlineData(2.02, 5.0089, "about 5 spins")]
    [InlineData(17.3, 7.40, "about 7 spins")]
    public void TheTypicalLengthSaysAboutUnlessTheLengthOfARoundDoesNotVary(double variance, double mean, string printed)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var solve = Solve.Replace("\"mean_spins\": 7.5", $"\"mean_spins\": {mean.ToString(invariant)}");
        var simulate = Simulate.Replace("\"spin_variance\": 2.0", $"\"spin_variance\": {variance.ToString(invariant)}");

        Assert.Equal(printed, Catalog.Parse(solve, simulate).TypicalLength);
    }

    [Fact]
    public void TheSpinVarianceComesFromTheSimulateReport()
    {
        Assert.Equal(2.0, Catalog.Parse(Solve, Simulate).SpinVariance);
    }

    [Fact]
    public void EachCardShowsTheNameFromTheConfigAndANinetySixPercentRtp()
    {
        var dives = Catalog.Load(ConfigLoader.LoadDefault());

        Assert.Equal(["Classic Dive", "Drift Dive", "Tank Dive", "Free Dive"], dives.Select(dive => dive.Name));
        Assert.All(dives, dive => Assert.Equal("96.00%", Format.Percent(dive.Figures.Rtp)));
    }

    [Fact]
    public void VolatilityLabelsFollowTheOrderOfTheExactSdPerRound()
    {
        var dives = Catalog.Load(ConfigLoader.LoadDefault());

        var bySd = dives.OrderBy(dive => dive.Figures.Sd).Select(dive => dive.Volatility);

        Assert.Equal(["Low", "Low to medium", "Low to medium", "Medium"], bySd);
        Assert.Equal([1, 2, 2, 3], dives.OrderBy(dive => dive.Figures.Sd).Select(dive => dive.Waves));
        Assert.Equal(["Drift Dive", "Free Dive", "Tank Dive", "Classic Dive"], dives.OrderBy(dive => dive.Figures.Sd).Select(dive => dive.Name));
    }

    // Free's reports keep each way of answering the offers under policies. The figures of a card are those of best play, as the report of
    // a flat dive would give, and the other policies are kept for the Math panel.
    private const string FreeSolve = """
        { "dive": "free",
          "policies": {
            "optimal": { "rtp": 0.96, "sd": 3.1, "hit_frequency": 0.5, "mean_spins": 7.0, "grand_probability": 0.0000004,
                         "final_crate_probabilities": [0.5, 0.3, 0.2], "jettisons": 0.7, "declined_share": 0.34 },
            "naive":   { "rtp": 0.92, "sd": 2.8, "hit_frequency": 0.6, "mean_spins": 5.6, "grand_probability": 0.0000003,
                         "final_crate_probabilities": [0.4, 0.4, 0.2], "jettisons": 0, "declined_share": 1 } } }
        """;

    private const string FreeSimulate = """
        { "dive": "free",
          "policies": {
            "optimal": { "rounds": 10000000, "spin_variance": 19.2,
                         "mean_award": { "simulated": 0.9597, "exact": 0.96, "z": -0.25, "within_three_se": true } },
            "naive":   { "rounds": 10000000, "spin_variance": 9.7,
                         "mean_award": { "simulated": 0.918, "exact": 0.92, "z": 0.03, "within_three_se": true } } } }
        """;

    [Fact]
    public void AReportThatKeepsPoliciesGivesTheFiguresOfBestPlayAndKeepsEachPolicy()
    {
        var figures = Catalog.Parse(FreeSolve, FreeSimulate);

        Assert.Equal((0.96, 3.1, 0.5, 0.9597, 10_000_000), (figures.Rtp, figures.Sd, figures.HitFrequency, figures.SimulatedRtp, figures.SimulatedRounds));
        Assert.Equal([0.5, 0.3, 0.2], figures.FinalCrates);
        Assert.Equal(19.2, figures.SpinVariance);
        Assert.Equal(["optimal", "naive"], figures.Policies.Select(policy => policy.Name));
        Assert.Equal((0.92, 2.8, 0.6, 5.6, 0.0, 1.0), figures.Naive is { } naive ? (naive.Rtp, naive.Sd, naive.HitFrequency, naive.MeanSpins, naive.Jettisons, naive.DeclinedShare) : default);
    }

    [Fact]
    public void AFlatReportHasNoPoliciesAndNoNaiveFigure()
    {
        var figures = Catalog.Parse(Solve, Simulate);

        Assert.Empty(figures.Policies);
        Assert.Null(figures.Naive);
    }

    // The numbers of the card are the ones the report holds, 95.9963% for best play and 91.8038% for never jettisoning, and the others have none.
    [Fact]
    public void FreeDiveCardShowsBestPlayAndNeverJettisoningFromTheFrozenReport()
    {
        var free = Catalog.Load(ConfigLoader.LoadDefault()).Single(dive => dive.Id == "Free");

        Assert.Equal("96.00%", Format.Percent(free.Figures.Rtp));
        Assert.Equal("91.80%", Format.Percent(free.Figures.Naive!.Rtp));
        Assert.Equal("about 7 spins", free.Figures.TypicalLength);
        Assert.Equal(["optimal", "heuristic", "naive", "always"], free.Figures.Policies.Select(policy => policy.Name));
        Assert.All(Catalog.Load(ConfigLoader.LoadDefault()).Where(dive => dive.Id != "Free"), dive => Assert.Null(dive.Figures.Naive));
    }

    [Theory]
    [InlineData(1000, "1,000.00")]
    [InlineData(0.05, "0.05")]
    [InlineData(12.5, "12.50")]
    public void CreditsAlwaysShowTwoDecimalsAndGroupThousands(double value, string expected) =>
        Assert.Equal(expected, Format.Credits((decimal)value));
}
