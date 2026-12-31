namespace YuGiOh_Unrestricted.Core.Models;

public enum ZoneType { Hand, Deck, Graveyard, FieldMonster, FieldSpellTrap, FieldMagic, Banished, ExtraDeck }
public enum DeckPosition { Top, Middle, Bottom }

public static class DuelZones
{
    public static int Slots(ZoneType zone) => zone switch
    {
        ZoneType.FieldMonster or ZoneType.FieldSpellTrap => 5,
        ZoneType.FieldMagic => 1,
        _ => 0
    };

    public static bool IsField(ZoneType zone) => Slots(zone) > 0;

    public static bool CanMove(ZoneType source, ZoneType destination) => source switch
    {
        ZoneType.Banished => false,
        ZoneType.FieldMagic => destination is ZoneType.Hand or ZoneType.Deck or ZoneType.Graveyard or ZoneType.ExtraDeck,
        ZoneType.Graveyard => destination is not ZoneType.Graveyard,
        _ => destination is not ZoneType.Banished
    };

    public static int MoveSeat(int executor, int controller, ZoneType destination) =>
        destination is ZoneType.Graveyard or ZoneType.Banished ? controller : executor;

    public static bool TopOnly(ZoneType source) => source is ZoneType.Graveyard or ZoneType.FieldMagic;

    public static bool CanManipulate(ZoneType source, DuelAction action) => action switch
    {
        DuelAction.Flip => source is ZoneType.Hand or ZoneType.FieldMonster or ZoneType.FieldSpellTrap,
        DuelAction.Position => source == ZoneType.FieldMonster,
        DuelAction.Reveal => source == ZoneType.Hand,
        _ => false
    };
}
