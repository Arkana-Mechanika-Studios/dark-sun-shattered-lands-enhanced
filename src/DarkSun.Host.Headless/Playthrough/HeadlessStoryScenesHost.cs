using DarkSun.Content.Gff;
using DarkSun.Core.Cinematics;

namespace DarkSun.Host.Headless.Playthrough;

/// <summary>
/// The story scenes of a headless playthrough (the recorded sessions' scene stages): the cinematic file is opened and a scene is accepted when the file holds its script, but no frame is drawn and
/// no sound is made, so the stage's effect on the world is the lifecycle's own (<see cref="StoryScenes.Play"/>: the scene torn down and opened again).
/// </summary>
// orig: the routines the lifecycle calls, as IStoryScenesHost names them: sub_6BBAD(0x53C) exe 0x6205D opens CINE.GFF, sub_98640 exe 0x91D10 (Movie.Run) reads the "ACF " script of the id
// first and fails with error 0x36000F when there is none
// DIVERGENCE: Movie.Run's frames, palette, music and sound cues are the SDL host's (SdlStoryScenesHost); this host stops at the script lookup. A scene that plays in the SDL host and
// is refused here is a script-less id; the projection after the stage holds no display state, so the two hosts' projections agree
internal sealed class HeadlessStoryScenesHost(string folder) : IStoryScenesHost
{
    private static readonly GffTag Acf = GffTag.Parse("ACF ");

    private GffArchive? _cine;
    private GffArchive? _open;

    /// <inheritdoc />
    public bool Enabled => true;

    /// <inheritdoc />
    public bool EnterMode(int mode) => true;

    /// <inheritdoc />
    public void LeaveMode(int again)
    {
    }

    /// <inheritdoc />
    public bool OpenSceneFile()
    {
        var path = Path.Combine(folder, "CINE.GFF");
        if (_cine is null)
        {
            if (!File.Exists(path))
            {
                return false;
            }
            _cine = GffArchive.Parse(File.ReadAllBytes(path));
        }
        _open = _cine;
        return true;
    }

    /// <inheritdoc />
    public void CloseSceneFile() => _open = null;

    /// <inheritdoc />
    public bool PlayScene(int scene) => _open?.ReadChunk(Acf, scene) is { Length: > 0 };

    /// <inheritdoc />
    public void EndPlayer()
    {
    }

    /// <inheritdoc />
    public void ClearPages()
    {
    }

    /// <inheritdoc />
    public void FadeToBlack()
    {
    }

    /// <inheritdoc />
    public void PrepareDisplay()
    {
    }

    /// <inheritdoc />
    public void HoldScene()
    {
    }

    /// <inheritdoc />
    public bool LoadStill(int id) => false;

    /// <inheritdoc />
    public void ShowStill()
    {
    }

    /// <inheritdoc />
    public void Wait(int ticks)
    {
    }

    /// <inheritdoc />
    public void ResumeScene()
    {
    }
}
