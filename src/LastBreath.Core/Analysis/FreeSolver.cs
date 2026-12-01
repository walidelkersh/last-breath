using LastBreath.Core.Dives;

namespace LastBreath.Core.Analysis;

// The exact figures of Free Dive under one way of answering the offers. Money is a multiple of the bet.
// The award is not a function of the final crate count here, because a jettison takes the cheapest
// crate, so the RTP and E[A^2] are solved directly and not from P(N = m).
public sealed record PolicyFigures(
    double Rtp,
    double SecondMoment,
    double HitFrequency,
    double MeanSpins,
    double[] FinalCrates,
    double Offers,
    double Jettisons) : IExact
{
    public double Sd => Math.Sqrt(SecondMoment - Rtp * Rtp);

    public double GrandProbability => FinalCrates[Board.Size];

    public double MeanCrates => Enumerable.Range(0, FinalCrates.Length).Sum(m => m * FinalCrates[m]);

    // The share of offers kept, weighted by how often each offer comes.
    public double DeclinedShare => 1 - Jettisons / Offers;
}

// One offer and what each answer is worth from there on, with best play afterwards: the expected
// award still to come, counted from the board as it stands, so a jettison starts at minus the crate.
// Occupancy is the chance a round meets this offer under optimal play, and NaiveOccupancy under naive play.
public sealed record Decision(Offer Offer, double Keep, double Jettison, double Occupancy, double NaiveOccupancy)
{
    // An exact tie keeps.
    public bool Jettisons => Jettison > Keep;
}

public sealed record FreeSolution(
    IReadOnlyDictionary<string, PolicyFigures> Policies,
    Decision[] Decisions,
    double CoinMean,
    double CoinVariance,
    double ReachableMax)
{
    private readonly Dictionary<string, Decision> _byOffer = Decisions.ToDictionary(decision => Key(decision.Offer));

    // What each answer to this offer is worth, which is also the advice a client can show.
    public Decision At(Offer offer) => _byOffer.TryGetValue(Key(offer), out var decision)
        ? decision
        : throw new ArgumentException($"no offer of {Key(offer)} in the solver's table", nameof(offer));

    public bool BestPlay(Offer offer) => At(offer).Jettisons;

    // The answer to every offer under a named policy.
    public Func<Offer, bool> Answer(string policy) => policy switch
    {
        FreePolicy.Optimal => BestPlay,
        FreePolicy.Heuristic => FreePolicy.DumpTheCheapest,
        FreePolicy.Naive => FreePolicy.Keep,
        FreePolicy.Always => FreePolicy.Jettison,
        _ => throw new ArgumentException($"unknown policy '{policy}'", nameof(policy)),
    };

    private static string Key(Offer offer) => $"{offer.Crates} crates, {offer.JettisonsLeft} left, lowest {string.Join(',', offer.Lowest)}";
}

// State (n, o, j, L): crates on the board, breaths left, jettisons left, and the tiers of the lowest
// min(j, cash crates) cash crates. At most j more crates can go, and each one is the lowest at the
// time, so L decides every future jettison and the rest of the board only adds to the award. A spin
// folds the empty cells one at a time over (crates landed, new L), carrying for each the chance and
// the chance-weighted sum and square of the value that landed. Every move raises n, lowers o, or
// lowers j, so one pass in the order j ascending, n descending, o ascending solves a policy.
public static class FreeSolver
{
    public static FreeSolution Solve(GameConfig config, DiveConfig dive)
    {
        var space = new Space(config, dive);
        var naive = space.Evaluate(FreePolicy.Keep);
        var optimal = space.Evaluate(null);
        var policies = new Dictionary<string, PolicyFigures>
        {
            [FreePolicy.Optimal] = optimal.Figures,
            [FreePolicy.Heuristic] = space.Evaluate(FreePolicy.DumpTheCheapest).Figures,
            [FreePolicy.Naive] = naive.Figures,
            [FreePolicy.Always] = space.Evaluate(FreePolicy.Jettison).Figures,
        };

        var decisions = space.Offers
            .Select(state => new Decision(space.OfferAt(state), optimal.Keep[state], optimal.Jettison[state], optimal.Occupancy[state], naive.Occupancy[state]))
            .ToArray();

        var coins = space.Coins;
        var mean = coins.Sum(coin => coin.Chance * coin.Value);
        var variance = coins.Sum(coin => coin.Chance * Math.Pow(coin.Value - mean, 2));
        var reachable = Board.Size * coins.Max(coin => coin.Value) + config.Grand / 1000.0;

        return new FreeSolution(policies, decisions, mean, variance, reachable);
    }

