using System.Text.Json;
using LastBreath.Core;
using LastBreath.Core.Analysis;
using LastBreath.Web;

namespace LastBreath.Tests;

// The page shows the chance of reaching the goal from reports/goal.json and never solves it, so these tests hold what it shows to a fresh solve.
[Trait("Category", "Client")]
public sealed class GoalOddsTests
{
    private static readonly GameConfig Default = ConfigLoader.LoadDefault();

    [Fact]
    public void TheReportIsForThisConfigThisRunAndEveryBetOfTheThreeDivesWithAFixedLaw()
    {
        using var report = JsonDocument.Parse(Catalog.Resource("goal.json"));
        var root = report.RootElement;

        Assert.Equal(Default.Hash(), root.GetProperty("config_hash").GetString());
        Assert.Equal(Run.Start, root.GetProperty("start").GetDecimal());
        Assert.Equal(Run.Goal, root.GetProperty("goal").GetDecimal());
        var dives = root.GetProperty("dives").EnumerateArray().ToArray();
        Assert.Equal(["classic", "static", "tank"], dives.Select(dive => dive.GetProperty("dive").GetString()));
        foreach (var dive in dives)
        {
            var bets = dive.GetProperty("bets").EnumerateArray().ToArray();
            Assert.Equal(Default.Bets, bets.Select(bet => bet.GetProperty("bet").GetDecimal()));
            Assert.All(bets, bet => Assert.True(bet.GetProperty("residual").GetDouble() < 1e-12));
        }
    }

    // Every cent from one bet up to the goal, for every dive and bet: the page shows the exact chance of a fresh solve rounded to a tenth of a
    // percent. A balance between two points of the lattice has the chance of the point under it, because a walk from there stays the same
    // distance above that point, and the goal and the bet are both on the lattice. The solve is right to about 1e-9, so a chance within 1e-9
    // of half a tenth may round either way.
    [Theory]
    [InlineData("Classic")]
    [InlineData("Static")]
    [InlineData("Tank")]
    public void AtEveryBalanceThePageShowsTheExactChanceRoundedToATenthOfAPercent(string id)
    {
        var odds = GoalOdds.Load();
        var award = Solvers.Solve(id, Default, Default.Dives[id]).AwardDistribution();
        var solver = new GoalSolver(award, 20, (int)(Run.Goal * 20 / Default.Bets.Min()));

        foreach (var bet in Default.Bets)
        {
            var chance = solver.Solve((int)(Run.Goal * 20 / bet)).Values;
            for (var cents = (int)(bet * 100); cents < Run.Goal * 100; cents++)
            {
                var balance = cents / 100m;
                var exact = chance[(int)decimal.Floor(balance * 20 / bet)] * 1000;
                var rounded = (int)Math.Round(exact, MidpointRounding.AwayFromZero);
                var shown = odds.Tenths(id, bet, balance);
                if (Math.Abs(exact - Math.Floor(exact) - 0.5) > 1e-6) Assert.True(shown == rounded, $"{id} at {bet} from {balance}: shows {shown} tenths, the exact chance is {exact} tenths");
                else Assert.InRange(shown!.Value, rounded - 1, rounded);
            }
        }
    }

    // From 1,000 the chance rises from 0.20 to 2.00, falls at 4.00 and rises again at 10.00. At 2.00 one Grand reaches the goal from any balance,
    // at 4.00 a run is half as long and sees half as many, and at 10.00 a Major of 1,000.00 nearly reaches it on its own.
    [Fact]
    public void OnClassicFromAThousandTheChanceIsNotLargerForEveryLargerBet()
    {
        var odds = GoalOdds.Load();
        var shown = Default.Bets.Select(bet => GoalOdds.Shown(odds.Tenths("Classic", bet, Run.Start)!.Value, bet, Run.Start, brief: true));

        Assert.Equal(["0.1%", "2.3%", "14.0%", "19.2%", "12.8%", "19.2%"], shown);
    }

    [Fact]
    public void FreeDiveHasNoChanceBecauseItsAwardDependsOnTheCalls()
    {
        Assert.Null(GoalOdds.Load().Tenths("Free", 1.00m, Run.Start));
    }

    // A small table: 3 tenths at a balance of one bet, then 4 at 25 units, 5 and 6 together at 30, and 7 at 40. A unit is a twentieth of the bet.
    [Theory]
    [InlineData("2.00", 3)]
    [InlineData("2.49", 3)]
    [InlineData("2.50", 4)]
    [InlineData("2.99", 4)]
    [InlineData("3.00", 6)]
    [InlineData("3.99", 6)]
    [InlineData("4.00", 7)]
    [InlineData("1999.99", 7)]
    [InlineData("1.99", 0)]
    public void TheTenthsAreCountedFromTheStepsOfTheReport(string balance, int tenths)
    {
        var odds = GoalOdds.Parse("""{ "dives": [ { "dive": "classic", "bets": [ { "bet": 2.00, "tenths": { "first": 3, "steps": [5, 5, 0, 10] } } ] } ] }""");

        Assert.Equal(tenths, odds.Tenths("Classic", 2.00m, decimal.Parse(balance, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Null(odds.Tenths("Classic", 4.00m, 100m));
    }

    [Theory]
    [InlineData(192, "19.2%", "19.2%")]
    [InlineData(1, "0.1%", "0.1%")]
    [InlineData(0, "under 0.1%", "<0.1%")]
    public void TheChanceIsShownToATenthOfAPercentAndNeverAsNothingWhenTheBetCanBePaid(int tenths, string line, string chip)
    {
        Assert.Equal(line, GoalOdds.Shown(tenths, 1.00m, 5.00m));
        Assert.Equal(chip, GoalOdds.Shown(tenths, 1.00m, 5.00m, brief: true));
        Assert.Equal("0%", GoalOdds.Shown(0, 10.00m, 5.00m));
    }
}
