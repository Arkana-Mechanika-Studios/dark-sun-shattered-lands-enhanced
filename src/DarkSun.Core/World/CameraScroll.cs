namespace DarkSun.Core.World;

/// <summary>
/// The movers of the camera other than the "set the origin" services of <see cref="Viewport"/>: the scroll that brings an actor
/// into the window (the combat turn focus) and the step with which the window follows the selected party member. Both move the
/// view's origin (DS:1178/117A) in steps of the scroll words and redraw after each step; the pixels are the host's
/// (<see cref="Scrolled"/>), the state is here.
/// </summary>
// orig: sub_28F8D exe 0x1E38D (the scroll to an actor), sub_324F3 exe 0x278F3 with its helper sub_32445 exe 0x27845 (one step of the
// window), the scroll redraw sub_31F58 exe 0x27358 (its state part), sub_6C0D6 exe 0x62586 (the scroll words), the walk's call in sub_273B3 exe 0x1C7B3
public sealed class CameraScroll(GameWorld world)
{
    /// <summary>The direction value of "no step".</summary>
    public const int NoDirection = 8;

    private const int ScrollStep = 0x20;
    private const int FollowStep = 0x10;
    private const int WindowWidth = Viewport.Width;
    private const int WindowHeight = Viewport.Height;

    // orig: the byte tables at DS:2F52 (x) and DS:2F5B (y), nine entries each: the eight directions and the "none" 8
    private static readonly sbyte[] DirectionX = [0, 1, 1, 1, 0, -1, -1, -1, 0];
    private static readonly sbyte[] DirectionY = [-1, -1, 0, 1, 1, 1, 0, -1, 0];

    /// <summary>The left margin of the window inside which the followed actor may walk before the window moves (in window pixels).</summary>
    // orig: the words DS:2F6F, 2F71, 2F73 and 2F75 (initial data, written by no code): the margins left, top, right and bottom
    public short LeftMargin { get; set; } = 140;

    /// <summary>The top margin (DS:2F71).</summary>
    public short TopMargin { get; set; } = 70;

    /// <summary>The right margin (DS:2F73).</summary>
    public short RightMargin { get; set; } = 190;

    /// <summary>The bottom margin (DS:2F75).</summary>
    public short BottomMargin { get; set; } = 130;

    /// <summary>The window's step in x (DS:9B5C): the scroll's move per step and the follow's.</summary>
    // orig: word DS:9B5C, written by sub_6C0D6 (the options code: 16; the scroll to an actor: 32 while it runs)
    // DIVERGENCE: 16, the value the options code leaves; the rewrite does not apply the options
    public short StepX { get; set; } = FollowStep;

    /// <summary>The window's step in y (DS:9B5A).</summary>
    // orig: word DS:9B5A
    public short StepY { get; set; } = FollowStep;

    /// <summary>The redraw's pixel step in x (DS:9B58): 4 with the animations on, else 16.</summary>
    // orig: word DS:9B58
    public short DrawStepX { get; set; } = 4;

    /// <summary>The redraw's pixel step in y (DS:9B56).</summary>
    // orig: word DS:9B56
    public short DrawStepY { get; set; } = 4;

    /// <summary>The animation stepping the scroll redraw runs at the new origin; set by the world update.</summary>
    public AnimationStepping? Stepping { get; set; }

    /// <summary>
    /// The window moved one step in a direction and the world was redrawn at the new origin: the host draws it. Not raised when
    /// nothing moved.
    /// </summary>
    // orig: the drawing of sub_31F58 (the strips, the screen update)
    public event Action<int>? Scrolled;

    /// <summary>Sets the four scroll words.</summary>
    // orig: sub_6C0D6 (matched C, overlay 166, exe 0x62586; the stack words a0, a2, a4, a6 are the parameters in order): DS:9B58 = a0, DS:9B56 = a2, DS:9B5C = a4, DS:9B5A = a6, then sub_25095
    // (sub_25095 stores the two draw steps for the VGA scroll kernel, a replaced.csv row: they are DrawStepX and DrawStepY here)
    public void SetSteps(int drawStepX, int drawStepY, int stepX, int stepY)
    {
        DrawStepX = (short)drawStepX;
        DrawStepY = (short)drawStepY;
        StepX = (short)stepX;
        StepY = (short)stepY;
    }

    /// <summary>Whether an actor's cached position is strictly inside the window, with unsigned compares.</summary>
    // orig: sub_2587A exe 0x1AC7A (matched C)
    public bool Shows(int actor)
    {
        var view = world.Engine.View;
        var (x, y) = world.Actors.CachedPosition(actor);
        return x > (ushort)view.X && (ushort)(view.X + WindowWidth) > x && y > (ushort)view.Y && (ushort)(view.Y + WindowHeight) > y;
    }

