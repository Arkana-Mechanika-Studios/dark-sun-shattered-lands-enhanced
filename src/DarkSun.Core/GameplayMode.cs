namespace DarkSun.Core;

/// <summary>
/// How a game plays the original's own bugs. <see cref="Classic"/> (the default) keeps every one of them, so the game plays as the original did and the
/// comparisons with the original hold; <see cref="Fixed"/> corrects the confirmed ones listed in <see cref="OriginalFixes.All"/>. A game keeps the mode it
/// was started in: a new game takes the player's choice, a saved game the mode stored beside it (none stored: Classic, as for the original's own saves).
/// </summary>
public enum GameplayMode
{
    /// <summary>The original's behaviour, bugs included.</summary>
    Classic,

    /// <summary>The original's behaviour with the confirmed bugs of <see cref="OriginalFixes.All"/> corrected.</summary>
    Fixed,
}

/// <summary>
/// The corrections the <see cref="GameplayMode.Fixed"/> mode makes. Each id is the bug's id in the register of the original's bugs
/// (docs/verification/original-bugs.json) and is written at its place in the code as a "// FIX(id)" comment over the branch that corrects it;
/// with <see cref="GameplayMode.Classic"/> that branch is not taken and the original's step runs. Every fix is tested in both modes.
/// </summary>
public static class OriginalFixes
{
    /// <summary>One correction: the bug's id and what the fixed game does differently, in a line for the log and the documentation.</summary>
    public sealed record Fix(string Id, string Summary);

