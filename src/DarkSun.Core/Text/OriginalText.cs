using System.Security.Cryptography;
using System.Text;

namespace DarkSun.Core.Text;

/// <summary>
/// The messages of the original interface that the ported code shows or compares with. None of their text is in this source: <see cref="OriginalText.Get"/> reads
/// each from the player's own DSUN.EXE at the position the table in <see cref="OriginalText"/> gives it.
/// </summary>
public enum OriginalMessage
{
    PressContinue,
    AnswerYesNo,
    DefaultName,
    NumberedDefault,
    NoCharacters,
    DeletePerson,
    UseableBy,
    BadControl,
    BadScriptExit,
    OutOfAmmo,
    NoLineOfSight,
    TooFarAway,
    NothingHappens,
    SpellAlreadyKnown,
    SpellLearned,
    CannotLearnFromItem,
    TwoHandedFormat,
    ArmorBonusFormat,
    SliderFrameFailed,
    SliderFillFailed,
    SphereAir,
    EnhanceToLevelFormat,
    PickPower,
    IsEnhanced,
    IsLearned,
    NotEnoughMoney,
    CannotSell,
    OfferFormat,
    ChooseSpell,
    IsLearnedMark,
    TurnUndead,
    CharmedFormat,
    WeaponInHand,
    RestRefusal,
    PartyRests,
    GameSaved,
    SaveFailed,
    SavingGame,
    LoadingGame,
    IsLeaderFormat,
    GuardsFormat,
    PressRightButton,
    InactiveCharacter,
    ComputerControlOn,
    HelpReturnToGame,
    HitPointsPrefix,
    HelpHitPoints,
    HelpPsionicPoints,
    HelpCurrentStatus,
    HelpMusicToggle,
    HelpMusicVolume,
    HelpEffectsToggle,
    HelpEffectsVolume,
    HelpDifficulty,
    HelpAnimations,
    FindMoneyFormat,
    TooBigToCarry,
    TooManyItems,
    GetsItemFormat,
    SelectFormat,
    MakeLeaderFormat,
    ComputerControlPrefix,
    HelpViewCharacter,
    HelpViewInventory,
    HelpCastSpell,
    HelpSpellEffects,
    HelpMemorizeSpells,
    AlignmentLawfulGood,
    AlignmentLawfulNeutral,
    AlignmentLawfulEvil,
    AlignmentNeutralGood,
    AlignmentTrueNeutral,
    AlignmentNeutralEvil,
    AlignmentChaoticGood,
    AlignmentChaoticNeutral,
    SpellListHelpFormat,
    SelectSpellLevel,
    IllegalPlacement,
    ArmorCorroded,
    HaveMorePicks,
    SpellListZeroFormat,
    SpellListPluralFormat,
    NotChosen,
    ComputerControlLocked,
    WeaponCorroded,
    SummoningUnanswered,
    NoPathFromHere,
    MonsterDissipates,
    BackpackFull,
    NameStringPrefix,
}

/// <summary>
/// The interface messages of the original, read from the player's installed DSUN.EXE (its bytes come from the host through <see cref="UseSource"/>, because the game rules read no file; accepted only when their SHA-256 is
/// <see cref="ExecutableSha256"/> or a translation of it made in place (<see cref="IsKnownBuild"/>), since the positions below belong to that build). Nothing of the game's text is embedded in the program, in the tests or in the
/// documents: code asks for a <see cref="OriginalMessage"/>, a test compares with the same call.
/// DIVERGENCE (no game): <see cref="Get"/> returns the neutral placeholder "[Name]___" (the name of the message in square brackets, cut or padded with underscores to the message's real length) for every message, so a program or a
/// test that runs without the game shows names instead of the game's words; the game itself cannot run without its executable. Tests whose result depends on the real
/// wording or on the format placeholders (%Fs, %d, ...) return early when <see cref="Available"/> is false.
/// </summary>
public static class OriginalText
{
    /// <summary>The SHA-256 of the DSUN.EXE the positions of the table belong to.</summary>
    public const string ExecutableSha256 = "7bbd84f105b1ebe538a4abdfccdb2bacbf5b4fa763b45fa3a84499780f1d8c96";

