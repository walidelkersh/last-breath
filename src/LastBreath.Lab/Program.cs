using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using LastBreath.Core;
using LastBreath.Core.Analysis;
using LastBreath.Core.Dives;
using LastBreath.Core.Tickets;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

// A round costs 20 units on the lattice of lab goal, so a unit is a twentieth of the bet.
const int GoalCost = 20;

const string usage = """
    usage: lab <command>

    commands:
      play --dive <classic|static|tank|free> --seed <number> [--policy <optimal|heuristic|naive|always>]
          Plays one round and prints every spin. Static is the Drift dive. Free answers each
          jettison offer by the policy, best play by default.
          Amounts are units, where one unit is a thousandth of the bet.
      solve --dive <classic,static,tank,free> | --all  [--policy <optimal|heuristic|naive|always|all>]
          Solves each dive exactly and writes reports/solve-<dive>.json.
          Money in a report is a multiple of the bet. The Free report holds all four ways of
          answering a jettison offer and the value of each answer at every offer; --policy only
          picks which of them are printed, and defaults to all.
      simulate --dive <classic,static,tank,free> --rounds <number> --seed <number> [--policy <optimal|heuristic|naive|always|all>]
          Plays the rounds with the real engine and checks the result against the exact solve:
          the mean award, hit frequency and mean spins within 3 standard errors, and chi-squares
          of the final crate count and of 12 award buckets. The first million rounds are also
          turned into tickets and validated. Writes reports/simulate-<dive>.json and exits 1
          if any check fails. Free runs each policy in turn, all four by default, checks its
          jettisons a round too, and tests its award buckets against a second run of the same
          length from the next seed, because Free has no exact award law.
      export-pool --dive <classic,static,tank,free> --tickets <number> [--seed <number>] [--policy <optimal|heuristic|naive|always>]
          Plays the rounds, turns each into a ticket, validates every ticket and fails unless all pass.
          Writes reports/pool/<dive>/TicketPool.json and PoolReport.txt. The seed defaults to 96706.
          A Free pool answers every offer by the policy, best play by default, and goes to
          reports/pool/free/<policy>/.
      tune --dive <classic,static,tank,free>
          Searches the exact solver for the integer crate numerator that puts each dive closest to a
          96% RTP, Free under optimal play, and reports the old and new numerator. It does not change
          the config.
      goal
          Solves the chance of reaching 2,000.00 from every balance when one bet is kept on Classic,
          Drift or Tank until the run ends, for each bet, and writes reports/goal.json. The page
          reads the chance it shows from that report.
      policy-gap
          Solves Free Dive under its four policies and writes docs/free-dive.md from the template
          scripts/templates/free-dive.md: what each answer to a jettison offer is worth, where best
          play draws the line, and where its gain over never jettisoning comes from.
    """;

if (args is ["-h" or "--help"])
{
    Console.WriteLine(usage);
    return 0;
}

if (args is ["play", ..])
    return Play();

if (args is ["solve", ..])
    return Solve();

if (args is ["simulate", ..])
    return Simulate();

if (args is ["export-pool", ..])
    return ExportPool();

if (args is ["tune", ..])
    return Tune();

if (args is ["goal"])
    return Goal();

if (args is ["policy-gap"])
{
    File.WriteAllText(PolicyGap.Output, PolicyGap.Render(ConfigLoader.LoadDefault(), File.ReadAllText(PolicyGap.Template).ReplaceLineEndings("\n")));
    Console.WriteLine($"wrote {PolicyGap.Output}");
    return 0;
}

if (args.Length > 0)
    Console.Error.WriteLine($"unknown command: {args[0]}");
Console.Error.WriteLine(usage);
return 1;

string? Option(string name)
{
    var at = Array.IndexOf(args, name);
    return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
}

string? KeyOf(string name) => name.ToLowerInvariant() switch
{
    "classic" => "Classic",
    "static" or "drift" => "Static",
    "tank" => "Tank",
    "free" => "Free",
    _ => null,
};

// The dives named in --dive as config keys, or null once the problem has been printed.
string[]? ChosenDives()
{
    var names = Option("--dive")?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    if (names is null or [])
    {
        Console.Error.WriteLine(usage);
        return null;
    }

    var keys = names.Select(KeyOf).ToArray();
    var unknown = Array.FindIndex(keys, key => key is null);
    if (unknown >= 0)
    {
        Console.Error.WriteLine($"unknown dive: {names[unknown]}");
        return null;
    }
    return keys!;
}