    /// <summary>Every correction of the Fixed mode, in the order of the register.</summary>
    public static IReadOnlyList<Fix> All { get; } =
    [
        new("sub_8E922-psionic-wisdom-record", "The wisdom bonus to the psionic points gained at a new level is that of the member who goes up the level, not of the active party member."),
        new("sub_5F5D1-roster-delete-scroll", "Deleting a saved character from a scrolled roster deletes the character shown on the selected row, not the one at that row before scrolling."),
        new("sub_6EC37-label-terminator", "Labels with a number on the character sheets keep their last character, so the experience line has its space after EXP:."),
        new("sub_36F13-active-window-lost", "Redrawing all windows leaves the window that was active before as the active one."),
        new("ShowMenu-no-enabled-item", "A conversation menu with no choice left to offer is passed over instead of waiting for an answer for ever."),
        new("exe-D13B-decoder-shift", "Script text in the byte-encoded form is decoded as the original meant (each byte rotated), so it ends where it should."),
        new("actor_rewrite_effect_references-overmatch", "When a creature moves to a new handle only its own spell effects follow it, not those of every creature after it."),
        new("actor-update-target-y-twice", "A creature with an order aimed at another creature measures its distance to that creature's tile, not to a tile on the diagonal."),
        new("sub_14320-use-with-second-key", "An object counts as usable with another when any of the scripts' use-with entries names it, not only the first."),
        new("actor_run_order_path-reaction-index", "The free attack against a creature that walks away from an adjacent enemy checks the actions of the right creatures."),
        new("sub_6088F-psionic-permission-index", "A psionic power in a quick-spell slot is shown usable or dimmed by the power's own rules, not by unrelated data."),
        new("sub_7DFBA-occupied-exception-never", "Area spells that spread over the ground (webs, clouds, walls and the like) cover cells where a creature stands instead of stopping there."),
        new("sub_8342D-ring-x-twice", "Whether Bless or Aid may be cast on an ally looks for enemies around the creature it tests, not around a wrong point of the map."),
        new("sub_87DFD-party-check-actor-0", "A skill check for the whole party rolls for the member with the best chance, not always for the first member."),
        new("sub_88065-equipment-words-order", "The item test behind a skill bonus looks for the item in the slot it names (no item of the original game is concerned)."),
        new("trigger_insert-pool-full", "A script trigger registered when no room is left is dropped instead of overwriting another trigger."),
        new("sub_1FB9B-justify-past-text", "Justified text stops at its end instead of drawing what follows it in memory."),
        new("sub_84F23-paging-not-reset", "Each conversation menu starts paging from its first page, not from where the previous menu was left."),
        new("acid-armour-reads-power-byte", "Acid corroding armour lets it save on its enchantment, as weapons do, instead of always destroying plain armour and sparing any with a power."),
        new("save-unsigned-compare", "A power that allows no saving throw is no longer always saved against."),
        new("mirror-image-rules", "Mirror Image stops weapon blows too, and no longer swallows the powers the target's own side casts on it."),
        new("armor-charge-any-hit", "The Armor spell loses one charge per damaging hit, not one more for every power or blow that reaches its wearer."),
        new("energy-containment-blocks-all", "Energy Containment holds back only fire, cold and lightning, and lets heals and blessings through."),
        new("maintained-power-end-wrong-owner", "A psionicist's maintained power that ends (Share Strength among them) ends on whoever it was on, and no other effect ends instead."),
        new("random-monster-count-next-slot", "How many monsters a random encounter sends follows the strength of the monster that comes, not of the next one in the region's list."),
        new("fight-music-wrong-stride", "A fight starts with the music the region gives the creature that starts it."),
        new("rest-poison-before-cure", "A poisoned member whose poison the rest's free cure removes survives the rest."),
        new("ability-items-count-when-carried", "Items that raise or lower an ability score do so only while worn or held in a hand, not from the backpack."),
        new("archer-pointer-cant-shoot", "An archer's pointer shows that it can shoot while the archer has shots left this round, not only before the first."),
        new("shop-stack-sell-offer", "Selling a stack in a shop offers the price of the whole stack, which is what the sale pays."),
        new("psp-score-tables-short", "Constitution, intelligence and wisdom above 21 add the psionic points the tables' own steps give, not nothing or another table's numbers."),
        new("picture-cache-300", "When all 300 picture slots are taken, a slot whose picture nothing shows now is reused, so new figures and items are still drawn in a busy area."),
        new("scare-no-save", "Scare allows a saving throw: creatures of level 6 and above resist it, and an elf or half-elf of the classes its rule names saves normally."),
        new("negative-plane-protection-no-save", "Negative Plane Protection can stop an undead's draining blow, since the saving throw it asks for is made."),
        new("cloak-of-bravery-dead", "Cloak of Bravery gives its +4 to saves against fear powers (Scare, Fear, Cause Fear, Insect Plague)."),
        new("absorb-disease-gives-str", "Absorb Disease only takes the disease; it no longer also raises strength."),
        new("preserver-dispel-no-spell-use", "The preserver's Dispel Magic no longer bars the creatures it reaches, the party included, from casting spells."),
        new("multishot-cancel-free", "Cancelling a spell of several shots (Hold Person and the like) after its first shot spends the spell, as finishing the shots would."),
        new("side-not-restored-berserk-confused", "A party member whose berserk or confused state ends is back on the party's side."),
        new("quiver-empty-ends-turn", "An archer with few arrows left can shoot each of them after a kill, as long as it has shots left that round."),
        new("dam-line-ignores-haste-slow", "The DAM lines count the attacks of a hasted or slowed character as the fight does, half an attack included."),
        new("view-character-dam-material", "The statistics sheet's DAM line includes the damage penalty of a weapon of a weak material."),
        new("shop-stack-buy-16bit", "Buying a stack in a shop charges its whole price, even past 65,535."),
        new("new-status-thief-skills-zero", "A thief whose status is still New uses the thief skills as one marked Okay does."),
        new("sub_63F89-rectangle-corner-swap", "A rectangular area given with its corners in the other order covers the same rectangle, not a single column (no area of the original game is given that way)."),
        new("npc-gear-unworn-until-action", "The game's creatures put on the weapons and armour they carry before a fight's first round, instead of defending without them until their first turn."),
        new("lava-rifts-ranger-hermit", "Coming back to the Lava Rifts ranger after the ranger's scene runs the ranger's own script, not the hermit's."),
    ];

    /// <summary>The fix with this id, or null.</summary>
    public static Fix? Find(string id) => All.FirstOrDefault(f => f.Id == id);
}