    /// <summary>
    /// The SHA-256 of the fan Russian translation's DSUN.EXE (release 1.0, applied to <see cref="ExecutableSha256"/>): it changes 4,800 bytes between exe 0x48CED and the file's end in
    /// place, each a text byte (printable, newline or NUL) in both builds, so the code, the tables and the positions below are the original's (a shorter message is padded with NUL bytes) and it
    /// is read as the original is.
    /// </summary>
    public const string RussianTranslationSha256 = "2350729dad99d77fe68ee647db25ae7488bc10df1d6f4c30a6a236bb7764bd10";

    /// <summary>Whether a DSUN.EXE with this SHA-256 (lower-case hex) keeps the original's positions: the original, or a translation of it made in place.</summary>
    public static bool IsKnownBuild(string? sha256) => sha256 is ExecutableSha256 or RussianTranslationSha256;

    /// <summary>A few words naming a known build (<see cref="IsKnownBuild"/>) for the log and the problem report, or null for another build.</summary>
    public static string? DescribeBuild(string? sha256) => sha256 switch
    {
        ExecutableSha256 => "version 1.10",
        RussianTranslationSha256 => "version 1.10 with the Russian translation 1.0",
        _ => null,
    };

    private readonly record struct Position(int At, int Length);

    // One row per message, in the order of OriginalMessage: the file offset in DSUN.EXE and the length in bytes. Where the same words occur at several places in the
    // executable (the original keeps one copy per use) the first is used; the words are the same.
    private static readonly Position[] Table =
    [
        new(0x49F48, 14),   // orig: exe 0x49F48, PressContinue
        new(0x49F60, 16),   // orig: exe 0x49F60, AnswerYesNo
        new(0x49764, 12),   // orig: exe 0x49764, DefaultName
        new(0x49AB4, 10),   // orig: exe 0x49AB4, NumberedDefault
        new(0x48CF7, 23),   // orig: exe 0x48CF7, NoCharacters
        new(0x48D12, 19),   // orig: exe 0x48D12, DeletePerson
        new(0x491CB, 11),   // orig: exe 0x491CB, UseableBy
        new(0x49D3D, 22),   // orig: exe 0x49D3D, BadControl
        new(0x49F9E, 12),   // orig: exe 0x49F9E, BadScriptExit
        new(0x48F14, 11),   // orig: exe 0x48F14, OutOfAmmo
        new(0x49558, 16),   // orig: exe 0x49558, NoLineOfSight
        new(0x4954B, 12),   // orig: exe 0x4954B, TooFarAway
        new(0x48F56, 15),   // orig: exe 0x48F56, NothingHappens
        new(0x4BD65, 27),   // orig: exe 0x4BD65, SpellAlreadyKnown
        new(0x4BD51, 19),   // orig: exe 0x4BD51, SpellLearned
        new(0x4BDA0, 27),   // orig: exe 0x4BDA0, CannotLearnFromItem
        new(0x4BDC0, 12),   // orig: exe 0x4BDC0, TwoHandedFormat
        new(0x4BDE7, 11),   // orig: exe 0x4BDE7, ArmorBonusFormat
        new(0x4A653, 36),   // orig: exe 0x4A653, SliderFrameFailed
        new(0x4A678, 37),   // orig: exe 0x4A678, SliderFillFailed
        new(0x4BA05, 11),   // orig: exe 0x4BA05, SphereAir
        new(0x4B9AA, 19),   // orig: exe 0x4B9AA, EnhanceToLevelFormat
        new(0x4B986, 21),   // orig: exe 0x4B986, PickPower
        new(0x4B9BE, 11),   // orig: exe 0x4B9BE, IsEnhanced
        new(0x4B9CA, 10),   // orig: exe 0x4B9CA, IsLearned
        new(0x4B847, 16),   // orig: exe 0x4B847, NotEnoughMoney
        new(0x4B865, 20),   // orig: exe 0x4B865, CannotSell
        new(0x4B87A, 17),   // orig: exe 0x4B87A, OfferFormat
        new(0x4B937, 15),   // orig: exe 0x4B937, ChooseSpell
        new(0x4B94D, 11),   // orig: exe 0x4B94D, IsLearnedMark
        new(0x4BBC2, 11),   // orig: exe 0x4BBC2, TurnUndead
        new(0x4A7AC, 14),   // orig: exe 0x4A7AC, CharmedFormat
        new(0x4A7E9, 22),   // orig: exe 0x4A7E9, WeaponInHand
        new(0x4AE84, 24),   // orig: exe 0x4AE84, RestRefusal
        new(0x4AE9D, 15),   // orig: exe 0x4AE9D, PartyRests
        new(0x4A76C, 10),   // orig: exe 0x4A76C, GameSaved
        new(0x4A753, 24),   // orig: exe 0x4A753, SaveFailed
        new(0x4A747, 11),   // orig: exe 0x4A747, SavingGame
        new(0x4A777, 12),   // orig: exe 0x4A777, LoadingGame
        new(0x4A403, 13),   // orig: exe 0x4A403, IsLeaderFormat
        new(0x4A5A3, 10),   // orig: exe 0x4A5A3, GuardsFormat
        new(0x4A3EA, 24),   // orig: exe 0x4A3EA, PressRightButton
        new(0x4A17E, 18),   // orig: exe 0x4A17E, InactiveCharacter
        new(0x4A4A6, 22),   // orig: exe 0x4A4A6, ComputerControlOn
        new(0x4AD6D, 14),   // orig: exe 0x4AD6D, HelpReturnToGame
        new(0x4BC6E, 10),   // orig: exe 0x4BC6E, HitPointsPrefix
        new(0x4BC6E, 23),   // orig: exe 0x4BC6E, HelpHitPoints
        new(0x4BC86, 27),   // orig: exe 0x4BC86, HelpPsionicPoints
        new(0x4BCA2, 14),   // orig: exe 0x4BCA2, HelpCurrentStatus
        new(0x4ACF1, 19),   // orig: exe 0x4ACF1, HelpMusicToggle
        new(0x4AD05, 12),   // orig: exe 0x4AD05, HelpMusicVolume
        new(0x4AD12, 20),   // orig: exe 0x4AD12, HelpEffectsToggle
        new(0x4AD27, 19),   // orig: exe 0x4AD27, HelpEffectsVolume
        new(0x4AD3B, 15),   // orig: exe 0x4AD3B, HelpDifficulty
        new(0x4AD4B, 17),   // orig: exe 0x4AD4B, HelpAnimations
        new(0x4A6EA, 12),   // orig: exe 0x4A6EA, FindMoneyFormat
        new(0x4A6F7, 16),   // orig: exe 0x4A6F7, TooBigToCarry
        new(0x4A708, 23),   // orig: exe 0x4A708, TooManyItems
        new(0x4A720, 13),   // orig: exe 0x4A720, GetsItemFormat
        new(0x4A3DF, 10),   // orig: exe 0x4A3DF, SelectFormat
        new(0x4A411, 15),   // orig: exe 0x4A411, MakeLeaderFormat
        new(0x4A434, 20),   // orig: exe 0x4A434, ComputerControlPrefix
        new(0x4BC13, 14),   // orig: exe 0x4BC13, HelpViewCharacter
        new(0x4BC22, 14),   // orig: exe 0x4BC22, HelpViewInventory
        new(0x4BC31, 22),   // orig: exe 0x4BC31, HelpCastSpell
        new(0x4BC48, 21),   // orig: exe 0x4BC48, HelpSpellEffects
        new(0x4BC5E, 15),   // orig: exe 0x4BC5E, HelpMemorizeSpells
        new(0x499B9, 11),   // orig: exe 0x499B9, AlignmentLawfulGood
        new(0x499C5, 14),   // orig: exe 0x499C5, AlignmentLawfulNeutral
        new(0x499D4, 11),   // orig: exe 0x499D4, AlignmentLawfulEvil
        new(0x499E0, 12),   // orig: exe 0x499E0, AlignmentNeutralGood
        new(0x499ED, 12),   // orig: exe 0x499ED, AlignmentTrueNeutral
        new(0x499FA, 12),   // orig: exe 0x499FA, AlignmentNeutralEvil
        new(0x49A07, 12),   // orig: exe 0x49A07, AlignmentChaoticGood
        new(0x49A14, 15),   // orig: exe 0x49A14, AlignmentChaoticNeutral
        new(0x4BB0F, 27),   // orig: exe 0x4BB0F, SpellListHelpFormat
        new(0x4BAC8, 18),   // orig: exe 0x4BAC8, SelectSpellLevel
        new(0x4A2C6, 17),   // orig: exe 0x4A2C6, IllegalPlacement
        new(0x4A814, 17),   // orig: exe 0x4A814, ArmorCorroded
        new(0x4B99C, 13),   // orig: exe 0x4B99C, HaveMorePicks
        new(0x4BB30, 28),   // orig: exe 0x4BB30, SpellListZeroFormat
        new(0x4BB4D, 26),   // orig: exe 0x4BB4D, SpellListPluralFormat
        new(0x4B959, 18),   // orig: exe 0x4B959, NotChosen
        new(0x4A473, 26),   // orig: exe 0x4A473, ComputerControlLocked
        new(0x4A800, 18),   // orig: exe 0x4A800, WeaponCorroded
        new(0x4A827, 30),   // orig: exe 0x4A827 (DS:1EC7), SummoningUnanswered
        new(0x49539, 17),   // orig: exe 0x49539 (DS:0BD9), NoPathFromHere
        new(0x4A7BB, 23),   // orig: exe 0x4A7BB (DS:1E5B), MonsterDissipates
        new(0x4A197, 13),   // orig: exe 0x4A197 (DS:1837), BackpackFull
        new(0x3CBE0, 4),    // orig: exe 0x3CBE0 (377E:0000, up to its terminator), NameStringPrefix
    ];

