using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>A combat host that records the menus it is asked to open and the messages it is told, and answers the menus from a queue (0, cancelled, when the queue is empty).</summary>
internal sealed class RecordingMenuHost : ICombatHost
{
    /// <summary>What was asked or told, in order: "menu 'title' [labels]" and "message text".</summary>
    public List<string> Calls { get; } = [];

    /// <summary>The answers the next menus give.</summary>
    public Queue<int> Answers { get; } = new();

    public void Pump()
    {
    }

    public void Redraw()
    {
    }

    public void CenterOn(int actor)
    {
    }

    public int Menu(string title, IReadOnlyList<string> options)
    {
        Calls.Add($"menu '{title}' [{string.Join("|", options)}]");
        return Answers.Count > 0 ? Answers.Dequeue() : 0;
    }

    public void Message(string text) => Calls.Add($"message {text}");

    public void Sound(int id)
    {
    }

    public void Music(int id)
    {
    }
}
