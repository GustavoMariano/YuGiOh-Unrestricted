using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Localization;

namespace YuGiOh_Unrestricted.Tests.Integration;

public sealed class DuelAttackTests
{
    [Fact]
    public async Task AttacksAreTurnScopedAndVisibleWithoutChangingOrRevealingCards()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var initial = await duel.A.Sync();
        var (attacker, defender) = initial.TurnSeat == initial.Self.Seat ? (duel.A, duel.B) : (duel.B, duel.A);
        await Apply(attacker, new(DuelAction.Draw, Quantity: 3));
        await Apply(defender, new(DuelAction.Draw, Quantity: 2));
        var ownHand = (await attacker.Sync()).Self.Hand;
        await Apply(attacker, new(DuelAction.Move, Reference: ownHand[0].Reference, Zone: ZoneType.FieldMonster));
        await Apply(attacker, new(DuelAction.Move, Reference: ownHand[1].Reference, Zone: ZoneType.FieldMonster,
            Slot: 1, Enabled: true, Defense: true));
        await Apply(attacker, new(DuelAction.Move, Reference: ownHand[2].Reference, Zone: ZoneType.FieldSpellTrap));
        var otherHand = (await defender.Sync()).Self.Hand;
        await Apply(defender, new(DuelAction.Move, Reference: otherHand[0].Reference, Zone: ZoneType.FieldMonster,
            Slot: 3, Enabled: true, Defense: true));
        await Apply(defender, new(DuelAction.Move, Reference: otherHand[1].Reference, Zone: ZoneType.FieldMonster));
        var before = await attacker.Sync();
        var own = before.Self;
        var other = before.Opponent!;
        var hidden = other.Monsters[3]!;
        Assert.Null(hidden.Details);
        var attempt = new DuelCommand(DuelAction.Attack, Reference: own.Monsters[0]!.Reference, TurnNumber: before.TurnNumber);
        foreach (var invalid in new[]
        {
            attempt with { Reference = own.Monsters[1]!.Reference },
            attempt with { Reference = own.Spells[0]!.Reference },
            attempt with { Reference = other.Monsters[0]!.Reference },
            attempt with { TurnNumber = before.TurnNumber + 1 },
            attempt with { AttackTarget = own.Monsters[1]!.Reference },
            attempt with { AttackTarget = Guid.NewGuid() }
        })
            Assert.Equal(DuelStatus.Rejected, (await attacker.Act(invalid)).Status);
        Assert.Equal(DuelStatus.Rejected, (await defender.Act(attempt with { Reference = other.Monsters[0]!.Reference })).Status);
        Assert.Empty((await attacker.Sync()).Attacks);

        await Apply(attacker, attempt with { AttackTarget = hidden.Reference });
        var received = await defender.WaitForView(view => view.Attacks.Length == 1);
        var attack = Assert.Single(received.Attacks);
        Assert.Equal((own.Seat, 0, other.Seat, (int?)3), (attack.AttackerSeat, attack.AttackerSlot, attack.TargetSeat, attack.TargetSlot));
        var entry = Assert.Single(received.Log, item => item.Text?.Id == DuelLogTextId.AttackDeclared);
        Assert.Equal(5, (attack.ExpiresAt - entry.Time).TotalSeconds, precision: 1);
        Assert.Contains("contra M4", DuelText.Log(UiText.In("pt-BR"), entry).Value);
        Assert.DoesNotContain(received.Self.Monsters[3]!.Details!.Name, entry.Message);

        await Apply(attacker, attempt);
        await Apply(attacker, attempt);
        var after = await attacker.Sync();
        Assert.Equal(3, after.Log.Count(item => item.Text?.Id == DuelLogTextId.AttackDeclared));
        Assert.Contains(after.Attacks, item => item.TargetSlot is null);
        Assert.Equal(own.Monsters, after.Self.Monsters);
        Assert.Equal(other.Monsters, after.Opponent!.Monsters);
        Assert.Equal((own.Life, other.Life), (after.Self.Life, after.Opponent.Life));
        Assert.Empty(after.Requests);
    }

    private static async Task Apply(DuelTestClient client, DuelCommand command) =>
        Assert.Equal(DuelStatus.Applied, (await client.Act(command)).Status);
}
