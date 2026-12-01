using LastBreath.Core;
using LastBreath.Core.Dives;
using LastBreath.Core.Tickets;
using static LastBreath.Tests.TicketFixtures;

namespace LastBreath.Tests;

// The rules that differ by dive: dead runs and the end of a Classic ticket, the turn count of a Static
// one, air tanks, jettisons and the policy of a Free one, and the clock replay that every dive has.
[Trait("Category", "Tickets")]
public sealed class TicketDiveRuleTests
{
    private static Ticket ThreeDeadClassicTurns() => Scripted("Classic", Rolls.Miss(45));

    private static Ticket FourDeadTankTurns() => Scripted("Tank", Rolls.Miss(60));

    [Fact]
    public void AFourthDeadSpinInARowFailsInClassic()
    {
        var ticket = ThreeDeadClassicTurns().Append(-1);

        Fails(ticket, "Dead in a row count exceeded at turn 4. Maximum allowed is 3, but found 4.");
    }

    [Fact]
    public void AHitAfterThreeDeadSpinsFailsInClassic()
    {
        var ticket = ThreeDeadClassicTurns().Append(3, (0, 0, 50));

        Fails(ticket, "Dead in a row count exceeded before a hit at turn 4. Maximum allowed is 2, but found 3.");
    }

    [Fact]
    public void AClassicTicketThatStopsBeforeThreeDeadSpinsFails()
    {
        var ticket = ClassicBase().WithoutLastTurn();

        Fails(ticket, "Dead in a row count must be equal to 3 when board total is not 15. Found: 2.");
    }

    [Theory]
    [InlineData("Classic", 2)]
    [InlineData("Static", 4)]
    [InlineData("Tank", 2)]
    [InlineData("Free", 2)]
    public void ATicketWithAFullBoardMustEndOnTheTurnThatFilledIt(string feature, int clockAfterDeadTurn)
    {
        var ticket = Scripted(feature, Rolls.Crates(15)).Append(clockAfterDeadTurn);

        Fails(ticket, "Last turn must have had new coins when board total is 15.");
    }

    [Fact]
    public void AClassicTicketWhoseClockDidNotRefillFails()
    {
        var ticket = ClassicBase();
        ticket.Turn(2).ClockAfter = 2;

        Fails(ticket, "Clock mismatch at turn 2. Expected: 3, Found: 2.");
    }

    [Fact]
    public void AStaticTicketWithASeventhTurnFails()
    {
        var ticket = StaticBase().Append(-1);

        Fails(ticket, "For feature 'Static', expected at most 6 turns, but found 7.");
    }

    [Fact]
    public void AStaticTicketWithFewerThanSixTurnsFailsUnlessTheBoardFilled()
    {
        var ticket = StaticBase().WithoutLastTurn();

        Fails(ticket, "For feature 'Static', expected 6 turns unless the board fills, but found 5.");
    }

    [Fact]
    public void AStaticTicketWhoseClockSkippedFails()
    {
        var ticket = StaticBase();
        ticket.Turn(3).ClockAfter = 9;

        Fails(ticket, "Clock mismatch at turn 3. Expected: 3, Found: 9.");
    }

    [Fact]
    public void AStaticTicketThatFillsTheBoardOnTurnFiveIsShort()
    {
        // The golden Static seed 125,651 fills the board on its fifth spin with one spin to spare.
        var ticket = Seeded("Static", 125_651);

        Passes(ticket);
        Assert.Equal(5, ticket.FreeGamesTurns.Count);
    }

    [Fact]
    public void AClockThatMissesTheAirTanksFails()
    {
        var ticket = TankBase();
        ticket.Turn(1).ClockAfter = 4;

        Fails(ticket, "Clock mismatch at turn 1. Expected: 5, Found: 4.");
    }

    [Fact]
    public void AFourthAirTankInATicketFails()
    {
        var ticket = TankBase();
        ticket.Turn(1).AirTanks.AddRange([new AirTank(1, 0, 1), new AirTank(1, 1, 1), new AirTank(1, 2, 1)]);

        Fails(ticket, "Too many air tanks at turn 1. Maximum allowed is 3, but found 4.");
    }

    [Fact]
    public void AnAirTankOnACellThatHeldACoinFails()
    {
        var ticket = TankBase();
        ticket.Turn(2).AirTanks.Add(new AirTank(0, 1, 1));

        Fails(ticket, "Air tank landed on an occupied cell at turn 2, position (0, 1).");
    }

    [Fact]
    public void AnAirTankThatIsStillOnTheBoardFails()
    {
        var ticket = TankBase();
        ticket.Turn(2).AirTanks.Add(new AirTank(0, 0, 1));

        Fails(ticket, "Air tank is still on the board at turn 2, position (0, 0).");
    }

