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
    public void AMessageOutsideTheTableIsRejected() => Assert.Throws<ArgumentOutOfRangeException>(() => OriginalText.Get((OriginalMessage)(-1)));
}
