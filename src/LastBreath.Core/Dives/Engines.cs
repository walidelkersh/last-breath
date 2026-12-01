using LastBreath.Core.Analysis;

namespace LastBreath.Core.Dives;

public static class Engines
{
    // The engine for a dive, named by its key in the config. Free answers its offers with the named
    // policy, best play by default, and ignores the policy in every other dive.
    public static Func<GameConfig, DiveConfig, IRandomSource, Round> For(string id, string? policy = null) => id switch
    {
        "Classic" => ClassicDive.Play,
        "Static" => DriftDive.Play,
        "Tank" => TankDive.Play,
        "Free" => Free(policy ?? FreePolicy.Optimal),
        _ => throw new ArgumentException($"no engine for dive '{id}'", nameof(id)),
    };

    // Best play needs the exact solve of the config it plays, so the engine solves once and keeps the
    // answer for as long as it is handed the same config and dive.
    private static Func<GameConfig, DiveConfig, IRandomSource, Round> Free(string policy)
    {
        if (!FreePolicy.Names.Contains(policy))
            throw new ArgumentException($"unknown policy '{policy}'", nameof(policy));
        (GameConfig Config, DiveConfig Dive, Func<Offer, bool> Answer)? solved = null;
        return (config, dive, random) =>
        {
            if (solved is not { } known || !ReferenceEquals(known.Config, config) || !ReferenceEquals(known.Dive, dive))
                solved = known = (config, dive, FreeSolver.Solve(config, dive).Answer(policy));
            return FreeDive.Play(config, dive, random, known.Answer);
        };
    }
}
