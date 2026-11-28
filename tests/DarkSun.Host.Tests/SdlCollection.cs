namespace DarkSun.Host.Tests;

/// <summary>
/// The tests that open SDL (hidden windows, the GUI session) or build GUI stacks over the game's files run one at a time: SDL's video subsystem is
/// process-wide and not safe to use from parallel test classes (a parallel run crashed the test host).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SdlCollection
{
    public const string Name = "Sdl";
}
