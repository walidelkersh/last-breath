using LastBreath.Core;
using LastBreath.Web;

namespace LastBreath.Tests;

[Trait("Category", "Client")]
public sealed class SoundTests
{
    private static readonly GameConfig Config = ConfigLoader.LoadDefault();

    private static Spin Spin(int clockBefore, int clockAfter, (int Index, Cell Cell)[] landed, Landed[]? tanks = null)
    {
        var cells = new Cell[Board.Size];
        foreach (var (index, cell) in landed) cells[index] = cell;
        return new Spin(1, cells, [.. landed.Select(entry => entry.Index)], tanks ?? [], clockBefore, clockAfter, 0);
    }

    private static Cell Crate(int units) => new(CellKind.Cash, units);

    [Theory]
    [InlineData(250, "low")]
    [InlineData(251, "mid")]
    [InlineData(1000, "mid")]
    [InlineData(1001, "high")]
    public void ACrateIsLowUpToAQuarterOfTheBetMidUpToTheBetAndHighAbove(int units, string tier)
    {
        Assert.Equal(tier, Sound.CrateTier(units));
    }

    [Fact]
    public void CratesAndCoinsAreHeardInBoardOrderWithTheirTiers()
    {
        var spin = Spin(3, 3, [(2, Crate(100)), (5, new Cell(CellKind.Jackpot, 5_000)), (9, Crate(2_000)), (11, new Cell(CellKind.Jackpot, 100_000)), (12, new Cell(CellKind.Jackpot, 20_000))]);

        Assert.Equal(
            [("crate", "low"), ("coin", "mini"), ("crate", "high"), ("coin", "major"), ("coin", "minor")],
            Sound.Landing(spin, Config, "Classic"));
    }

    [Fact]
    public void ATankIsHeardAfterTheCratesAndBeforeTheBreath()
    {
        var tank = new Landed(7, Outcome.TankPlus2, default);
        var spin = Spin(4, 3, [(2, Crate(500))], [tank]);

        Assert.Equal([("crate", "mid"), ("tank", null), ("breath", null)], Sound.Landing(spin, Config, "Tank"));
    }

    [Theory]
    [InlineData(4, 3, "breath")]
    [InlineData(3, 2, "breath")]
    [InlineData(2, 1, "lastBreath")]
    [InlineData(1, 0, null)]
    public void TheBreathFollowsWhatTheClockLeft(int before, int after, string? cue)
    {
        var heard = Sound.Landing(Spin(before, after, []), Config, "Classic");

        Assert.Equal(cue is null ? [] : [(cue, (string?)null)], heard);
    }

    [Fact]
    public void AClockThatDoesNotFallMakesNoBreath()
    {
        Assert.Empty(Sound.Landing(Spin(3, 3, [(1, Crate(100))]), Config, "Classic").Where(heard => heard.Cue != "crate"));
        Assert.Empty(Sound.Landing(Spin(1, 3, [(1, Crate(100))]), Config, "Classic").Where(heard => heard.Cue != "crate"));
    }

    [Fact]
    public void DriftHasNoLastBreathToHear()
    {
        Assert.Equal([("breath", (string?)null)], Sound.Landing(Spin(2, 1, []), Config, "Static"));
        Assert.Empty(Sound.Landing(Spin(1, 0, []), Config, "Static"));
    }
}
