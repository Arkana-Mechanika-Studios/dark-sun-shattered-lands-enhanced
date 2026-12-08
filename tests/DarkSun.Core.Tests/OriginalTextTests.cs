using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// <see cref="OriginalText"/>: one table row per message, every message readable from the player's DSUN.EXE when it is installed, and the neutral placeholder
/// (the message's name in square brackets) otherwise. Nothing of the game's wording is in this file.
/// </summary>
public sealed class OriginalTextTests
{
    [Fact]
    public void TheTableHasOneRowPerMessage() => Assert.Equal(Enum.GetValues<OriginalMessage>().Length, OriginalText.Count);

    [Fact]
    public void EveryMessageIsTheGamesTextOrItsPlaceholder()
    {
        foreach (var id in Enum.GetValues<OriginalMessage>())
        {
            var text = OriginalText.Get(id);
            Assert.NotEmpty(text);
            if (OriginalText.Available)
            {
                Assert.DoesNotContain(text, c => c < ' ' || c > '~');          // the game's messages are printable ASCII
                Assert.False(text.StartsWith($"[{id}", StringComparison.Ordinal));
            }
            else
            {
                var name = $"[{id}]";
                Assert.StartsWith(name.Length > text.Length ? name[..text.Length] : name, text);
            }
        }
    }

    [Fact]
    public void VersionOneTenAndTheRussianTranslationMadeInPlaceAreKnownBuildsAndOthersAreNot()
    {
        // a player report (2026-12): the fan Russian translation rewrites only text bytes of DSUN.EXE in place, so its positions are the original's
        Assert.True(OriginalText.IsKnownBuild(OriginalText.ExecutableSha256));
        Assert.True(OriginalText.IsKnownBuild(OriginalText.RussianTranslationSha256));
        Assert.False(OriginalText.IsKnownBuild(new string('0', 64)));
        Assert.False(OriginalText.IsKnownBuild(null));
        Assert.Equal("version 1.10", OriginalText.DescribeBuild(OriginalText.ExecutableSha256));
        Assert.Contains("Russian", OriginalText.DescribeBuild(OriginalText.RussianTranslationSha256));
        Assert.Null(OriginalText.DescribeBuild(new string('0', 64)));
    }

    [Fact]
    public void AMessageEndsAtItsLengthOrAtTheNulByteThatPadsAShorterTranslation()
    {
        byte[] exe = [.. "xxABCDEyy"u8];
        Assert.Equal("ABCDE", OriginalText.Read(exe, 2, 5));
        exe[5] = 0;
        Assert.Equal("ABC", OriginalText.Read(exe, 2, 5));
        exe[2] = 0;
        Assert.Equal("", OriginalText.Read(exe, 2, 5));
    }

    [Fact]
    public void AMessageOutsideTheTableIsRejected() => Assert.Throws<ArgumentOutOfRangeException>(() => OriginalText.Get((OriginalMessage)(-1)));
}
