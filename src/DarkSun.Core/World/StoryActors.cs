using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>The creatures the story encounter puts on the map: one clone with an allegiance.</summary>
// orig: story_spawn_actor sub_88E05 exe 0x811C5 (matched); Request 14 (exe 0x80F19) is StoryEncounter;
// tests: ActorCloningTests, CloneReplayTests
public sealed class StoryActors(ActorCloning cloning, ObjectStore objects, WorldRegisters registers)
{
    private const int StoryClass = 6;
    private const int StorySearch = 0;
    private const int AllegianceField = 74;

    /// <summary>Clones the template at the tile (class 6, search 0) and sets the new actor's allegiance; 9999 when none was made.</summary>
    public int Spawn(int template, int tileX, int tileY, int allegiance)
    {
        if (!cloning.One(template, tileX, tileY, StoryClass, StorySearch))
        {
            return ObjectStore.NoObject;
        }
        var handle = registers.SecondTarget;
        objects.WriteField(handle, AllegianceField, (short)allegiance);
        return handle;
    }
}
