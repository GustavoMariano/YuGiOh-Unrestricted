namespace YuGiOh_Unrestricted.Core.Models;

public enum ZoneType { Hand, Deck, Graveyard, FieldMonster, FieldSpellTrap, FieldMagic }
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
}