    [Fact]
    public void AnAirTankValueTheDiveNeverLandsFails()
    {
        var ticket = TankBase();
        ticket.Turn(1).AirTanks[0] = new AirTank(0, 0, 4);

        Fails(ticket, "Illegal air tank value 4 found at turn 1, position (0, 0).");
    }

    [Fact]
    public void AnAirTankOffTheBoardFails()
    {
        var ticket = TankBase();
        ticket.Turn(1).AirTanks[0] = new AirTank(5, 0, 2);

        Fails(ticket, "Air tank is off the board at turn 1, position (5, 0).");
    }

    [Fact]
    public void TwoAirTanksInOneCellFail()
    {
        var ticket = TankBase();
        ticket.Turn(1).AirTanks.Add(new AirTank(0, 0, 1));

        Fails(ticket, "Two air tanks share a cell at turn 1, position (0, 0).");
    }

    [Fact]
    public void ATankTicketThatContinuesAfterTheClockRanOutFails()
    {
        var ticket = FourDeadTankTurns().Append(-1);

        Fails(ticket, "Clock ran out at turn 4, but the ticket continues.");
    }

    [Fact]
    public void ATankTicketThatStopsWithBreathsLeftFails()
    {
        var ticket = FourDeadTankTurns().WithoutLastTurn();

        Fails(ticket, "Clock must be 0 when board total is not 15. Found: 1.");
    }

    [Fact]
    public void ATankOnTheLastBreathThatKeepsTheRoundGoingValidates()
    {
        // The golden Tank seed 21,694 lands a +2 tank with one breath left ("500/2(+2@2)" after "50/1").
        var ticket = Seeded("Tank", 21_694);

        Passes(ticket);
        Assert.Equal(1, ticket.FreeGamesTurns[4].ClockAfter);
        Assert.Equal(2, ticket.FreeGamesTurns[5].ClockAfter);
        Assert.Equal([new AirTank(0, 2, 2)], ticket.FreeGamesTurns[5].AirTanks);
    }

    [Fact]
    public void AJettisonedCellThatLandsAgainIsTheOnlyLandingOfItsTurnAndValidates()
    {
        // Turn 4 lands only in the cell it emptied, so the count of crates does not move and yet the clock refills.
        var ticket = FreeBase();

        Passes(ticket);
        Assert.Equal([3, 2, 1, 3, 2, 1, 0], ticket.FreeGamesTurns.Select(turn => turn.ClockAfter));
        Assert.Equal(new JettisonedCrate(0, 0, 250), ticket.Turn(4).Jettison);
        Assert.Equal((1_000, 1_500), (ticket.Turn(4).TurnWin, ticket.CoinWin));
    }

    [Theory]
    [InlineData(FreePolicy.Heuristic)]
    [InlineData(FreePolicy.Naive)]
    [InlineData(FreePolicy.Always)]
    public void AThousandFreeRoundsOfEachFixedPolicyValidate(string policy)
    {
        Func<Offer, bool> answer = policy switch
        {
            FreePolicy.Heuristic => FreePolicy.DumpTheCheapest,
            FreePolicy.Naive => FreePolicy.Keep,
            _ => FreePolicy.Jettison,
        };

        var tickets = Enumerable.Range(1, 1_000).Select(seed =>
            Ticket.FromRound("Free", FreeDive.Play(Config, Config.Dives["Free"], new Pcg32Random((ulong)seed), answer), $"Free-{seed}", (ulong)seed, "hash", policy)).ToList();

        Validator.ValidatePool(tickets);
        Assert.Equal(policy != FreePolicy.Naive, tickets.Any(ticket => ticket.FreeGamesTurns.Any(turn => turn.Jettison is not null)));
    }

    [Fact]
    public void AJettisonOfACrateThatIsNotTheLowestFails()
    {
        var ticket = FreeBase();
        ticket.Turn(4).Jettison = new JettisonedCrate(0, 1, 500);

        Fails(ticket, "Jettisoned crate at turn 4, position (0, 1), is not the lowest cash crate, which is at position (0, 0).");
    }

    [Fact]
    public void ATieForTheLowestCrateGoesToTheLowestCellIndex()
    {
        // Cells 0 to 2 hold 500, 250 and 250, so the first jettison must take cell 1, then the second takes cell 2.
        var ticket = Scripted("Free",
        [
            .. Rolls.Crate(60_250), .. Rolls.Crate(0), .. Rolls.Crate(0), .. Rolls.Miss(12),
            .. Rolls.Miss(12), .. Rolls.Miss(12),
            .. Rolls.Miss(13), .. Rolls.Miss(14), .. Rolls.Miss(14),
        ]);
        Passes(ticket);
        Assert.Equal([new JettisonedCrate(0, 1, 250), new JettisonedCrate(0, 2, 250)], ticket.FreeGamesTurns.Select(turn => turn.Jettison).OfType<JettisonedCrate>());

        ticket.Turn(4).Jettison = new JettisonedCrate(0, 2, 250);

        Fails(ticket, "Jettisoned crate at turn 4, position (0, 2), is not the lowest cash crate, which is at position (0, 1).");
    }