    /// <summary>
    /// Brings an actor into the window: nothing happens when the window already shows it; otherwise the window scrolls toward the
    /// origin that centres the actor (snapped to 8 pixels and held inside the map) in steps of 32 pixels, redrawing after each,
    /// until the origin's 32-pixel cell is the target's or a step cannot move.
    /// </summary>
    // orig: sub_28F8D exe 0x1E38D (symbolic assembly): sub_2587A, the clamp, sub_6C0D6(32 x 4), DS:2F46 = 8, then the loop of sub_1975B
    // (the direction between the 32-pixel cells), sub_324F3 and sub_31F58, and at the end DS:2F46 = 8 and sub_6C0D6 with the options' words
    // (4, 4, 16, 16 with the animations on, else 16 x 4)
    public void ScrollToActor(int actor)
    {
        var view = world.Engine.View;
        if (Shows(actor))
        {
            return;
        }
        var (cachedX, cachedY) = world.Actors.CachedPosition(actor);
        var targetX = (short)((short)(cachedX - 0xA0) & -8);
        var targetY = (short)((short)(cachedY - 0x64) & -8);
        if (targetX < 0)
        {
            targetX = 0;
        }
        if (targetY < 0)
        {
            targetY = 0;
        }
        if ((short)(targetX + 0x140) > 0x800)
        {
            targetX = 0x6C0;
        }
        if ((short)(targetY + 0xC8) > 0x620)
        {
            targetY = 0x558;
        }
        SetSteps(ScrollStep, ScrollStep, ScrollStep, ScrollStep);
        view.ScrollStep = 8;
        var builder = world.PathService.Builder;
        bool arrived;
        do
        {
            int direction = builder.Direction(view.X / 32, view.Y / 32, targetX / 32, targetY / 32);
            if (Step(ref direction, targetX, targetY))
            {
                Redraw(direction);
                view.Pending = 0;
                arrived = targetX / 32 == view.X / 32 && targetY / 32 == view.Y / 32;
            }
            else
            {
                arrived = true;
            }
        }
        while (!arrived);
        view.ScrollStep = 8;
        if (world.CombatState.AnimationMode != 0)
        {
            SetSteps(4, 4, 0x10, 0x10);
        }
        else
        {
            SetSteps(0x10, 0x10, 0x10, 0x10);
        }
    }

    /// <summary>
    /// The window follows the selected party member (or, in combat, the active actor) that began a step: when the step would take
    /// it out of the window's margins the window moves a step and the world is redrawn. Returns whether the window moved; the
    /// direction may be replaced by the one the window moved in.
    /// </summary>
    // orig: the call in world_update_active_actor sub_273B3 exe 0x1C7B3: sub_324F3 at the actor's cached position, then
    // sub_31F58(1, direction, DS:1178, DS:117A) and DS:11B6 = 0
    public bool Follow(ref int direction, int pixelX, int pixelY)
    {
        var view = world.Engine.View;
        if (!Step(ref direction, pixelX, pixelY))
        {
            return false;
        }
        Redraw(direction);
        view.Pending = 0;
        return true;
    }

    /// <summary>
    /// Scrolls the window by an offset given in screen coordinates (the pointer's place at the screen's edge): the direction is the one from the
    /// screen's middle to the offset, and the window follows the point that far from its origin, as it follows an actor.
    /// </summary>
    /// <param name="x">the screen x of the point the window is to move toward</param>
    /// <param name="y">the screen y of the point</param>
    /// <returns>whether the window moved</returns>
    // orig: sub_25E49 exe 0x1B249 (matched C): v2 = sub_291F9 (ScreenDirection.Of) of the two words; the target is the two words plus the view's origin
    // (DS:1178, DS:117A); sub_324F3, sub_31F58 with 1 and the direction, and DS:11B6 = 0 are Follow; nothing happens when the window did not move
    // C: the sums are 16-bit
    public bool ScrollBy(int x, int y)
    {
        var view = world.Engine.View;
        var direction = ScreenDirection.Of((short)x, (short)y);
        return Follow(ref direction, (short)(x + view.X), (short)(y + view.Y));
    }

