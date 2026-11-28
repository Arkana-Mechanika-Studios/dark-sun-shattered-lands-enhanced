using DarkSun.Core.Cinematics;
using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

/// <summary>The queue of the dead, and what happens to each: the experience, the loot container, the body leaving the map.</summary>
// orig: sub_62D8F exe 0x5876F and sub_62DC1 exe 0x587A1 (matched), actor_dies sub_8A3C2 exe 0x82922 (mechanical asm), drop_loot sub_63939
// exe 0x59319 and award_death_xp sub_638D2 exe 0x592B2 (matched); tests: AttackTests
public sealed class DeathQueue(GameWorld world)
{
    private const int QueueLimit = 0x2A;
    private const int CorpseTemplate = 0x44D;
    private const int CorpseFlags = 7;
    private const int Scatter = 15;
    private const int ScatterOffset = 8;
    private const uint RemoveQuietly = 0x00010000;
    private const uint RemoveRepainting = 0x00010001;

    /// <summary>Queues a handle in the death list (42 at most; a full list drops it).</summary>
    // orig: sub_62D8F exe 0x5876F (matched): the list is 37BD:0007, the count 37BD:0004
    public void Queue(int handle)
    {
        var state = world.CombatState;
        if (!(state.DeathCount >= QueueLimit))
        {
            state.DeathQueue[state.DeathCount] = (short)handle;
            state.DeathCount++;
        }
    }

    /// <summary>
    /// Drains the queue, last in first out, through <see cref="Die"/>. Outside combat the party is then reset (a party member who dropped
    /// is lifted, or the game ends) and the selected member, when in condition, is selected again.
    /// </summary>
    // orig: sub_62DC1 exe 0x587A1 (matched): sub_64340 (CombatEnd.ResetParty) and sub_28850 (CombatEnd.SelectMember)
    public void Flush()
    {
        var state = world.CombatState;
        while (state.DeathCount > 0)
        {
            state.DeathCount--;
            Die(state.DeathQueue[state.DeathCount]);
        }
        if (!world.Registers.InCombat)
        {
            var selected = world.Registers.SelectedActor;
            world.Flow.End.ResetParty();
            if (world.CombatRecords.CombatantOf(selected)[CombatRecords.Status] == (byte)CombatStatus.Okay)
            {
                world.Flow.End.SelectMember(selected, true);
            }
        }
    }

    /// <summary>
    /// A creature dies. A party member (handle below 4) stays where it fell and only frees the tiles it covered; a creature leaves its
    /// loot in a container, then goes from the map, with a fade when it is on screen; an item is removed.
    /// </summary>
    // orig: actor_dies sub_8A3C2 exe 0x82922 (mechanical asm)
    // DIVERGENCE: the death animation of a party member in scene mode 1 and the pixels and pauses of the fade of a creature leaving the screen
    // (sub_8A739 exe 0x82C99, a random-pixel dissolve) are the host's (Fade); the redraw is requested and the fade's random draws are made
    public void Die(int handle)
    {
        var objects = world.Objects;
        var actors = world.Actors;
        if (handle < PartyRoster.Size)
        {
            if (world.SceneMode == SceneModes.Running)
            {
                DeathAnimation(handle);
            }
            var (px, py) = actors.CachedPosition(handle);
            world.Placer.ClearFootprint(handle, (px >> 4, py >> 4));
            return;
        }
        var kind = objects.Entry(handle).Kind;
        if (kind == ObjectKind.Combatant)
        {
            Loot(handle);
            var index = actors.VisibleIndex(handle);
            var (x, y) = actors.SpriteOrigin(handle);
            var (width, height) = actors.BitmapSize(handle);
            var view = world.Engine.View;
            if (x < view.X + Screen320.Width && x + width > view.X && y < view.Y + Screen320.Height && y + width > view.Y)
            {
                world.Removal.Remove(index, ActorRemoval.WithEffects, RemoveQuietly);
                world.CombatHost.Redraw();
                // orig: sub_8A739(sprite x - view x, sprite y - view y, those + the sprite's width and height, mode 2, delay 1); the record is read before the removal clears it
                var left = (short)(x - view.X);
                var top = (short)(y - view.Y);
                Dissolve(left, top, (short)(left + width), (short)(top + height));
                return;
            }
        }
        else if (kind != ObjectKind.Item)
        {
            return;
        }
        world.Removal.Remove(actors.VisibleIndex(handle), ActorRemoval.WithEffects, RemoveRepainting);
    }

    // the selector entry of a character animation's death sequence (the word at +0x40 of the slot's 72-byte selector row)
    private const int DeathEntry = 32;
    private const byte StayMark = 0x20;
    private const int CommandSize = 8;
    private const int CommandFlags = 2;