    [Fact]
    public void AJettisonBeforeTheLastBreathFailsAndTheEmptyStartCountsAsThree()
    {
        var ticket = FreeBase();
        ticket.Turn(1).Jettison = new JettisonedCrate(0, 0, 250);

        Fails(ticket, "Jettison at turn 1 needs a clock of 1 before the spin, but the clock was 3.");
    }

    [Fact]
    public void AThirdJettisonFails()
    {
        var ticket = FreeTwoJettisons();
        Passes(ticket);
        ticket.Turn(6).Jettison = new JettisonedCrate(1, 0, 250);

        Fails(ticket, "Too many jettisons at turn 6. Maximum allowed is 2, but found 3.");
    }

    [Fact]
    public void AJettisonedJackpotFails()
    {
        var ticket = Scripted("Free",
        [
            .. Rolls.Crate(99_250), .. Rolls.Miss(14),
            .. Rolls.Miss(14), .. Rolls.Miss(14), .. Rolls.Miss(14),
        ]);
        ticket.Turn(4).Jettison = new JettisonedCrate(0, 0, 5_000);

        Fails(ticket, "Only a cash crate can be jettisoned, but turn 4 threw away 'Jackpot' at position (0, 0).");
    }

    [Fact]
    public void AJettisonedValueThatWasNotOnTheBoardFails()
    {
        var ticket = FreeBase();
        ticket.Turn(4).Jettison = new JettisonedCrate(0, 0, 300);

        Fails(ticket, "Jettisoned value 300 at turn 4, position (0, 0), is not the 250 that was there.");
    }

    [Fact]
    public void AJettisonOffTheBoardFails()
    {
        var ticket = FreeBase();
        ticket.Turn(4).Jettison = new JettisonedCrate(5, 0, 250);

        Fails(ticket, "Jettisoned crate is off the board at turn 4, position (5, 0).");
    }

    [Fact]
    public void OnlyTheJettisonedCellMayLoseItsCrate()
    {
        var ticket = FreeBase();
        ticket.Put(4, 0, 1, TicketSymbol.Empty, 0);

        Fails(ticket, "Coin moved or changed at turn 4, position (0, 1).");
    }

    [Fact]
    public void ATurnWinThatSubtractsTheJettisonedCrateFails()
    {
        var ticket = FreeBase();
        ticket.Turn(4).TurnWin = 750;

        Fails(ticket, "Turn win mismatch at turn 4. Expected: 1000, Found: 750.");
    }

    [Fact]
    public void ACoinWinThatStillCountsTheJettisonedCrateFails()
    {
        var ticket = FreeBase();
        ticket.CoinWin = 1_750;

        Fails(ticket, "Coin win mismatch. Expected: 1750, Found: 1500.");
    }

    [Fact]
    public void AJettisonFollowedByADeadSpinLeavesOneBreath()
    {
        var ticket = FreeTwoJettisons();
        ticket.Turn(4).ClockAfter = 0;

        Fails(ticket, "Clock mismatch at turn 4. Expected: 1, Found: 0.");
    }

    [Fact]
    public void AJettisonFollowedByALandingRefillsToThree()
    {
        var ticket = FreeBase();
        ticket.Turn(4).ClockAfter = 2;

        Fails(ticket, "Clock mismatch at turn 4. Expected: 3, Found: 2.");
    }

    [Fact]
    public void AFreeTicketThatContinuesAfterTheClockRanOutFails()
    {
        var ticket = Scripted("Free", Rolls.Miss(45)).Append(-1);

        Fails(ticket, "Clock ran out at turn 3, but the ticket continues.");
    }

    [Fact]
    public void AFreeTicketThatStopsWithBreathsLeftFails()
    {
        var ticket = FreeBase().WithoutLastTurn();

        Fails(ticket, "Clock must be 0 when board total is not 15. Found: 1.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("greedy")]
    public void AFreeTicketMustNameAKnownPolicy(string? policy)
    {
        var ticket = FreeBase();
        ticket.Policy = policy;

        Fails(ticket, $"Unknown policy '{policy}' for feature 'Free'. Expected one of: 'optimal', 'heuristic', 'naive', 'always'.");
    }

    [Fact]
    public void OnlyAFreeTicketHasAPolicy()
    {
        var ticket = ClassicBase();
        ticket.Policy = FreePolicy.Optimal;

        Fails(ticket, "Feature 'Classic' cannot have a policy, found 'optimal'.");
    }

    [Fact]
    public void OnlyAFreeTicketCanJettison()
    {
        var ticket = ClassicBase();
        ticket.Turn(3).Jettison = new JettisonedCrate(0, 0, 50);

        Fails(ticket, "Feature 'Classic' cannot jettison, found one at turn 3.");
    }
}
