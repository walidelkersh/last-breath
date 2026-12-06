using LastBreath.Core;
using Microsoft.JSInterop;

namespace LastBreath.Web;

// The cues of the game, which wwwroot/js/sound.js plays. The calls are synchronous so that Unlock runs inside the click that made it, which
// browsers require, and so that cues keep the order they were asked in. A page where the script is missing is silent and nothing more.
public sealed class Sound(IJSRuntime js)
{
    private readonly IJSInProcessRuntime page = (IJSInProcessRuntime)js;

    // Whether the sound is off. A page without the script counts as off, so its switch starts off.
    public bool Muted => Ask("isMuted", true);

    public void SetMuted(bool muted) => Ask<object?>("setMuted", null, muted);

    public void Unlock() => Ask<object?>("unlock", null);

    // `delay` is in seconds. The tiers are the ones of the script: low, mid and high for crates, mini, minor and major for coins, and nothing, under,
    // over and big for the surface. The options go as a dictionary because the trimmed build keeps no properties for a type it only reads by reflection.
    public void Play(string cue, string? tier = null, double delay = 0) =>
        Ask<object?>("play", null, cue, new Dictionary<string, object?> { ["tier"] = tier, ["delay"] = delay });

    // Drops the cues that are waiting and fades the ones sounding, so that the spins a skip leaves out do not come out as a burst.
    public void Stop() => Ask<object?>("stop", null);

    // Opens the water again when air returns or the round is left.
    public void Release() => Ask<object?>("releaseMuffle", null);

    // A crate is low up to 0.25 of the bet, mid up to the bet and high above it. The art of the crate follows the same line.
    public static string CrateTier(int units) => units <= 250 ? "low" : units <= 1000 ? "mid" : "high";

    // What a spin sounds like as it lands, in the order it is heard: its crates and coins in board order, its tanks, then the breath the clock lost.
    // The breath that leaves two or more is a breath, the one that leaves one is the last breath, and the one that leaves none is not heard, because
    // the round ends there. Drift counts spins and shows no last breath, so it has none to hear.
    public static (string Cue, string? Tier)[] Landing(Spin spin, GameConfig config, string diveId)
    {
        List<(string, string?)> cues = [];
        foreach (var index in spin.NewCells)
        {
            var cell = spin.Cells[index];
            cues.Add(cell.Kind == CellKind.Jackpot ? ("coin", Narration.Label(config, cell).ToLowerInvariant()) : ("crate", CrateTier(cell.Units)));
        }
        cues.AddRange(spin.AirTanks.Select(_ => ("tank", (string?)null)));
        if (spin.ClockAfter < spin.ClockBefore)
        {
            if (spin.ClockAfter >= 2 || (spin.ClockAfter == 1 && diveId == "Static")) cues.Add(("breath", null));
            else if (spin.ClockAfter == 1) cues.Add(("lastBreath", null));
        }
        return [.. cues];
    }

    private T Ask<T>(string method, T fallback, params object?[] args)
    {
        try
        {
            return page.Invoke<T>($"lastBreathSound.{method}", args)!;
        }
        catch (JSException)
        {
            return fallback;
        }
    }
}