    private sealed record Evaluation(PolicyFigures Figures, double[] Keep, double[] Jettison, double[] Occupancy);

    // The outcomes of one spin: crates landed, the new lowest tiers, and the chance with the
    // chance-weighted sum and square of the value that landed.
    private readonly record struct Outcome(int Landed, int Lowest, double Chance, double Sum, double Square);

    private sealed class Space
    {
        private readonly GameConfig _config;
        private readonly int _refill;
        private readonly int _jettisonRefill;
        private readonly int _start;
        private readonly double _grand;
        public (int Tier, double Value, double Chance)[] Coins { get; }
        private readonly double _crate;
        private readonly List<(int N, int O, int J, int L)> _states = [];
        private readonly Dictionary<(int N, int O, int J, int L), int> _index = [];
        private readonly Dictionary<(int N, int J, int L), Outcome[]> _spins = [];

        public Space(GameConfig config, DiveConfig dive)
        {
            _config = config;
            _refill = dive.RefillTo ?? throw new ArgumentException("a free dive needs a refill value", nameof(dive));
            _jettisonRefill = dive.JettisonRefillTo ?? throw new ArgumentException("a free dive needs a refill after a jettison", nameof(dive));
            var limit = dive.JettisonLimit ?? throw new ArgumentException("a free dive needs a jettison limit", nameof(dive));
            _start = dive.StartingClock;
            _grand = config.Grand / 1000.0;
            _crate = dive.Chance(Core.Outcome.Crate);
            var weights = config.WeightTables[dive.WeightTable];
            Coins = [.. Enumerable.Range(0, weights.Length).Where(tier => weights[tier] > 0)
                .Select(tier => (tier, config.Units(tier) / 1000.0, (double)weights[tier] / GameConfig.WeightTotal))];
            var top = Math.Max(_start, Math.Max(_refill, _jettisonRefill));

            // States in the order a round can move through them: j descending, n ascending, o descending.
            int[] cash = [.. Coins.Select(coin => coin.Tier).Where(tier => tier < config.CashLadder.Length)];
            for (var j = limit; j >= 0; j--)
            for (var n = 0; n < Board.Size; n++)
            foreach (var lowest in Lowest(cash, Math.Min(j, n)))
            for (var o = top; o >= 1; o--)
            {
                _index[(n, o, j, lowest)] = _states.Count;
                _states.Add((n, o, j, lowest));
            }
            Root = _index[(0, _start, limit, 0)];
        }

        public int Root { get; }

        public IEnumerable<int> Offers => Enumerable.Range(0, _states.Count).Where(IsOffer)
            .OrderByDescending(state => _states[state].J).ThenBy(state => _states[state].N).ThenBy(state => Order(_states[state].L));

        public Offer OfferAt(int state) =>
            new(_states[state].N, _states[state].J, [.. Tiers(_states[state].L).Select(_config.Units)]);

        // A null policy is the optimal one: the answer with the higher expected award, keep on a tie.
        public Evaluation Evaluate(Func<Offer, bool>? policy)
        {
            var count = _states.Count;
            var award = new double[count];
            var square = new double[count];
            var final = new double[count][];
            var spins = new double[count];
            var offers = new double[count];
            var jettisons = new double[count];
            var keep = new double[count];
            var jettison = new double[count];
            var jettisoned = new bool[count];

            for (var state = count - 1; state >= 0; state--)
            {
                var (n, o, j, lowest) = _states[state];
                final[state] = new double[Board.Size + 1];
                foreach (var outcome in Spin(n, j, lowest))
                {
                    var crates = n + outcome.Landed;
                    var clock = outcome.Landed == 0 ? o - 1 : _refill;
                    if (crates == Board.Size)
                    {
                        award[state] += outcome.Sum + _grand * outcome.Chance;
                        square[state] += outcome.Square + 2 * _grand * outcome.Sum + _grand * _grand * outcome.Chance;
                        final[state][crates] += outcome.Chance;
                        continue;
                    }
                    if (clock == 0)
                    {
                        final[state][crates] += outcome.Chance;
                        continue;
                    }
                    var next = _index[(crates, clock, j, outcome.Lowest)];
                    award[state] += outcome.Sum + outcome.Chance * award[next];
                    square[state] += outcome.Square + 2 * outcome.Sum * award[next] + outcome.Chance * square[next];
                    for (var m = 0; m <= Board.Size; m++)
                        final[state][m] += outcome.Chance * final[next][m];
                    spins[state] += outcome.Chance * spins[next];
                    offers[state] += outcome.Chance * offers[next];
                    jettisons[state] += outcome.Chance * jettisons[next];
                }
                spins[state] += 1;

                if (!IsOffer(state)) continue;
                var after = AfterJettison(state);
                var crate = _config.Units(Tiers(lowest)[0]) / 1000.0;
                keep[state] = award[state];
                jettison[state] = -crate + award[after];
                offers[state] += 1;
                jettisoned[state] = policy is null ? jettison[state] > keep[state] : policy(OfferAt(state));
                if (!jettisoned[state]) continue;
                award[state] = jettison[state];
                square[state] = crate * crate - 2 * crate * award[after] + square[after];
                final[state] = final[after];
                spins[state] = spins[after];
                offers[state] = 1 + offers[after];
                jettisons[state] = 1 + jettisons[after];
            }

            var occupancy = new double[count];
            occupancy[Root] = 1;
            for (var state = 0; state < count; state++)
            {
                if (occupancy[state] == 0) continue;
                if (jettisoned[state])
                {
                    occupancy[AfterJettison(state)] += occupancy[state];
                    continue;
                }
                var (n, o, j, lowest) = _states[state];
                foreach (var outcome in Spin(n, j, lowest))
                {
                    var crates = n + outcome.Landed;
                    var clock = outcome.Landed == 0 ? o - 1 : _refill;
                    if (crates < Board.Size && clock > 0)
                        occupancy[_index[(crates, clock, j, outcome.Lowest)]] += outcome.Chance * occupancy[state];
                }
            }

            var figures = new PolicyFigures(award[Root], square[Root], 1 - final[Root][0], spins[Root], final[Root], offers[Root], jettisons[Root]);
            return new Evaluation(figures, keep, jettison, occupancy);
        }