// The policies named in --policy, the fallback when it is missing, or null once the problem has been printed.
string[]? ChosenPolicies(string fallback, bool allowAll)
{
    var policy = Option("--policy") ?? fallback;
    if (allowAll && policy == "all") return FreePolicy.Names;
    if (FreePolicy.Names.Contains(policy)) return [policy];
    Console.Error.WriteLine($"unknown policy: {policy}");
    return null;
}

int Play()
{
    if (ChosenDives() is not { } chosen) return 1;
    if (chosen is not [var key] || !ulong.TryParse(Option("--seed"), out var seed))
    {
        Console.Error.WriteLine(usage);
        return 1;
    }
    if (ChosenPolicies(FreePolicy.Optimal, allowAll: false) is not [var policy]) return 1;

    var config = ConfigLoader.LoadDefault();
    var dive = config.Dives[key];
    var round = Engines.For(key, policy)(config, dive, new Pcg32Random(seed));
    var clockName = key == "Static" ? "spins" : "breaths";

    Console.WriteLine($"{dive.Name}, seed {seed}{(key == "Free" ? $", {policy} policy" : "")}");
    for (var spin = 1; spin <= round.Turns.Count; spin++)
    {
        var turn = round.Turns[spin - 1];
        if (turn.Jettison is { } crate)
            Console.WriteLine($"jettisoned {crate.Units} from cell {crate.Index}, {clockName} set to {config.Dives[key].JettisonRefillTo}");
        Console.WriteLine($"spin {spin}: won {turn.TurnWin}, {clockName} left {turn.ClockAfter}");
        foreach (var tank in turn.AirTanks)
            Console.WriteLine($"  air tank +{tank.Outcome.Breaths()} landed in cell {tank.Index} and cleared");
        for (var row = 0; row < Board.Rows; row++)
        {
            var cells = Enumerable.Range(0, Board.Columns).Select(column => turn.Cells[Board.Index(column, row)]);
            Console.WriteLine("  " + string.Join(' ', cells.Select(cell => (cell.IsEmpty ? "." : cell.Units.ToString()).PadLeft(6))));
        }
    }

    Console.WriteLine($"board {round.CoinWin}, grand {round.GrandWin}, award {round.Award}");
    return 0;
}

int Solve()
{
    var config = ConfigLoader.LoadDefault();
    var keys = args.Contains("--all") ? [.. config.Dives.Keys] : ChosenDives();
    if (keys is null) return 1;

    var policy = Option("--policy") ?? "all";
    if (policy != "all" && !FreePolicy.Names.Contains(policy))
    {
        Console.Error.WriteLine($"unknown policy: {policy}");
        return 1;
    }

    Directory.CreateDirectory("reports");
    foreach (var key in keys)
    {
        if (key == "Free")
        {
            SolveFree(config, policy == "all" ? FreePolicy.Names : [policy]);
            continue;
        }

        var name = key.ToLowerInvariant();
        var solution = Solvers.Solve(key, config, config.Dives[key]);
        var report = new
        {
            dive = name,
            rtp = solution.Rtp,
            e_a2 = solution.SecondMoment,
            sd = solution.Sd,
            hit_frequency = solution.HitFrequency,
            mean_spins = solution.MeanSpins,
            grand_probability = solution.GrandProbability,
            reachable_max = solution.ReachableMax,
            final_crate_probabilities = solution.FinalCrates,
            mean_crates = solution.MeanCrates,
            coin_mean = solution.CoinMean,
            coin_variance = solution.CoinVariance,
            config_hash = config.Hash(),
        };
        var path = Path.Combine("reports", $"solve-{name}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }) + "\n");
        Console.WriteLine($"{name}: rtp {solution.Rtp:F6}, sd {solution.Sd:F4}, hit {solution.HitFrequency:P3}, " +
            $"spins {solution.MeanSpins:F4}, grand 1 in {1 / solution.GrandProbability:N0}, max {solution.ReachableMax:N0}x, wrote {path}");
    }
    return 0;
}

// The report always holds all four policies and every offer; --policy only picks what is printed.
void SolveFree(GameConfig config, string[] printed)
{
    var solution = FreeSolver.Solve(config, config.Dives["Free"]);
    var report = new
    {
        dive = "free",
        policies = solution.Policies.ToDictionary(entry => entry.Key, entry => new
        {
            rtp = entry.Value.Rtp,
            e_a2 = entry.Value.SecondMoment,
            sd = entry.Value.Sd,
            hit_frequency = entry.Value.HitFrequency,
            mean_spins = entry.Value.MeanSpins,
            grand_probability = entry.Value.GrandProbability,
            final_crate_probabilities = entry.Value.FinalCrates,
            mean_crates = entry.Value.MeanCrates,
            offers = entry.Value.Offers,
            jettisons = entry.Value.Jettisons,
            declined_share = entry.Value.DeclinedShare,
        }),
        decisions = solution.Decisions.Select(decision => new
        {
            crates = decision.Offer.Crates,
            jettisons_left = decision.Offer.JettisonsLeft,
            lowest = decision.Offer.Lowest,
            keep = decision.Keep,
            jettison = decision.Jettison,
            action = decision.Jettisons ? "jettison" : "keep",
            occupancy = decision.Occupancy,
            occupancy_naive = decision.NaiveOccupancy,
        }),
        reachable_max = solution.ReachableMax,
        coin_mean = solution.CoinMean,
        coin_variance = solution.CoinVariance,
        config_hash = config.Hash(),
    };
    var path = Path.Combine("reports", "solve-free.json");
    File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }) + "\n");

    foreach (var name in printed)
    {
        var figures = solution.Policies[name];
        Console.WriteLine($"free, {name}: rtp {figures.Rtp:F6}, sd {figures.Sd:F4}, hit {figures.HitFrequency:P3}, spins {figures.MeanSpins:F4}, " +
            $"offers {figures.Offers:F4}, jettisons {figures.Jettisons:F4}, declined {figures.DeclinedShare:P2}, grand 1 in {1 / figures.GrandProbability:N0}");
    }
    Console.WriteLine($"free: max {solution.ReachableMax:N0}x, {solution.Decisions.Length} offers in the table, wrote {path}");
}