    private static readonly object SourceLock = new();
    private static Func<byte[]?>? source;
    private static Lazy<byte[]?> image = NewImage();
    private static readonly string?[] Cache = new string?[Table.Length];

    /// <summary>
    /// Where the bytes of DSUN.EXE come from: the host (or a test) gives a function that returns them, or null when the game is not installed. The game rules read no file
    /// and no environment, so this is the only way the text reaches them. Setting a source forgets every message read so far; without a source the messages are placeholders.
    /// </summary>
    public static void UseSource(Func<byte[]?>? executableBytes)
    {
        lock (SourceLock)
        {
            source = executableBytes;
            image = NewImage();
            Array.Clear(Cache);
        }
    }

    /// <summary>Whether the player's DSUN.EXE (the expected build) was found, so that <see cref="Get"/> returns the game's words.</summary>
    public static bool Available => image.Value != null;

    /// <summary>The number of messages in the table (the tests compare it with the enum).</summary>
    internal static int Count => Table.Length;

    /// <summary>The message as the game has it (Latin-1 bytes at its position), or the placeholder "[Name]" without the game.</summary>
    public static string Get(OriginalMessage id)
    {
        var index = (int)id;
        if ((uint)index >= (uint)Table.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }
        if (Cache[index] is { } known)
        {
            return known;
        }
        var position = Table[index];
        var text = Placeholder(id, position.Length);
        if (image.Value is { } exe && position.At + position.Length <= exe.Length)
        {
            text = Read(exe, position.At, position.Length);
        }
        return Cache[index] = text;
    }

    /// <summary>
    /// The message at a position, up to a NUL byte: the original's messages fill their whole length (none holds a NUL), a translation made in place pads a shorter text with NULs.
    /// </summary>
    internal static string Read(byte[] exe, int at, int length)
    {
        var end = Array.IndexOf(exe, (byte)0, at, length);
        return Encoding.Latin1.GetString(exe, at, end >= 0 ? end - at : length);
    }

    // The name in square brackets, cut or padded with underscores to the length of the real message, so that a fake executable image a test builds
    // keeps every text at its place and its length.
    private static string Placeholder(OriginalMessage id, int length)
    {
        var name = "[" + id + "]";
        return name.Length >= length ? name[..length] : name + new string('_', length - name.Length);
    }

    private static Lazy<byte[]?> NewImage() => new(ReadExecutable);

    // The bytes the host gave, kept only when they are the build the table belongs to.
    private static byte[]? ReadExecutable()
    {
        var bytes = source?.Invoke();
        return bytes != null && IsKnownBuild(Convert.ToHexStringLower(SHA256.HashData(bytes))) ? bytes : null;
    }
}