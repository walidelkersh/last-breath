using LastBreath.Core;
using LastBreath.Core.Analysis;
using LastBreath.Core.Dives;
using Xunit.Abstractions;

namespace LastBreath.Tests;

[Trait("Category", "Analysis")]
public sealed class FreeSolverTests(ITestOutputHelper output)
{
    private static readonly GameConfig Default = ConfigLoader.LoadDefault();
    private static readonly DiveConfig Free = Default.Dives["Free"];
    private static readonly FreeSolution Solved = FreeSolver.Solve(Default, Free);

    private static Decision At(int crates, int jettisonsLeft, params int[] lowest) =>
        Solved.Decisions.Single(decision => decision.Offer.Crates == crates && decision.Offer.JettisonsLeft == jettisonsLeft && decision.Offer.Lowest.SequenceEqual(lowest));

    [Theory]
    [InlineData(FreePolicy.Optimal)]
    [InlineData(FreePolicy.Heuristic)]
    [InlineData(FreePolicy.Naive)]
    [InlineData(FreePolicy.Always)]
    public void TheLowestTiersLoseNothingAgainstTheFullBoardComposition(string policy)
    {
        var (rtp, square) = FullComposition(policy);
        var figures = Solved.Policies[policy];

        output.WriteLine($"{policy}: rtp {figures.Rtp - rtp:E2} apart, E[A^2] {figures.SecondMoment - square:E2} apart");
        Assert.Equal(rtp, figures.Rtp, 1e-12);
        Assert.Equal(1, figures.SecondMoment / square, 1e-12);
    }

    // With 14 crates and one breath, keeping is one spin of one cell: it lands with chance p, and then
    // the board is full and pays the crate and the Grand.
    [Fact]
    public void KeepingFourteenCratesOnTheLastBreathIsOneSpinForTheGrand()
    {
        var p = Free.Chance(Outcome.Crate);

        Assert.Equal(p * (Solved.CoinMean + 1_000), At(14, 1, 250).Keep, 1e-12);
        Assert.Equal(p * (Solved.CoinMean + 1_000), At(14, 2, 250, 250).Keep, 1e-12);
    }

    // Worked examples from a throwaway floating-point model I wrote before this solver, at a crate chance
    // one in a million higher, so they agree to within 0.001. A quarter-bet crate is worth throwing away
    // to restart an empty board with two breaths, and a half-bet crate is not.
    [Theory]
    [InlineData(1, new[] { 250 }, 0.384, 0.479, true)]
    [InlineData(1, new[] { 500 }, 0.374, 0.229, false)]
    [InlineData(3, new[] { 250, 250 }, 0.282, 0.358, true)]
    [InlineData(5, new[] { 250, 250 }, 0.209, 0.182, false)]
    public void TheWorkedExamplesOfTheRulesHold(int crates, int[] lowest, double keep, double jettison, bool jettisons)
    {
        var decision = At(crates, 2, lowest);

        Assert.Equal(keep, decision.Keep, 0.001);
        Assert.Equal(jettison, decision.Jettison, 0.001);
        Assert.Equal(jettisons, decision.Jettisons);
    }

    [Fact]
    public void BestPlayDumpsAQuarterBetCrateOnABoardOfOneToFourCratesAndNothingElse()
    {
        Assert.All(Solved.Decisions, decision =>
            Assert.Equal(decision.Offer.Lowest[0] == 250 && decision.Offer.Crates <= 4, decision.Jettisons));
    }

    [Fact]
    public void TheGapToNaivePlayIsTheMarginsWeightedByHowOftenANaivePlayerMeetsThem()
    {
        var gap = Solved.Policies[FreePolicy.Optimal].Rtp - Solved.Policies[FreePolicy.Naive].Rtp;

        var margins = Solved.Decisions.Sum(decision => decision.NaiveOccupancy * Math.Max(0, decision.Jettison - decision.Keep));

        Assert.Equal(gap, margins, 1e-14);
    }

    [Fact]
    public void TheOffersMetGoingForwardAddUpToTheOffersCountedBackward()
    {
        var optimal = Solved.Policies[FreePolicy.Optimal];
        var naive = Solved.Policies[FreePolicy.Naive];

        Assert.Equal(optimal.Offers, Solved.Decisions.Sum(decision => decision.Occupancy), 1e-14);
        Assert.Equal(optimal.Jettisons, Solved.Decisions.Where(decision => decision.Jettisons).Sum(decision => decision.Occupancy), 1e-14);
        Assert.Equal(naive.Offers, Solved.Decisions.Sum(decision => decision.NaiveOccupancy), 1e-14);
        Assert.All(Solved.Decisions.Where(decision => decision.Offer.JettisonsLeft < 2), decision => Assert.Equal(0, decision.NaiveOccupancy));
    }