int Simulate()
{
    if (ChosenDives() is not { } keys) return 1;
    if (!long.TryParse(Option("--rounds"), out var rounds) || rounds < Simulator.MinimumRounds
        || !ulong.TryParse(Option("--seed"), out var seed))
    {
        Console.Error.WriteLine(usage);
        return 1;
    }

    if (ChosenPolicies("all", allowAll: true) is not { } policies) return 1;

    var config = ConfigLoader.LoadDefault();
    Directory.CreateDirectory("reports");

    // Each dive has its own stream, so running them side by side changes nothing but the time.
    var runs = keys.Where(key => key != "Free").AsParallel().AsOrdered().Select(key =>
    {
        var clock = Stopwatch.StartNew();
        var report = Simulator.Run(key, config, Solvers.Solve(key, config, config.Dives[key]), rounds, seed);
        return (Key: key, Report: report, Seconds: clock.Elapsed.TotalSeconds);
    }).ToList();

    foreach (var (key, report, seconds) in runs)
    {
        var path = Path.Combine("reports", $"simulate-{report.Dive}.json");
        File.WriteAllText(path, report.ToJson());
        Print($"{config.Dives[key].Name}, {report.Rounds:N0} rounds, seed {report.Seed}, {seconds:F1} s", report);
        Console.WriteLine($"  {(report.Passed ? "all checks pass" : "A CHECK FAILED")}, wrote {path}");
    }
    var passed = runs.All(run => run.Report.Passed);

    // Free plays its policies one after another, each a main run and a second run for the award buckets.
    if (keys.Contains("Free"))
    {
        var solution = FreeSolver.Solve(config, config.Dives["Free"]);
        var reports = new Dictionary<string, SimulationReport>();
        foreach (var policy in policies)
        {
            var clock = Stopwatch.StartNew();
            var report = reports[policy] = Simulator.RunFree(config, solution, policy, rounds, seed);
            Print($"{config.Dives["Free"].Name}, {policy}, {report.Rounds:N0} rounds, seed {report.Seed} and seed {report.ReferenceSeed} " +
                $"for the award buckets, {clock.Elapsed.TotalSeconds:F1} s", report);
            Console.WriteLine($"  {(report.Passed ? "all checks pass" : "A CHECK FAILED")}");
            passed &= report.Passed;
        }
        var path = Path.Combine("reports", "simulate-free.json");
        File.WriteAllText(path, SimulationReport.ToJson("free", reports));
        Console.WriteLine($"wrote {path}");
    }

    return passed ? 0 : 1;

    static void Print(string title, SimulationReport report)
    {
        Console.WriteLine(title);
        Console.WriteLine($"  {"",-24}{"simulated",12}{"exact",12}{"SE",11}{"z",8}");
        PrintMeasure("mean award", report.MeanAward);
        PrintMeasure("mean award, 100 batches", report.MeanAwardByBatches);
        PrintMeasure("hit frequency", report.HitFrequency);
        PrintMeasure("mean spins", report.MeanSpins);
        if (report.Jettisons is { } jettisons)
            PrintMeasure("jettisons a round", jettisons);
        Console.WriteLine($"  99% CI of the mean: textbook {report.MeanAward.Low99:F6} to {report.MeanAward.High99:F6}, " +
            $"batch means {report.MeanAwardByBatches.Low99:F6} to {report.MeanAwardByBatches.High99:F6}");
        Console.WriteLine($"  award SD {report.AwardSd:F4} (exact {report.ExactAwardSd:F4}), spins variance {report.SpinVariance:F6}");
        PrintChiSquare("final crate count", report.FinalCrates);
        PrintChiSquare(report.ReferenceSeed is null ? "award in 12 buckets" : "award in 12 buckets, against the second run", report.Award);
        Console.WriteLine($"  tickets: {report.TicketsChecked - report.TicketsInvalid:N0} of {report.TicketsChecked:N0} rounds validate" +
            (report.FirstInvalidTicket is null ? "" : $", the first failure was {report.FirstInvalidTicket}"));
        Console.WriteLine("  bucket edges, in multiples of the bet, both ends included: " +
            string.Join(", ", report.AwardBuckets.Select(bucket => $"{bucket.From:0.##} to {bucket.To:0.##}")));
    }

    static void PrintMeasure(string name, Measure measure) =>
        Console.WriteLine($"  {name,-24}{measure.Simulated,12:F6}{measure.Exact,12:F6}{measure.StandardError,11:G3}{measure.Z,8:F2}  {(measure.WithinThreeSe ? "pass" : "FAIL")}");

    static void PrintChiSquare(string name, ChiSquare test) =>
        Console.WriteLine($"  {name}: chi-square {test.Statistic:F2} on {test.Freedom} df, limit {test.Limit} (0.001 level), {(test.Passed ? "pass" : "FAIL")}");
}