    /// <summary>
    /// One step of the window toward a pixel. When the pixel is far outside the window, or the step in the direction would leave
    /// the pixel too near a margin of the window, the window moves by the step words in the direction, the direction being replaced
    /// by the nearest one that keeps the window inside the map.
    /// </summary>
    // orig: sub_324F3 exe 0x278F3 (symbolic assembly; the arguments are the direction, the view's two words by address, the pixel); tests: CameraScrollTests,
    // WorldTablesTests
    // C: the direction is left changed even when the call answers false because the new direction is 8
    public bool Step(ref int direction, int targetX, int targetY)
    {
        var view = world.Engine.View;
        if (!NeedsStep(direction, view.X, view.Y, (short)targetX, (short)targetY))
        {
            return false;
        }
        var x = (short)(view.X + DirectionX[direction] * StepX);
        var y = (short)(view.Y + DirectionY[direction] * StepY);
        var right = (short)(x + 0x13F);
        var bottom = (short)(y + 0xC7);
        int dx = DirectionX[direction];
        int dy = DirectionY[direction];
        if ((dx < 0 && x < 0) || (dx > 0 && right >= Viewport.MapWidth))
        {
            dx = 0;
        }
        if ((dy < 0 && y < 0) || (dy > 0 && bottom >= Viewport.MapHeight))
        {
            dy = 0;
        }
        var index = 0;
        while (index < 8 && !(DirectionX[index] == dx && DirectionY[index] == dy))
        {
            index++;
        }
        if (direction != index)
        {
            direction = index;
            x = (short)(view.X + DirectionX[index] * StepX);
            y = (short)(view.Y + DirectionY[index] * StepY);
        }
        if (direction == NoDirection)
        {
            return false;
        }
        view.X = x;
        view.Y = y;
        return true;
    }

    /// <summary>Whether a pixel asks the window to move: it is far outside the window, or its place after a step in the direction is at a margin or outside.</summary>
    // orig: sub_32445 exe 0x27845 (symbolic assembly, the near helper of sub_324F3); tests: CameraScrollTests, ScrollFitTests
    // C: every quantity is a signed word; the product of a step and a step word is its low word
    // DIVERGENCE: a direction above 8 reads the bytes that follow the tables in the original (the next table); here it has no step
    internal bool NeedsStep(int direction, short viewX, short viewY, short x, short y)
    {
        if (x < viewX || y < viewY || (short)(viewX + WindowWidth) < x || (short)(viewY + WindowHeight) < y)
        {
            return true;
        }
        var (dx, dy) = (uint)direction < DirectionX.Length ? (DirectionX[direction], DirectionY[direction]) : ((sbyte)0, (sbyte)0);
        var relativeX = (short)(x - viewX + dx * StepX);
        var relativeY = (short)(y - viewY + dy * StepY);
        if (relativeX < LeftMargin && dx < 1)
        {
            return true;
        }
        if (relativeY < TopMargin && dy < 1)
        {
            return true;
        }
        if (relativeX > RightMargin && dx > -1)
        {
            return true;
        }
        if (relativeY > BottomMargin && dy > -1)
        {
            return true;
        }
        return relativeX < 0 || relativeX > WindowWidth || relativeY < 0 || relativeY > WindowHeight;
    }

    /// <summary>The scroll buffers exist: the strip positions are adjusted for the pre-rendered margin.</summary>
    // orig: word DS:2F44 (sub_31917 sets it when the scene's scroll buffers are allocated, sub_319A7 clears it)
    // DIVERGENCE: set; the rewrite has no scroll buffers, the original has them while a scene plays
    public bool Buffers { get; set; } = true;

    // orig: the accumulators DS:9B68/9B6A, 9B6C/9B6E and 9B64/9B66 (how much of the vertical, horizontal and corner strips the scroll used)
    private ushort _verticalX, _verticalY, _horizontalX, _horizontalY, _cornerX, _cornerY;

    // orig: words DS:9434 and DS:9436: the first and the last pixel step of the redraw's loop
    private ushort _firstStep, _lastStep;

    // orig: the three scroll surfaces made by sub_2E013 exe 0x23413: DS:9B62 (320 x 64), DS:9B60 (64 x 200), DS:9B5E (64 x 64)
    private const int StripLong = 320;
    private const int StripShort = 64;
    private const int StripTall = 200;

