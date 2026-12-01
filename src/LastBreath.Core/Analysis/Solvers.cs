using LastBreath.Core.Dives;

namespace LastBreath.Core.Analysis;

public static class Solvers
{
    // The dive is passed apart from the id so the tuner can solve a copy with another numerator.
    // Free is not here: its award does not follow from the crate count, so FreeSolver has its own result.
    public static Solution Solve(string id, GameConfig config, DiveConfig dive) => id switch
    {
        "Classic" => ClassicSolver.Solve(config, dive),
        "Static" => DriftSolver.Solve(config, dive),
        "Tank" => TankSolver.Solve(config, dive),
        _ => throw new ArgumentException($"no solver for dive '{id}'", nameof(id)),
    };

    // The RTP a dive is tuned to. Free is tuned under optimal play.
    public static double Rtp(string id, GameConfig config, DiveConfig dive) => id == "Free"
        ? FreeSolver.Solve(config, dive).Policies[FreePolicy.Optimal].Rtp
        : Solve(id, config, dive).Rtp;
}