    [Fact]
    public void EachFixedPolicyAnswersAsItSaysAndNoneBeatsBestPlay()
    {
        var policies = Solved.Policies;

        Assert.Equal(0, policies[FreePolicy.Naive].Jettisons);
        Assert.Equal(1, policies[FreePolicy.Naive].DeclinedShare);
        Assert.Equal(0, policies[FreePolicy.Always].DeclinedShare, 1e-15);
        Assert.All(policies.Values, figures => Assert.True(figures.Rtp <= policies[FreePolicy.Optimal].Rtp));
        Assert.All(policies.Values, figures => Assert.Equal(1, figures.FinalCrates.Sum(), 1e-14));
        Assert.Equal(2_500, Solved.ReachableMax);
    }

    // The targets of the design: 96% within 0.005 percentage points under best play, the heuristic at
    // 95% or more, a standard deviation of 2.5 to 4 bets, a hit frequency of 45% to 60%, 6 to 8 spins,
    // and best play declining 20% to 40% of the offers.
    [Fact]
    public void TheShippedDiveMeetsItsTargets()
    {
        var optimal = Solved.Policies[FreePolicy.Optimal];

        Assert.InRange(optimal.Rtp, 0.96 - 0.00005, 0.96 + 0.00005);
        Assert.True(Solved.Policies[FreePolicy.Heuristic].Rtp >= 0.95);
        Assert.InRange(optimal.Sd, 2.5, 4);
        Assert.InRange(optimal.HitFrequency, 0.45, 0.60);
        Assert.InRange(optimal.MeanSpins, 6, 8);
        Assert.InRange(optimal.DeclinedShare, 0.20, 0.40);
    }

    // Each offer is built the way the engine builds it, from a board: the cheapest crates, then crates
    // worth 3x if the board holds more cash than jettisons left, or Minis if it holds no more cash.
    [Fact]
    public void TheBestPlayLookupGivesTheSolversAnswerAtEveryOfferAnEngineCanMake()
    {
        Assert.Equal(335, Solved.Decisions.Length);
        Assert.All(Solved.Decisions, decision =>
        {
            var board = new Board();
            var lowest = decision.Offer.Lowest;
            var filler = lowest.Length < decision.Offer.JettisonsLeft ? new Cell(CellKind.Jackpot, 5_000) : new Cell(CellKind.Cash, 3_000);
            for (var index = 0; index < decision.Offer.Crates; index++)
                board[index] = index < lowest.Length ? new Cell(CellKind.Cash, lowest[index]) : filler;

            var offer = FreeDive.OfferOn(board, decision.Offer.JettisonsLeft)!;

            Assert.Same(decision, Solved.At(offer));
            Assert.Equal(decision.Jettisons, Solved.BestPlay(offer));
        });
        Assert.Throws<ArgumentException>(() => Solved.At(new Offer(3, 2, [50, 100])));
    }

    [Theory]
    [InlineData(FreePolicy.Optimal, 404UL)]
    [InlineData(FreePolicy.Heuristic, 505UL)]
    public void EngineAgreesWithTheExactSolve(string policy, ulong seed)
    {
        const int rounds = 200_000;
        var play = Engines.For("Free", policy);
        var figures = Solved.Policies[policy];

        var random = new Pcg32Random(seed);
        var total = 0.0;
        var hits = 0;
        var crates = new long[Board.Size + 1];
        for (var round = 0; round < rounds; round++)
        {
            var played = play(Default, Free, random);
            total += played.Award / 1000.0;
            if (played.Award > 0) hits++;
            crates[played.Board.Occupied]++;
        }

        var mean = total / rounds;
        var meanError = figures.Sd / Math.Sqrt(rounds);
        var hitError = Math.Sqrt(figures.HitFrequency * (1 - figures.HitFrequency) / rounds);
        var chiSquare = ChiSquare.Of(figures.FinalCrates.Select((chance, count) => (chance * rounds, crates[count])));
        output.WriteLine($"{policy}: mean {mean:F5} vs {figures.Rtp:F5}, hit {(double)hits / rounds:F5} vs {figures.HitFrequency:F5}, " +
            $"chi-square {chiSquare.Statistic:F2} on {chiSquare.Freedom} df");

        Assert.InRange(mean, figures.Rtp - 4 * meanError, figures.Rtp + 4 * meanError);
        Assert.InRange((double)hits / rounds, figures.HitFrequency - 4 * hitError, figures.HitFrequency + 4 * hitError);
        Assert.True(chiSquare.Passed);
    }