    // orig: sub_31F58 exe 0x27358 (symbolic assembly, with its out-of-line parts at exe 0x27474..0x27845): the state part of the scroll
    // redraw. When the direction is not the last one or the strips are used up it draws the leading strips (horizontal, vertical and
    // corner) with sub_2DBD2, which builds the deferred objects they reach and keeps the actors' drawn mark; then, for each pixel step,
    // the animation pass runs at the new origin (sub_3060C, then sub_306DC for the actors whose command ended). DS:2F46 is the direction.
    // DIVERGENCE: the strips' pixels, the scroll blits and the screen update are the host's (Scrolled)
    private void Redraw(int direction)
    {
        var view = world.Engine.View;
        if (!world.Engine.Animations.ResourcesEnabled)
        {
            return;
        }
        var mask = world.Engine.Input.UpdateMode == 1 ? 6 : 7;
        var continuing = direction == view.ScrollStep
            && (ushort)(_verticalX + StepX - DrawStepX) <= 0x40 && (ushort)(_horizontalY + StepY - DrawStepY) <= 0x40;
        if (!continuing)
        {
            view.ScrollStep = (short)direction;
            _verticalX = _verticalY = _horizontalX = _horizontalY = _cornerX = _cornerY = 0;
            DrawStrips(direction, view.X, view.Y, mask);
        }
        var stepping = Stepping;
        var count = 0;
        var includeMoving = world.Engine.Input.UpdateMode == 1;
        for (var step = _firstStep; step <= _lastStep && _firstStep != 0; step += _firstStep)
        {
            if (count > 0)
            {
                stepping?.Complete(count);
            }
            count = stepping?.Pass(view.X, view.Y, includeMoving, out _, includeMoving ? 1 : 0) ?? 0;
            _horizontalX += (ushort)DrawStepX;
            _horizontalY += (ushort)DrawStepY;
            _verticalX += (ushort)DrawStepX;
            _verticalY += (ushort)DrawStepY;
            _cornerX += (ushort)DrawStepX;
            _cornerY += (ushort)DrawStepY;
            if (step + _firstStep > ushort.MaxValue)
            {
                break;
            }
        }
        if (count > 0)
        {
            stepping?.Complete(count);
        }
        Scrolled?.Invoke(direction);
    }

    // orig: the strip blocks of sub_31F58: the horizontal strip when the direction has a vertical part, the vertical strip when it has a
    // horizontal part, and the corner when it has both
    private void DrawStrips(int direction, short viewX, short viewY, int mask)
    {
        var caches = world.Engine.View.Caches;
        int dx = DirectionX[direction];
        int dy = DirectionY[direction];
        if (dy != 0)
        {
            var x = (short)(viewX - dx * StepX);
            var y = (short)(dy < 1 ? viewY : viewY + WindowHeight - StepY);
            AdjustY(ref y, ref _horizontalY, dy);
            _horizontalY += (ushort)DrawStepY;
            _horizontalX += (ushort)DrawStepX;
            caches?.Draw(x, y, x + StripLong - 1, y + StripShort - 1, mask);
            _firstStep = (ushort)DrawStepY;
            _lastStep = (ushort)StepY;
        }
        if (dx != 0)
        {
            var x = (short)(dx < 1 ? viewX : viewX + WindowWidth - StepX);
            var y = (short)(viewY - dy * StepY);
            AdjustX(ref x, ref _verticalX, dx);
            _verticalX += (ushort)DrawStepX;
            _verticalY += (ushort)DrawStepY;
            caches?.Draw(x, y, x + StripShort - 1, y + StripTall - 1, mask);
            _firstStep = (ushort)DrawStepX;
            _lastStep = (ushort)StepX;
            if (dy != 0)
            {
                var cornerX = (short)(dx < 1 ? viewX : viewX + WindowWidth - StepX);
                var cornerY = (short)(dy < 1 ? viewY : viewY + WindowHeight - StepY);
                AdjustX(ref cornerX, ref _cornerX, dx);
                AdjustY(ref cornerY, ref _cornerY, dy);
                _cornerX += (ushort)DrawStepX;
                _cornerY += (ushort)DrawStepY;
                caches?.Draw(cornerX, cornerY, cornerX + StripShort - 1, cornerY + StripShort - 1, mask);
                _firstStep = Math.Max((ushort)DrawStepX, (ushort)DrawStepY);
                _lastStep = Math.Max((ushort)StepX, (ushort)StepY);
            }
        }
    }

    // orig: sub_31EB9 exe 0x272B9 (x, with DS:9B5C) has the body of sub_31F03 (y, with DS:9B5A): both are ScrollStrip.Adjust
    private void AdjustX(ref short coordinate, ref ushort accumulator, int direction) => Adjust(ref coordinate, ref accumulator, direction, StepX);

    private void AdjustY(ref short coordinate, ref ushort accumulator, int direction) => Adjust(ref coordinate, ref accumulator, direction, StepY);

    private void Adjust(ref short coordinate, ref ushort accumulator, int direction, short step)
    {
        var overshoot = (short)accumulator;
        ScrollStrip.Adjust(Buffers, step, (sbyte)direction, ref coordinate, ref overshoot);
        accumulator = (ushort)overshoot;
    }
}
