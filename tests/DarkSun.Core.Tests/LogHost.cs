using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>A combat host that writes the notices the world tells (a message popup) to a log.</summary>
internal sealed class LogHost(List<string> log) : ICombatHost
{
    public void Pump() => log.Add("pump");

    public void Redraw() => log.Add("redraw");

    public void CenterOn(int actor) => log.Add("centre");

    public int Menu(string title, IReadOnlyList<string> options) => 0;

    public void Message(string text) => log.Add($"message {text.TrimEnd()}");

    public void Sound(int id) => log.Add("sound");

    public void Music(int id) => log.Add("music");
}
