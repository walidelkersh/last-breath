namespace LastBreath.Web;

// A find is a jackpot coin or the Grand. This is one of them on one dive: how many dives landed it, and when the first one did. Dive is the key in
// config/dives.json. A dive that lands two Minis counts once, so the count is of dives.
public sealed record Find(string Dive, string Name, int Count, DateTimeOffset First)
{
    // In the order of their worth.
    public static readonly string[] Names = ["Mini", "Minor", "Major", "Grand"];
}