int ExportPool()
{
    if (ChosenDives() is not { } keys) return 1;
    ulong seed = 96706;
    if (!long.TryParse(Option("--tickets"), out var count) || count < Simulator.MinimumRounds
        || (Option("--seed") is { } given && !ulong.TryParse(given, out seed)))
    {
        Console.Error.WriteLine(usage);
        return 1;
    }
    if (ChosenPolicies(FreePolicy.Optimal, allowAll: false) is not [var policy]) return 1;

    var config = ConfigLoader.LoadDefault();
    foreach (var key in keys)
    {
        var free = key == "Free";
        var directory = free ? Path.Combine("reports", "pool", "free", policy) : Path.Combine("reports", "pool", key.ToLowerInvariant());
        IExact exact = free
            ? FreeSolver.Solve(config, config.Dives[key]).Policies[policy]
            : Solvers.Solve(key, config, config.Dives[key]);
        try
        {
            var report = PoolExport.Write(key, config, exact, PoolExport.Play(key, config, count, seed, free ? policy : null), seed, directory);
            Console.WriteLine($"{report.DiveName}{(free ? $", {policy}" : "")}: {report.Valid} of {report.Count} valid, mean TotalWin {report.MeanTotalWin.Simulated:F4} " +
                $"against exact {report.MeanTotalWin.Exact:F4}, hit frequency {report.HitFrequency.Simulated:F5}, wrote {directory}");
        }
        catch (InvalidDataException failure)
        {
            Console.Error.WriteLine($"{config.Dives[key].Name}: {failure.Message}");
            return 1;
        }
    }
    return 0;
}