    // The same game solved over the whole composition of the board: how many crates of each tier it
    // holds, 490,314 boards of up to 15 crates over the heavy table's 8 tiers. Nothing is compressed
    // here. A spin is solved by the cell at which the first crate lands, and after it a[r] is the
    // expected award still to come with r cells left to draw, so this is a different route from the
    // solver's fold as well.
    private static (double Rtp, double Square) FullComposition(string policy)
    {
        var weights = Default.WeightTables[Free.WeightTable];
        int[] tiers = [.. Enumerable.Range(0, weights.Length).Where(tier => weights[tier] > 0)];
        var kinds = tiers.Length;
        var value = tiers.Select(tier => Default.Units(tier) / 1000.0).ToArray();
        var chance = tiers.Select(tier => weights[tier] / (double)GameConfig.WeightTotal).ToArray();
        var p = Free.Chance(Outcome.Crate);
        var q = 1 - p;
        var grand = Default.Grand / 1000.0;
        int refill = Free.RefillTo!.Value, jettisonRefill = Free.JettisonRefillTo!.Value, limit = Free.JettisonLimit!.Value;

        // A board is a count per tier, four bits each.
        var boards = new List<uint>();
        void Enumerate(int kind, int left, uint board)
        {
            if (kind == kinds) { boards.Add(board); return; }
            for (var count = 0; count <= left; count++) Enumerate(kind + 1, left - count, board | (uint)count << (4 * kind));
        }
        Enumerate(0, Board.Size, 0);
        var index = new Dictionary<uint, int>(boards.Count);
        for (var i = 0; i < boards.Count; i++) index[boards[i]] = i;

        int Count(int kind, int i) => (int)(boards[i] >> (4 * kind) & 15);
        var crates = boards.Select((_, i) => Enumerable.Range(0, kinds).Sum(kind => Count(kind, i))).ToArray();
        var up = new int[boards.Count, kinds];
        var cheapest = new int[boards.Count];
        var without = new int[boards.Count];
        var offset = new int[boards.Count + 1];
        for (var i = 0; i < boards.Count; i++)
        {
            for (var kind = 0; kind < kinds; kind++)
                up[i, kind] = crates[i] < Board.Size ? index[boards[i] + (1u << (4 * kind))] : -1;
            cheapest[i] = Enumerable.Range(0, kinds).FirstOrDefault(kind => tiers[kind] < Default.CashLadder.Length && Count(kind, i) > 0, -1);
            without[i] = cheapest[i] < 0 ? -1 : index[boards[i] - (1u << (4 * cheapest[i]))];
            offset[i + 1] = offset[i] + Board.Size - crates[i] + 1;
        }
        var byCrates = Enumerable.Range(0, boards.Count).GroupBy(i => crates[i]).OrderByDescending(group => group.Key).ToArray();

        var award = new double[4][];
        var square = new double[4][];
        double[] afterAward = [], afterSquare = [];
        var a = new double[offset[^1]];
        var b = new double[offset[^1]];
        for (var j = 0; j <= limit; j++)
        {
            for (var o = 1; o <= 3; o++) (award[o], square[o]) = (new double[boards.Count], new double[boards.Count]);
            foreach (var level in byCrates)
            foreach (var i in level)
            {
                var empty = Board.Size - crates[i];
                if (empty == 0)
                {
                    (a[offset[i]], b[offset[i]]) = (grand, grand * grand);
                    continue;
                }

                // The first crate lands in the k-th empty cell with chance q^(k-1) p, and r = empty - k cells are left.
                double spin = 0, spinSquare = 0, missed = 1;
                for (var r = empty - 1; r >= 0; r--, missed *= q)
                for (var kind = 0; kind < kinds; kind++)
                {
                    var next = offset[up[i, kind]] + r;
                    var w = missed * p * chance[kind];
                    spin += w * (value[kind] + a[next]);
                    spinSquare += w * (value[kind] * value[kind] + 2 * value[kind] * a[next] + b[next]);
                }

                // One breath: the last spin, unless the offer is taken.
                (award[1][i], square[1][i]) = (spin, spinSquare);
                if (j > 0 && cheapest[i] >= 0)
                {
                    var crate = value[cheapest[i]];
                    var after = without[i];
                    var jettison = -crate + afterAward[after];
                    var thrown = policy switch
                    {
                        FreePolicy.Optimal => jettison > spin,
                        FreePolicy.Heuristic => crate <= 0.25,
                        FreePolicy.Naive => false,
                        _ => true,
                    };
                    if (thrown)
                        (award[1][i], square[1][i]) = (jettison, crate * crate - 2 * crate * afterAward[after] + afterSquare[after]);
                }
                for (var o = 2; o <= 3; o++)
                {
                    award[o][i] = spin + missed * award[o - 1][i];
                    square[o][i] = spinSquare + missed * square[o - 1][i];
                }

                (a[offset[i]], b[offset[i]]) = (award[refill][i], square[refill][i]);
                for (var r = 1; r <= empty; r++)
                {
                    double ar = q * a[offset[i] + r - 1], br = q * b[offset[i] + r - 1];
                    for (var kind = 0; kind < kinds; kind++)
                    {
                        var next = offset[up[i, kind]] + r - 1;
                        ar += p * chance[kind] * (value[kind] + a[next]);
                        br += p * chance[kind] * (value[kind] * value[kind] + 2 * value[kind] * a[next] + b[next]);
                    }
                    (a[offset[i] + r], b[offset[i] + r]) = (ar, br);
                }
            }
            (afterAward, afterSquare) = (award[jettisonRefill], square[jettisonRefill]);
        }

        var root = index[0];
        return (award[Free.StartingClock][root], square[Free.StartingClock][root]);
    }
}
