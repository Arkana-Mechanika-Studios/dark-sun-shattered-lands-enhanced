namespace DarkSun.Core.World.Inventory;

/// <summary>The groups (levels 0..2) of powers the cast screens page through for the selected member.</summary>
public sealed class CastGroups(GameWorld world)
{
    /// <summary>How many groups there are.</summary>
    public const int GroupCount = 3;

    /// <summary>The answer when no later group has a power.</summary>
    public const byte NoGroup = 0xFF;

    private const byte AllKinds = 7;

    /// <summary>The world whose selected member is asked.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The first group after one in which the selected member has a power of any kind.</summary>
    /// <param name="after">the group to start after (-1 for the first group)</param>
    /// <returns>the group (0..2), or <see cref="NoGroup"/></returns>
    // orig: sub_7B203 exe 0x72513 (matched): the byte a0 + 1 upward while it is below 3 (a signed compare), the first one for which sub_90F6F
    // (SpellScreenRules.ListPowers, exe 0x89A4F) of the selected actor 3931:025B with that level, the kinds 7 and no output list counts a power
    // C: the argument and the counter are signed bytes (the increment wraps at 127); the level reaches the list as its low byte, so a start below -1
    // reaches the byte 0xFF, which the list reads as every level
    public byte NextWithPowers(sbyte after)
    {
        var result = NoGroup;
        var group = (sbyte)(after + 1);
        var member = World.Inventory.State.SelectedActor;
        while (group < GroupCount)
        {
            if (World.SpellScreens.ListPowers(member, (byte)group, AllKinds, null) != 0)
            {
                result = (byte)group;
                break;
            }
            group++;
        }
        if (group >= GroupCount)
        {
            result = NoGroup;
        }
        return result;
    }
}