        private bool IsOffer(int state) => _states[state] is (_, 1, > 0, > 0);

        private int AfterJettison(int state)
        {
            var (n, _, j, lowest) = _states[state];
            return _index[(n - 1, _jettisonRefill, j - 1, Code(Tiers(lowest).Skip(1)))];
        }

        // Folds the empty cells one at a time. A cash crate joins the lowest tiers if it is among the
        // j lowest; a jackpot coin never does.
        private Outcome[] Spin(int n, int j, int lowest)
        {
            if (_spins.TryGetValue((n, j, lowest), out var known)) return known;

            var fold = new Dictionary<(int Landed, int Lowest), (double Chance, double Sum, double Square)> { [(0, lowest)] = (1, 0, 0) };
            for (var empty = Board.Size - n; empty > 0; empty--)
            {
                var next = new Dictionary<(int Landed, int Lowest), (double Chance, double Sum, double Square)>();
                foreach (var ((landed, code), (chance, sum, square)) in fold)
                {
                    Add(next, (landed, code), (1 - _crate) * chance, (1 - _crate) * sum, (1 - _crate) * square);
                    foreach (var (tier, value, weight) in Coins)
                    {
                        var p = _crate * weight;
                        var joined = tier < _config.CashLadder.Length ? Code(Tiers(code).Append(tier).Order().Take(j)) : code;
                        Add(next, (landed + 1, joined), p * chance, p * (sum + value * chance), p * (square + 2 * value * sum + value * value * chance));
                    }
                }
                fold = next;
            }

            return _spins[(n, j, lowest)] = [.. fold.Select(entry => new Outcome(entry.Key.Landed, entry.Key.Lowest, entry.Value.Chance, entry.Value.Sum, entry.Value.Square))];

            static void Add(Dictionary<(int, int), (double, double, double)> into, (int, int) key, double chance, double sum, double square)
            {
                var (c, s, q) = into.GetValueOrDefault(key);
                into[key] = (c + chance, s + sum, q + square);
            }
        }

        // Every ascending list of up to `most` cash tiers, as codes.
        private static IEnumerable<int> Lowest(int[] cash, int most)
        {
            IEnumerable<int[]> lists = [[]];
            var all = new List<int[]>(lists);
            for (var length = 1; length <= most; length++)
            {
                lists = [.. lists.SelectMany(list => cash.Where(tier => list.Length == 0 || tier >= list[^1]).Select(tier => (int[])[.. list, tier]))];
                all.AddRange(lists);
            }
            return all.Select(list => Code(list));
        }

        // An ascending list of tiers packed four bits a tier, each stored plus one so 0 is the empty list.
        private static int Code(IEnumerable<int> tiers) => tiers.Reverse().Aggregate(0, (code, tier) => code << 4 | (tier + 1));

        private static int[] Tiers(int code)
        {
            var tiers = new List<int>();
            for (; code != 0; code >>= 4) tiers.Add((code & 15) - 1);
            return [.. tiers];
        }

        private static string Order(int code) => string.Join(',', Tiers(code).Select(tier => tier.ToString("D2")));
    }
}
