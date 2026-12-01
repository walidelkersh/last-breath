using System.Text.Json;
using System.Text.Json.Serialization;
using LastBreath.Core.Dives;
using LastBreath.Core.Tickets;

namespace LastBreath.Core.Analysis;

// Everything a run measured against the exact solve. Money is a multiple of the bet. Nothing here
// depends on the clock or the machine, so one seed gives the same report every time. Free also names
// its policy, the seed of the second run its award buckets are tested against, and its jettisons.
public sealed record SimulationReport(
    string Dive,
    long Rounds,
    ulong Seed,
    string ConfigHash,
    Measure MeanAward,
    Measure MeanAwardByBatches,
    Measure HitFrequency,
    Measure MeanSpins,
    double AwardSd,
    double ExactAwardSd,
    double SpinVariance,
    ChiSquare FinalCrates,
    long[] FinalCrateCounts,
    ChiSquare Award,
    AwardBucket[] AwardBuckets,
    long TicketsChecked,
    long TicketsInvalid,
    string? FirstInvalidTicket,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Policy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? ReferenceSeed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Measure? Jettisons = null)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public bool Passed =>
        MeanAward.WithinThreeSe && MeanAwardByBatches.WithinThreeSe && HitFrequency.WithinThreeSe
        && MeanSpins.WithinThreeSe && FinalCrates.Passed && Award.Passed && TicketsInvalid == 0
        && (Jettisons?.WithinThreeSe ?? true);

    public string ToJson() => JsonSerializer.Serialize(this, Json) + "\n";

    // Free's runs, one per policy, in one file.
    public static string ToJson(string dive, IReadOnlyDictionary<string, SimulationReport> policies) =>
        JsonSerializer.Serialize(new { dive, policies }, Json) + "\n";
}

public static class Simulator
{
    public const int Batches = 100;

    public const long MinimumRounds = 1_000;

    // The first rounds of a run are also turned into tickets and validated.
    public const long TicketRounds = 1_000_000;

    // One PCG32 stream plays every round back to back, as the client does. The exact solve is passed in
    // so a test can hand over a wrong one and see the checks fail.
    public static SimulationReport Run(string id, GameConfig config, Solution exact, long rounds, ulong seed)
    {
        var run = Play(id, null, config, rounds, seed, TicketRounds);
        var buckets = run.Tally.AwardBucketsAgainst(exact);
        return Report(id, config, exact, run, seed, buckets, ChiSquare.Of(buckets));
    }

    // Free under one policy. Free has no exact award law, so its award buckets are tested against a
    // second run of the same length from the next seed, with a two-sample chi-square.
    public static SimulationReport RunFree(GameConfig config, FreeSolution solution, string policy, long rounds, ulong seed)
    {
        var exact = solution.Policies[policy];
        var run = Play("Free", policy, config, rounds, seed, TicketRounds);
        var reference = Play("Free", policy, config, rounds, seed + 1, 0);
        var buckets = run.Tally.AwardBucketsAgainst(reference.Tally);
        return Report("Free", config, exact, run, seed, buckets, ChiSquare.Between(buckets)) with
        {
            Policy = policy,
            ReferenceSeed = seed + 1,
            Jettisons = run.Tally.JettisonsAgainst(exact.Jettisons),
        };
    }

    private sealed record Played(Tally Tally, double[] BatchMeans, long TicketsChecked, long TicketsInvalid, string? FirstInvalid);

    private static Played Play(string id, string? policy, GameConfig config, long rounds, ulong seed, long ticketRounds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rounds, MinimumRounds);

        var dive = config.Dives[id];
        var play = Engines.For(id, policy);
        var random = new Pcg32Random(seed);
        var tally = new Tally(config.Cap / ConfigLoader.UnitStep + 1);
        var validator = new TicketValidator(config);
        var hash = config.Hash();
        var ticketPolicy = id == "Free" ? policy : null;
        var batchMeans = new double[Batches];
        long ticketsChecked = 0, ticketsInvalid = 0;
        string? firstInvalid = null;
        for (var batch = 0; batch < Batches; batch++)
        {
            var size = rounds / Batches + (batch < rounds % Batches ? 1 : 0);
            var before = tally.AwardUnits;
            for (var round = 0L; round < size; round++)
            {
                var played = play(config, dive, random);
                tally.Add(played.Award, played.Board.Occupied, played.Turns.Count, played.Turns.Count(turn => turn.Jettison is not null));
                if (ticketsChecked == ticketRounds) continue;
                ticketsChecked++;
                if (validator.Problem(Ticket.FromRound(id, played, "simulated", seed, hash, ticketPolicy)) is { } problem)
                {
                    ticketsInvalid++;
                    firstInvalid ??= $"round {ticketsChecked}: {problem}";
                }
            }
            batchMeans[batch] = (double)(tally.AwardUnits - before) / size / 1000;
        }
        return new Played(tally, batchMeans, ticketsChecked, ticketsInvalid, firstInvalid);
    }

    private static SimulationReport Report(string id, GameConfig config, IExact exact, Played run, ulong seed, AwardBucket[] buckets, ChiSquare award)
    {
        var (tally, batchMeans) = (run.Tally, run.BatchMeans);
        var average = batchMeans.Average();
        var batchError = Math.Sqrt(batchMeans.Sum(mean => (mean - average) * (mean - average)) / (Batches - 1) / Batches);
        var meanAward = tally.MeanAwardAgainst(exact);

        return new SimulationReport(
            id.ToLowerInvariant(),
            tally.Rounds,
            seed,
            config.Hash(),
            meanAward,
            meanAward with { StandardError = batchError, Critical = Measure.StudentT99 },
            tally.HitFrequencyAgainst(exact),
            tally.MeanSpinsAgainst(exact),
            Math.Sqrt(tally.AwardVariance),
            exact.Sd,
            tally.SpinVariance,
            tally.CratesAgainst(exact),
            tally.Crates,
            award,
            buckets,
            run.TicketsChecked,
            run.TicketsInvalid,
            run.FirstInvalid);
    }
}