int Goal()
{
    const decimal start = 1000.00m, goal = 2000.00m;
    var config = ConfigLoader.LoadDefault();
    var total = Stopwatch.StartNew();
    var dives = new List<object>();
    foreach (var key in new[] { "Classic", "Static", "Tank" })
    {
        var clock = Stopwatch.StartNew();
        var award = Solvers.Solve(key, config, config.Dives[key]).AwardDistribution();
        var solver = new GoalSolver(award, GoalCost, config.Bets.Max(bet => OnLattice(goal, bet)));
        Console.WriteLine($"{config.Dives[key].Name}: {award.Count(chance => chance > 0):N0} awards, the first fall settled in {solver.LadderSteps} sweeps, " +
            $"factor error {solver.FactorError:E1}, {clock.Elapsed.TotalSeconds:F1} s");

        var bets = new List<object>();
        foreach (var bet in config.Bets)
        {
            clock.Restart();
            var top = OnLattice(goal, bet);
            var result = solver.Solve(top);
            var rounds = solver.Rounds(top).Values;
            var solved = clock.Elapsed.TotalSeconds;
            var residual = solver.DirectResidual(result.Values);
            var chance = result.Values;
            var (first, steps) = Tenths(chance);
            var from = chance[OnLattice(start, bet)];
            Console.WriteLine($"  {bet,5:F2}: {from * 100,9:F4}% from {start:N2}, {top - GoalCost,7:N0} states, residual {residual:E1}, " +
                $"runs up to {rounds.Max():N0} rounds, so the chance is within {residual * rounds.Max():E1}, {solved:F2} s");
            bets.Add(new
            {
                bet,
                states = top - GoalCost,
                from_start = from,
                rounds_from_start = rounds[OnLattice(start, bet)],
                residual,
                longest_run = rounds.Max(),
                tenths = new { first, steps },
            });
        }
        dives.Add(new { dive = key.ToLowerInvariant(), first_fall_sweeps = solver.LadderSteps, factor_error = solver.FactorError, bets });
    }

    var report = new { start, goal, dives, config_hash = config.Hash() };
    var options = new JsonSerializerOptions { WriteIndented = true, Converters = { new InlineArray() } };
    var path = Path.Combine("reports", "goal.json");
    File.WriteAllText(path, JsonSerializer.Serialize(report, options) + "\n");
    Console.WriteLine($"{total.Elapsed.TotalSeconds:F1} s in all, wrote {path}, {new FileInfo(path).Length:N0} bytes");
    return 0;

    // The chance as the page shows it, in tenths of a percent, rises with the balance, so it is kept as the tenths at a balance of one bet and
    // then, for each tenth more, how many units of a twentieth of the bet further up it is first reached. Two tenths at once give a step of 0.
    static (int First, int[] Steps) Tenths(double[] chance)
    {
        int Shown(int x) => (int)Math.Round(chance[x] * 1000, MidpointRounding.AwayFromZero);
        var first = Shown(GoalCost);
        var steps = new List<int>();
        var at = GoalCost;
        for (var x = GoalCost; x < chance.Length; x++)
        {
            var shown = Shown(x);
            if (shown < first + steps.Count) throw new InvalidOperationException($"the chance shown falls at {x}");
            while (first + steps.Count < shown)
            {
                steps.Add(x - at);
                at = x;
            }
        }
        return (first, [.. steps]);
    }
}

// A balance in units of a twentieth of the bet, rounded down. A round costs 20 of them.
static int OnLattice(decimal balance, decimal bet) => (int)decimal.Floor(balance * GoalCost / bet);

int Tune()
{
    if (ChosenDives() is not { } keys) return 1;

    var config = ConfigLoader.LoadDefault();
    foreach (var key in keys)
    {
        var tuning = Tuner.Tune(key, config);
        var under = key == "Free" ? " under optimal play" : "";
        var change = tuning.New == tuning.Old ? "unchanged" : "changed";
        Console.WriteLine($"{config.Dives[key].Name}: numerator {tuning.Old:N0} to {tuning.New:N0} ({change}), " +
            $"RTP{under} {tuning.RtpBefore * 100:F6}% to {tuning.RtpAfter * 100:F6}%, " +
            $"distance from 96% {Math.Abs(tuning.RtpBefore - Tuner.Target) * 100:F6} pp to {Math.Abs(tuning.RtpAfter - Tuner.Target) * 100:F6} pp");
    }
    return 0;
}

// Writes an array of whole numbers on one line, so that a long list in a report does not take a line for each number.
sealed class InlineArray : JsonConverter<int[]>
{
    public override int[] Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();

    public override void Write(Utf8JsonWriter writer, int[] value, JsonSerializerOptions options) =>
        writer.WriteRawValue("[" + string.Join(",", value) + "]");
}
