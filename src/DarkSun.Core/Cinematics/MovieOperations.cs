namespace DarkSun.Core.Cinematics;

/// <summary>
/// Fills the player's operation table: which routine each opcode of the cinematic script calls.
/// </summary>
// orig: the jump table at exe 0x92222 of the script interpreter: 128 words, 49 of them not the default (the end and 48 operations); the others point at the poll that
// ends every instruction. The overlay stubs the live entries call (segments 432A, 432E, 433C, 4347, 434B and 4351, five bytes each from offset
// 0x20) are the entry lists of overlays 201, 202, 203, 205, 206 and 208 in order; tests: MovieScriptTests
public static class MovieOperations
{
    /// <summary>
    /// Registers every operation the cinematic script can call.
    /// </summary>
    /// <param name="movie">the player; its table is filled</param>
    /// <param name="transition">the screen transition effects (opcodes 0x50..0x5E)</param>
    /// <param name="movieTransition">the player's own transitions (0x3C..0x40)</param>
    /// <param name="scene">the scene operations (0x79..0x7F)</param>
    // The opcodes 0x64 and 0x67 (start a music cue, play a sound cue) call the sound rules the player was given (Movie.StartMusicCue, Movie.PlaySoundCue).
    public static void Install(Movie movie, Transition transition, MovieTransition movieTransition, MovieScene scene)
    {
        var table = movie.Operations;
        table[0x03] = new(movie.ClaimInput);
        table[0x04] = new(() =>
        {
            movie.ReleaseInput();
            return 1;
        }, Checked: false);
        table[0x05] = new(movie.DrawFrame);
        table[0x06] = new(movie.WaitTicks);
        table[0x07] = new(movie.Rewind);
        table[0x08] = new(movie.WaitWithBackground);
        table[0x14] = new(movie.SetStagedColour, Checked: false);
        table[0x15] = new(movie.CommitStagedPalette);
        table[0x16] = new(movie.LoadPaletteOperation);
        table[0x17] = new(movie.RequireOperand);
        table[0x18] = new(movie.RequireEitherOperand);
        table[0x19] = new(movie.StartColorCycleOperation);
        table[0x1A] = new(movie.StopColorCycleOperation);
        table[0x28] = new(movie.LoadStill);
        table[0x29] = new(movie.ReleaseStill);
        table[0x2A] = new(movie.DrawStill);
        table[0x2B] = new(movie.FlipPages);
        table[0x2C] = new(Movie.NoOperation);
        table[0x3C] = new(movieTransition.Dissolve);
        table[0x3D] = new(movieTransition.BlockDissolve);
        table[0x3E] = new(MovieTransition.Succeed);
        table[0x3F] = new(movieTransition.PaletteFade);
        table[0x40] = new(movieTransition.PaletteCrossFade);
        table[0x50] = new(transition.CircleClose);
        table[0x51] = new(transition.CircleOpen);
        table[0x52] = new(transition.RectangleClose);
        table[0x53] = new(transition.RectangleOpen);
        table[0x54] = new(transition.EllipseClose);
        table[0x55] = new(transition.EllipseOpen);
        table[0x56] = new(transition.CornerSlide);
        table[0x57] = new(transition.HorizontalBlinds);
        table[0x58] = new(transition.VerticalBlinds);
        table[0x59] = new(transition.CornerRectangle);
        table[0x5A] = new(transition.RowWipe);
        table[0x5B] = new(transition.ColumnWipe);
        table[0x5C] = new(transition.RowsMeet);
        table[0x5D] = new(transition.ColumnsMeet);
        table[0x5E] = new(Transition.Succeed);
        table[0x64] = new(movie.StartMusicCue);
        table[0x65] = new(movie.FadeMusicOut);
        table[0x66] = new(movie.FadeMusicIn);
        table[0x67] = new(movie.PlaySoundCue);
        table[0x79] = new(scene.ScrollLeft);
        table[0x7A] = new(scene.ScrollRight);
        table[0x7B] = new(scene.ScrollUp);
        table[0x7C] = new(scene.ScrollDown);
        table[0x7E] = new(scene.ScrollLayersLeft);
        table[0x7F] = new(scene.ScrollLayersRight);
    }
}