    /// <summary>
    /// A party member who falls while the scene is running plays its death animation: the member's animation is made ready, its death command (the selector at entry
    /// 32) is selected, the death command's record and the next one are marked (flag 0x20), and the scene is redrawn twice.
    /// </summary>
    // orig: actor_dies sub_8A3C2 exe 0x82922, handle below 4 with DS:0BC9 == 1: sub_2F8C9(handle) (Materialize), the command is the low byte of the word at +0x40 of the 72-byte selector row
    // of the actor's animation slot (DS:57CC), sub_30290(handle, command) (SetCommand), the byte +2 of the command's 8-byte record and of the next one in the slot's stream (DS:6453 + 9 * slot)
    // gets bit 0x20, and the local sub_8A00B (ICombatHost.Passes) runs twice
    // DIVERGENCE: a stream shorter than the two records is left unmarked (the original writes past it)
    private void DeathAnimation(int handle)
    {
        var animations = world.Engine.Animations;
        animations.Materialize(handle);
        if (animations.Cache is not { } cache)
        {
            return;
        }
        var slot = world.Actors.Animation(handle);
        if ((uint)slot >= AnimationCache.Slots)
        {
            return;
        }
        var command = (byte)cache.Selector(slot, DeathEntry);
        animations.SetCommand(handle, command);
        if (cache.Commands(slot) is { } stream)
        {
            foreach (var record in new[] { command, command + 1 })
            {
                if (record * CommandSize + CommandFlags < stream.Length)
                {
                    stream[record * CommandSize + CommandFlags] |= StayMark;
                }
            }
        }
        world.CombatHost.Passes(2);
    }

    /// <summary>The host's drawing of the dissolve (left, top, right, bottom on the screen, clamped); the random draws are made here.</summary>
    // DIVERGENCE: the pixels and the pauses of sub_8A739 are the host's
    public Action<int, int, int, int>? Fade { get; set; }

    /// <summary>
    /// The random-pixel dissolve of a creature that dies in view: the box is clamped to the 320 x 200 scene and two random draws are made for
    /// each of (width * height) mod 65536 pixels (the product is a 16-bit multiply); the original draws the pixel and pauses every tenth.
    /// </summary>
    // orig: sub_8A739 exe 0x82C99, mode 2 (mechanical asm): x = left + rand() * width / 32768, then y likewise
    public void Dissolve(int left, int top, int right, int bottom)
    {
        left = Math.Max((short)left, (short)0);
        top = Math.Max((short)top, (short)0);
        right = Math.Min((short)right, (short)Screen320.Width);
        bottom = Math.Min((short)bottom, (short)Screen320.Height);
        var count = (ushort)(((short)(right - left)) * ((short)(bottom - top)));
        for (var pixel = 0; pixel < count; pixel++)
        {
            world.Random.Next();
            world.Random.Next();
        }
        Fade?.Invoke(left, top, right, bottom);
    }

    /// <summary>
    /// The experience a hostile creature's death is worth: its character's experience value shared by the party's size, given to each of
    /// the four party slots.
    /// </summary>
    // orig: sub_638D2 exe 0x592B2 (matched): the award is the stub 4251:005C (GameWorld.AwardExperience)
    // C: the share is a 16-bit int
    public void AwardExperience(int combatIndex)
    {
        var records = world.CombatRecords;
        var record = records.Combatant(combatIndex);
        if (record[CombatRecords.Allegiance] != CombatRecords.HostileAllegiance)
        {
            return;
        }
        var character = records.Character(CombatRecords.Word(record, CombatRecords.CharacterIndex));
        var value = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(character[CombatRecords.ExperienceValue..]);
        var share = (short)(value / (long)CombatStats.PartySize(world.Objects));
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            world.AwardExperience(member, share);
        }
    }

    /// <summary>
    /// A dying non-party creature's items go into a new container (template 0x44D) dropped near it; the container's size class becomes
    /// the greatest item priority byte seen. The first item that cannot be moved ends the looting.
    /// </summary>
    // orig: drop_loot sub_63939 exe 0x59319 (matched)
    // C: the position's two draws are made in the order the compiled call pushes them, the vertical one first
    public void Loot(int handle)
    {
        if (handle < PartyRoster.Size)
        {
            return;
        }
        var records = world.CombatRecords;
        var creation = world.Creation ?? throw new Scripting.ScriptUnsupportedException("The world has no actor creation for a corpse container.");
        var random = world.Random;
        var best = 0;
        var made = false;
        var container = 0;
        while (true)
        {
            var source = world.Contents.Gather(handle);
            var moved = false;
            for (var entry = 0; !(entry >= source.Count || moved); entry++)
            {
                if (source[entry].Kind != ObjectKind.Item)
                {
                    continue;
                }
                var priority = (sbyte)records.Item(source[entry].Index)[CombatRecords.ItemPriorityByte];
                if (priority > best)
                {
                    best = priority;
                }
                if (!made)
                {
                    made = true;
                    var (px, py) = world.Actors.CachedPosition(handle);
                    var y = (ushort)(py - ScatterOffset + Dice.Scaled(random.Next, Scatter) + 1);
                    var x = (ushort)(px - ScatterOffset + Dice.Scaled(random.Next, Scatter) + 1);
                    container = creation.Create(CorpseTemplate, -1, x, y, 0, best, CorpseFlags);
                    if (container == -1 || world.Objects.Entry(container).Kind == ObjectKind.None)
                    {
                        if (container != -1)
                        {
                            world.Removal.Remove(world.Actors.VisibleIndex(container), ActorRemoval.WithEffects, 0);
                        }
                        return;
                    }
                }
                var held = world.Contents.Gather(container);
                if (!world.Contents.Move(source, entry, -1, held, ObjectContents.PackField))
                {
                    return;
                }
                moved = true;
            }
            if (!moved)
            {
                break;
            }
        }
        if (!made)
        {
            return;
        }
        var visible = world.Resolver.Visible;
        var at = world.Actors.VisibleIndex(container);
        var record = visible.Get(at);
        visible.Set(at, record with { Flags = (byte)((record.Flags & 0xF8) | best) });
    }
}
