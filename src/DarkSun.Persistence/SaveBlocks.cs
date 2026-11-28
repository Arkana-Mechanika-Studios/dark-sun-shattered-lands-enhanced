namespace DarkSun.Persistence;

/// <summary>One of the 60 state blocks the game saves: its number (1-60), name and default capacity.</summary>
/// <param name="Dynamic">the source is a heap buffer reached through a resident pointer cell</param>
public sealed record SaveBlock(int Number, string Name, int Capacity, bool Dynamic);

/// <summary>
/// The writer's block table: 60 far source pointers and 60 u32 lengths. Names other than the established ones are table slots (save_state_NN), not meanings.
/// </summary>
// orig: the block table DS:12E2 (sources, exe 0x49C42) and its lengths (exe 0x3EA20); tests: SaveGameTests
// UNCERTAIN: save_state_NN names establish a table slot, address and size only.
public static class SaveBlocks
{
    public const int Count = 60;

    /// <summary>Bank zero saves every block; the other banks the first 16.</summary>
    public const int BlocksInOtherBanks = 16;

    /// <summary>The visible-object block, written as visible_object_count * 8 bytes instead of its capacity.</summary>
    public const int VisibleObjects = 8;

    public static IReadOnlyList<SaveBlock> All { get; } =
    [
        new(1, "actor_state", 10240, Dynamic: false), // source cell 0x49c42, owner 0x4eff4
        new(2, "save_state_02", 912, Dynamic: false), // source cell 0x49c46, owner 0x3f3c6
        new(3, "region_save_triplets", 1572, Dynamic: false), // source cell 0x49c4a, owner 0x3f756
        new(4, "save_state_04", 1344, Dynamic: false), // source cell 0x49c4e, owner 0x3ee86
        new(5, "combat_pool", 2436, Dynamic: true), // source cell 0x49c52, owner 0x49fc5
        new(6, "character_pool", 1207, Dynamic: true), // source cell 0x49c56, owner 0x49fc1
        new(7, "item_pool", 8400, Dynamic: true), // source cell 0x49c5a, owner 0x49fbd
        new(8, "visible_object_pool", 10000, Dynamic: true), // source cell 0x49c5e, owner 0x4eff0
        new(9, "visibility_bitplanes", 3136, Dynamic: true), // source cell 0x49c62, owner 0x4d5a4
        new(10, "save_state_10", 2, Dynamic: false), // source cell 0x49c66, owner 0x4d6d0
        new(11, "save_state_11", 2, Dynamic: false), // source cell 0x49c6a, owner 0x4d6d8
        new(12, "save_state_12", 2, Dynamic: false), // source cell 0x49c6e, owner 0x4d6d4
        new(13, "save_state_13", 2, Dynamic: false), // source cell 0x49c72, owner 0x4d6d6
        new(14, "save_state_14", 2, Dynamic: false), // source cell 0x49c76, owner 0x4d6d2
        new(15, "save_state_15", 2, Dynamic: false), // source cell 0x49c7a, owner 0x4d5aa
        new(16, "save_state_16", 2, Dynamic: false), // source cell 0x49c7e, owner 0x4d5a8
        new(17, "save_state_17", 2, Dynamic: false), // source cell 0x49c82, owner 0x49adc
        new(18, "save_state_18", 51, Dynamic: false), // source cell 0x49c86, owner 0x3ee53
        new(19, "save_state_19", 552, Dynamic: false), // source cell 0x49c8a, owner 0x3d568
        new(20, "save_state_20", 136, Dynamic: false), // source cell 0x49c8e, owner 0x3d377
        new(21, "save_state_21", 28, Dynamic: false), // source cell 0x49c92, owner 0x3d300
        new(22, "save_state_22", 120, Dynamic: false), // source cell 0x49c96, owner 0x4d45d
        new(23, "save_state_23", 1920, Dynamic: false), // source cell 0x49c9a, owner 0x41466
        new(24, "save_state_24", 252, Dynamic: false), // source cell 0x49c9e, owner 0x4136a
        new(25, "save_state_25", 2, Dynamic: false), // source cell 0x49ca2, owner 0x4a784
        new(26, "save_state_26", 1700, Dynamic: false), // source cell 0x49ca6, owner 0x45852
        new(27, "save_state_27", 850, Dynamic: false), // source cell 0x49caa, owner 0x45500
        new(28, "save_state_28", 4, Dynamic: false), // source cell 0x49cae, owner 0x4b926
        new(29, "vm_global_flags", 101, Dynamic: true), // source cell 0x49cb2, owner 0x3cf5b
        new(30, "vm_global_words", 400, Dynamic: true), // source cell 0x49cb6, owner 0x3cf57
        new(31, "vm_global_longs", 80, Dynamic: true), // source cell 0x49cba, owner 0x3cf53
        new(32, "vm_global_strings", 420, Dynamic: true), // source cell 0x49cbe, owner 0x3cf4f
        new(33, "vm_local_flags", 9, Dynamic: true), // source cell 0x49cc2, owner 0x3cf4b
        new(34, "vm_local_words", 64, Dynamic: true), // source cell 0x49cc6, owner 0x3cf47
        new(35, "vm_local_longs", 40, Dynamic: true), // source cell 0x49cca, owner 0x3cf43
        new(36, "vm_local_strings", 420, Dynamic: true), // source cell 0x49cce, owner 0x3cf3f
        new(37, "gpli_reference_records", 2600, Dynamic: true), // source cell 0x49cd2, owner 0x4cc2c
        new(38, "save_state_38", 4, Dynamic: false), // source cell 0x49cd6, owner 0x3cf67
        new(39, "save_state_39", 4, Dynamic: false), // source cell 0x49cda, owner 0x3cf6b
        new(40, "save_state_40", 2, Dynamic: false), // source cell 0x49cde, owner 0x3cbfb
        new(41, "save_state_41", 2, Dynamic: false), // source cell 0x49ce2, owner 0x3cbfd
        new(42, "save_state_42", 2, Dynamic: false), // source cell 0x49ce6, owner 0x3cbff
        new(43, "save_state_43", 2, Dynamic: false), // source cell 0x49cea, owner 0x3cbf9
        new(44, "save_state_44", 2, Dynamic: false), // source cell 0x49cee, owner 0x3cc01
        new(45, "save_state_45", 2, Dynamic: false), // source cell 0x49cf2, owner 0x3cf79
        new(46, "save_state_46", 2, Dynamic: false), // source cell 0x49cf6, owner 0x3cf77
        new(47, "save_state_47", 2, Dynamic: false), // source cell 0x49cfa, owner 0x3cf75
        new(48, "save_state_48", 2, Dynamic: false), // source cell 0x49cfe, owner 0x3cf73
        new(49, "save_state_49", 2, Dynamic: false), // source cell 0x49d02, owner 0x3cf6f
        new(50, "save_state_50", 2, Dynamic: false), // source cell 0x49d06, owner 0x3cf3d
        new(51, "save_state_51", 2, Dynamic: false), // source cell 0x49d0a, owner 0x3cbe5
        new(52, "save_state_52", 2, Dynamic: false), // source cell 0x49d0e, owner 0x3cbe7
        new(53, "save_state_53", 2, Dynamic: false), // source cell 0x49d12, owner 0x3cbe9
        new(54, "save_state_54", 2, Dynamic: false), // source cell 0x49d16, owner 0x3cbeb
        new(55, "save_state_55", 2, Dynamic: false), // source cell 0x49d1a, owner 0x3cbed
        new(56, "save_state_56", 2, Dynamic: false), // source cell 0x49d1e, owner 0x3cbef
        new(57, "save_state_57", 2, Dynamic: false), // source cell 0x49d22, owner 0x3cbf1
        new(58, "save_state_58", 2, Dynamic: false), // source cell 0x49d26, owner 0x3cbf3
        new(59, "save_state_59", 2, Dynamic: false), // source cell 0x49d2a, owner 0x3cbf5
        new(60, "save_state_60", 2, Dynamic: false), // source cell 0x49d2e, owner 0x3cbf7
    ];

    public static SaveBlock Get(int number) => number is >= 1 and <= Count
        ? All[number - 1]
        : throw new ArgumentOutOfRangeException(nameof(number), number, "Save blocks are numbered 1 to 60.");

    public static int BlocksIn(int bank) => bank == 0 ? Count : BlocksInOtherBanks;

    /// <summary>SAVE chunk ids: 60 * bank + block.</summary>
    // orig: save_serialize_bank sub_721D4 exe 0x68C64 matched (chunk id at exe 0x68D07); tests: SaveGameTests
    // C: the id is computed in 16 bits, then sign-extended to the 32-bit chunk id.
    public static int ChunkId(int bank, int block) => (short)(Count * bank + block);
}
