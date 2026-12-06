using LastBreath.Core;
using LastBreath.Core.Analysis;

namespace LastBreath.Tests;

[Trait("Category", "Analysis")]
public sealed class GoalSolverTests
{
    private static readonly GameConfig Default = ConfigLoader.LoadDefault();

    // A fair coin that wins or loses one unit: h(x) = x / G, and a run lasts x(G − x) rounds on average. It has no drift, which is the hardest
    // case for the law of the first fall, and its runs are long for so few states, so the error can be up to 400 times the residual of 5e-15.
    [Fact]
    public void AFairCoinReachesTheGoalWithChanceBalanceOverGoal()
    {
        const int goal = 40;
        var solver = new GoalSolver([0.5, 0, 0.5], cost: 1, goal);
        var result = solver.Solve(goal);
        var rounds = solver.Rounds(goal);

        for (var x = 0; x < goal; x++)
        {
            Assert.Equal((double)x / goal, result.Values[x], 1e-11);
            Assert.Equal(x * (goal - x), rounds.Values[x], 1e-8);
        }
        Assert.True(solver.DirectResidual(result.Values) < 1e-12);
    }

    // A biased coin: h(x) = (1 − r^x) / (1 − r^G) with r = q / p, for a coin that loses on average and for one that wins.
    [Theory]
    [InlineData(0.45)]
    [InlineData(0.55)]
    public void ABiasedCoinFollowsTheGamblersRuin(double win)
    {
        const int goal = 60;
        var solver = new GoalSolver([1 - win, 0, win], cost: 1, goal);
        var result = solver.Solve(goal);
        var r = (1 - win) / win;

        for (var x = 0; x < goal; x++)
            Assert.Equal((1 - Math.Pow(r, x)) / (1 - Math.Pow(r, goal)), result.Values[x], 1e-12);
    }

    // A walk shaped like the game, a round that costs several units against awards with a long upper tail, solved here by Gaussian elimination
    // of the whole matrix. The goal is far shorter than the largest award, so the cut at the goal matters.
    [Theory]
    [InlineData(3, 61, 1)]
    [InlineData(5, 140, 2)]
    [InlineData(20, 400, 3)]
    public void TheSolveMatchesGaussianEliminationOfTheWholeSystem(int cost, int goal, int seed)
    {
        var random = new System.Random(seed);
        var award = new double[cost * 30];
        for (var k = 0; k < award.Length; k++)
            award[k] = k < 2 * cost ? random.NextDouble() * (2 * cost - k) / cost : random.NextDouble() < 0.1 ? random.NextDouble() / (4 * k) : 0;
        var scale = award.Sum();
        var mean = 0.0;
        for (var k = 0; k < award.Length; k++)
        {
            award[k] /= scale;
            mean += k * award[k];
        }
        Assert.True(mean < cost, "the test walk should drift down like the game");

        var expected = Dense(award, cost, goal);
        var result = new GoalSolver(award, cost, goal).Solve(goal);

        for (var x = 0; x < goal; x++)
            Assert.Equal(expected[x], result.Values[x], 1e-12);
    }

    // The figure that plain Gauss-Seidel sweeps converged to at 1e-12, after 3,594 sweeps over the 3,980 states.
    [Fact]
    public void ClassicAtTenFromAThousandIsTheGaussSeidelFigure()
    {
        var award = Solvers.Solve("Classic", Default, Default.Dives["Classic"]).AwardDistribution();
        var result = new GoalSolver(award, 20, 4_000).Solve(4_000);

        Assert.Equal(0.191839, result.Values[2_000], 5e-7);
    }

    // Every dive at every bet: the equations hold to 1e-12 when summed directly, the chance stays in [0, 1] and never falls as the balance rises.
    [Theory]
    [InlineData("Classic")]
    [InlineData("Static")]
    [InlineData("Tank")]
    public void EveryBetSolvesToASmallResidualAndAChanceThatRisesWithTheBalance(string id)
    {
        var award = Solvers.Solve(id, Default, Default.Dives[id]).AwardDistribution();
        var solver = new GoalSolver(award, 20, 200_000);

        foreach (var goal in new[] { 200_000, 100_000, 40_000, 20_000, 10_000, 4_000 })
        {
            var chance = solver.Solve(goal).Values;
            Assert.True(solver.DirectResidual(chance) < 1e-12, $"goal {goal}");
            for (var x = 0; x < goal; x++)
            {
                Assert.InRange(chance[x], -1e-12, 1 + 1e-12);
                if (x > 0) Assert.True(chance[x] >= chance[x - 1] - 1e-12, $"goal {goal}: the chance falls at {x}");
            }
        }
    }

    // Runs played by drawing each award from the distribution, with a fixed seed, against the exact chance at 4.00 and 10.00 from 1,000.
    [Theory]
    [InlineData("Classic", 10_000, 4_000)]
    [InlineData("Tank", 10_000, 10_000)]
    public void RunsDrawnFromTheAwardDistributionAgreeWithTheExactChance(string id, int runs, int goal)
    {
        var award = Solvers.Solve(id, Default, Default.Dives[id]).AwardDistribution();
        var exact = new GoalSolver(award, 20, goal).Solve(goal).Values[goal / 2];

        var cumulative = new double[award.Length];
        var sum = 0.0;
        for (var k = 0; k < award.Length; k++) cumulative[k] = sum += award[k];
        var random = new System.Random(7);
        var reached = 0;
        for (var run = 0; run < runs; run++)
        {
            var balance = goal / 2;
            while (balance >= 20 && balance < goal)
            {
                var k = Array.BinarySearch(cumulative, random.NextDouble() * sum);
                balance += (k < 0 ? ~k : k) - 20;
            }
            if (balance >= goal) reached++;
        }

        var share = (double)reached / runs;
        var error = Math.Sqrt(exact * (1 - exact) / runs);
        Assert.True(Math.Abs(share - exact) < 4 * error, $"{share:P2} reached against {exact:P2} exact, standard error {error:P2}");
    }

    private static double[] Dense(double[] award, int cost, int goal)
    {
        var n = goal - cost;
        var a = new double[n, n + 1];
        for (var y = 0; y < n; y++)
        {
            a[y, y] += 1;
            for (var k = 0; k < award.Length; k++)
            {
                var next = y - cost + k;
                if (next >= n) a[y, n] += award[k];
                else if (next >= 0) a[y, next] -= award[k];
            }
        }
        for (var col = 0; col < n; col++)
        {
            var best = col;
            for (var row = col + 1; row < n; row++)
                if (Math.Abs(a[row, col]) > Math.Abs(a[best, col])) best = row;
            for (var j = 0; j <= n; j++) (a[col, j], a[best, j]) = (a[best, j], a[col, j]);
            for (var row = 0; row < n; row++)
            {
                if (row == col || a[row, col] == 0) continue;
                var factor = a[row, col] / a[col, col];
                for (var j = col; j <= n; j++) a[row, j] -= factor * a[col, j];
            }
        }
        var chance = new double[goal];
        for (var y = 0; y < n; y++) chance[y + cost] = a[y, n] / a[y, y];
        return chance;
    }
}
