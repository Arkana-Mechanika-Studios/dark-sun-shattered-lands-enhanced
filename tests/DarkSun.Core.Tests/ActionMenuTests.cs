using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>The object action menu (sub_68C10 and sub_691F7, symbolic assembly read against the disassembly). No original case captured it; the expectations are worked out from the code.</summary>
public sealed class ActionMenuTests
{
    private const int DataSegment = 297312;
    private const int ItemHandle = 100;
    private const int CreatureHandle = 101;
    private const int ItemIndex = 3;
    private const int Template = 4;

    private sealed class Rig
    {
        public Rig(int templateClass = 0, int templateFlags = 0)
        {
            Parts = new PartsWorld();
            World = Parts.World;
            World.InterfaceData = PartsData.FromExecutable(Executable());
            Manager = new ManagerRig();
            Canvas = new PartsCanvas();
            var services = new GuiManagerServices(Manager.Windows, Manager.KeyTarget, Manager.Interaction, Manager.ClipState, Manager.Clips, Manager.Draw, Manager.Cursor, Manager.Pointer,
                Manager.Highlight, Manager.Surfaces, Manager.Font, Manager.Errors, Manager.Display, 319);
            var screen = new ScreenOpenServices(Manager.Manager, services, new GuiDispatcher(Manager.Windows, Manager.KeyTarget), new InputQueue(500), Manager.Display,
                (template, x, y, callback) =>
                {
                    Log.Add($"open {template:X} {x},{y}");
                    if (!WindowCanBeMade)
                    {
                        return null;
                    }
                    Window = MakeWindow();
                    Window.X = x;
                    Window.Y = y;
                    Window.MessageCallback = callback;
                    return Window;
                }, _ => Canvas, mode => Log.Add($"mode {mode}"), (resource, kind) => Log.Add($"cursor {resource:X} {kind}"), () => { }, _ => null, () => { }, () => 2, () => 0);
            Menu = new ActionMenu(World, new ActionMenuServices(screen, handle => Capabilities, (actor, handle) => Log.Add($"look {actor} {handle}"),
                (actor, handle) => Log.Add($"talk {actor} {handle}"), (handle, redraw) => Log.Add($"center {handle} {redraw}"), _ => 0, _ => 0,
                (canvas, handle) => Log.Add($"creature {handle}"), (canvas, item) => Log.Add($"panel {item}"),
                handle =>
                {
                    Log.Add($"pickup {handle}");
                    Hold();
                },
                (x, y, handle) => Log.Add($"dispatch {x} {y} {handle}"), (user, actor) => Log.Add($"use {user} {actor}"), handle => Log.Add($"container {handle}")));
            Parts.Handle(ItemHandle, ObjectKind.Item, ItemIndex);
            Parts.Handle(CreatureHandle, ObjectKind.Combatant, 1);
            Parts.Describe(ItemIndex, 120, Template, 0);
            Parts.Template(Template)[8] = (byte)templateClass;
            Parts.Template(Template)[15] = (byte)templateFlags;
            World.Actors.SetVisibleIndex(ItemHandle, 5);
            World.Actors.SetVisibleIndex(CreatureHandle, 6);
            World.Engine.Input.CursorSource = 2;
            World.SceneMode = 1;
        }

        public PartsWorld Parts { get; }

        public GameWorld World { get; }

        public ManagerRig Manager { get; }

        public PartsCanvas Canvas { get; }

        public ActionMenu Menu { get; }

        public GuiOpenWindow? Window { get; private set; }

        public List<string> Log { get; } = [];

        public int Capabilities { get; set; }

        public bool WindowCanBeMade { get; set; } = true;

        public List<string> States { get; } = [];

        // the held item a pick-up leaves behind
        public void Hold()
        {
            Parts.Describe(1, 101, 3, 0);
            Parts.Hold(1);
            World.Contents.Gather(PartsWorld.Held, World.Inventory.State.HeldGraph);
            World.Inventory.State.HeldNode = 0;
        }

        public string Label(int control) => Window!.Controls.Button(control)!.Label.TrimEnd('\0');

        private GuiOpenWindow MakeWindow()
        {
            var controls = new List<GuiControlRecord> { new(GuiControlTag.Apfm, ActionMenu.BodyControl, 0, 0, 150, 100) };
            foreach (var id in new[] { 0x3BC5, 0x3BC6, 0x3BC7, 0x3BC8, 0x3BC9, 0x3BCA, 0x3BCB, 0x3BCC, 0x3BCD })
            {
                controls.Add(new GuiControlRecord("BUTN", id, 0, 0, 20, 10, Label: new string('\0', 8)));
            }
            var window = new GuiOpenWindow(new GuiControls(controls)) { Id = 5, Frame = new GuiRectangle(0, 0, 149, 99), Body = new GuiControlRecord("WIND", 0, 0, 0, 150, 100) };
            window.Clip.SetToRectangle(new GuiRectangle(0, 0, 319, 199));
            foreach (var control in controls)
            {
                window.Controls.Update(control, c => c with { Callback = window });
            }
            window.Controls.StateChanged = (id, state) => States.Add($"{id:X}={state}");
            return window;
        }

        public int Click(int control) => Menu.Message(GuiMessage.Of(GuiEvent.Control, control, 0, 2, 14, 0, 0, 0));

        public int Body(int action, int x = 0, int y = 0) => Menu.Message(GuiMessage.Of(GuiEvent.Five, ActionMenu.BodyControl, action, 0, 0, 0, x, y));
    }

    private static byte[] Executable()
    {
        var exe = PartsWorld.Executable();
        void Text(int offset, string text) => Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
        string[] captions = ["TAKE", "TALK", "USE"];
        for (var i = 0; i < captions.Length; i++)
        {
            Text(0x3500 + 8 * i, captions[i]);
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + 0x848 + 4 * i), (ushort)(0x3500 + 8 * i));
        }
        Text(0x858, "CREAT");
        Text(0x861, "ITEM");
        Text(0x866, "OPEN");
        Text(0x86B, "USE BY:");
        Text(0x877, "NO ONE");
        Text(0x1D5C, "%dD%d");
        return exe;
    }

    // ---- what is done at once

    [Fact]
    public void AnObjectWithNothingToOfferOnlyTellsTheScriptsItWasLookedAt()
    {
        var rig = new Rig(templateClass: 0x20);

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.Equal(["look 2 100"], rig.Log);
        Assert.Equal(1, rig.World.ItemUse.DetailsToggle);
        Assert.Null(rig.World.ActionWindow.Window);
    }

    [Fact]
    public void TheScriptFlagForLookingIsNotAnOffer()
    {
        var rig = new Rig(templateClass: 0x20);
        rig.Capabilities = 8;

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.Equal(["look 2 100"], rig.Log);
    }

    [Fact]
    public void AnObjectWithNoVisibleObjectOrAnUnknownKindIsLeftAlone()
    {
        var rig = new Rig();
        rig.World.Actors.SetVisibleIndex(ItemHandle, -1);
        rig.Menu.Open(ItemHandle, 30, 40);
        rig.Parts.Handle(102, ObjectKind.Name, 0);
        rig.World.Actors.SetVisibleIndex(102, 3);
        rig.Capabilities = 4;
        rig.Menu.Open(102, 30, 40);

        Assert.Equal(["look 2 100", "look 2 102"], rig.Log);
    }

    [Fact]
    public void AnItemThatCanOnlyBeTakenIsPickedUpAtOnceAndTheCursorTakesTheModeOfCarrying()
    {
        var rig = new Rig();

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.Equal(["look 2 100", "pickup 100"], rig.Log);
        Assert.Equal(0x1771, rig.World.Engine.Input.CursorResource);
        Assert.Null(rig.World.ActionWindow.Window);
    }

    [Fact]
    public void WithAnItemHeldTheItemIsPutDownOnTheObjectAtItsStoredPosition()
    {
        var rig = new Rig();
        rig.Hold();
        BinaryPrimitives.WriteUInt16LittleEndian(rig.World.Actors.RecordBytes(ItemHandle)[5..], 0x1234);

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.Equal(["look 2 100", $"dispatch {0x1234} {0x1234} 100"], rig.Log);
        Assert.Equal(0x1771, rig.World.Engine.Input.CursorResource);
    }

    [Theory]
    [InlineData(0x56A)]
    [InlineData(0x568)]
    [InlineData(0x56D)]
    [InlineData(0x577)]
    public void AMoneyItemIsTakenWithoutAskingEvenWhenTheMenuOffersMore(int id)
    {
        var rig = new Rig(templateClass: 0x20);
        rig.Parts.Describe(ItemIndex, id, Template, 0);
        PartsWorld.Word(rig.Parts.Items, ItemIndex * 21 + 6, 2);                 // a stack: the menu's flag 8

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.Equal(["look 2 100", "pickup 100"], rig.Log);
    }

    [Theory]
    [InlineData(0x567)]
    [InlineData(0x56E)]
    [InlineData(0x578)]
    public void AnItemJustOutsideTheMoneyIdsAsksFirst(int id)
    {
        var rig = new Rig(templateClass: 0x20);
        rig.Parts.Describe(ItemIndex, id, Template, 0);
        PartsWorld.Word(rig.Parts.Items, ItemIndex * 21 + 6, 2);

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.DoesNotContain("pickup 100", rig.Log);
        Assert.Contains("open 3C8C 30,40", rig.Log);
    }

    [Fact]
    public void AMoneyItemWithACapabilityIsNotTakenAtOnce()
    {
        var rig = new Rig(templateClass: 0x20);
        rig.Parts.Describe(ItemIndex, 0x56A, Template, 0);
        PartsWorld.Word(rig.Parts.Items, ItemIndex * 21 + 6, 2);
        rig.Capabilities = 4;

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.DoesNotContain("pickup 100", rig.Log);
        Assert.Contains("open 3C8C 30,40", rig.Log);
    }

    [Fact]
    public void TalkingAloneCentresTheViewAndTalksAtOnce()
    {
        var rig = new Rig(templateClass: 0x20);
        rig.Capabilities = 4;

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.Equal(["look 2 100", "center 100 1", "talk 2 100"], rig.Log);
    }

    [Fact]
    public void UsingAloneUsesTheObjectAtOnce()
    {
        var rig = new Rig(templateClass: 0x20, templateFlags: 1);

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.Equal(["look 2 100", "use 2 100"], rig.Log);
    }

    [Fact]
    public void AContainerAloneIsOpenedAtOnce()
    {
        var rig = new Rig(templateClass: 0x20, templateFlags: 8);

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.Equal(["look 2 100", "container 100"], rig.Log);
    }

    // ---- the window

    [Fact]
    public void AnItemWithSeveralThingsToDoOpensTheItemMenu()
    {
        var rig = new Rig();
        rig.Capabilities = 4;

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.Equal(["look 2 100", "mode 5", "mode 6", "open 3C8C 30,40", "panel 3"], rig.Log.Where(e => !e.StartsWith("cursor", StringComparison.Ordinal)).ToList());
        Assert.Equal(2, rig.World.SceneMode);
        Assert.Same(rig.Canvas, rig.World.ActionWindow.Window);
        Assert.Equal(ItemHandle, rig.World.ActionWindow.Target);
        Assert.Contains("cursor 1771 1", rig.Log);
        Assert.False(rig.World.SpellWindow.GroupPictureArmed);
    }

    [Fact]
    public void TheItemMenuEnablesTheButtonsTheFlagsOfferAndGivesTheBodyTheCallbackHandle()
    {
        var rig = new Rig();
        rig.Capabilities = 4;

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.Equal(["3BC7=0", "3BC5=0", "3BC6=1"], rig.States);
        Assert.Equal(0x5F2B7u, rig.Window!.Controls.Find(GuiControlTag.Apfm, ActionMenu.BodyControl)!.UserData);
        Assert.NotNull(rig.Window.BeforeControlsCallback);
        Assert.Same(rig.Window, rig.Menu.GuiWindow);
    }

    [Theory]
    [InlineData(0x00, true)]
    [InlineData(0x10, false)]
    [InlineData(0x20, false)]
    public void TheDescriptionButtonStaysOnlyForATemplateWithNeitherClassFlag(int templateClass, bool enabled)
    {
        var rig = new Rig(templateClass: templateClass);
        rig.Capabilities = 4;
        if (templateClass == 0x20)
        {
            rig.Parts.Describe(ItemIndex, 120, Template, 0);
            PartsWorld.Word(rig.Parts.Items, ItemIndex * 21 + 6, 2);
        }

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.Equal(enabled, !rig.States.Contains("3BC8=1"));
    }

    [Fact]
    public void ACreatureOpensTheCreatureMenuWithItsLookAndOnlyTheTalkButton()
    {
        var rig = new Rig();
        rig.Capabilities = 4;

        rig.Menu.Open(CreatureHandle, 50, 60);

        Assert.Contains("mode 4", rig.Log);
        Assert.Contains("open BCC 50,60", rig.Log);
        Assert.Contains("creature 101", rig.Log);
        Assert.Equal(["3BCC=1", "3BCA=0", "3BCB=1", "3BC8=1"], rig.States);
        Assert.Equal(CreatureHandle, rig.World.ActionWindow.Target);
    }

    [Fact]
    public void ADoorFlagAloneBecomesTheCreatureFlag()
    {
        var rig = new Rig(templateClass: 0x20);
        rig.Parts.Describe(ItemIndex, 120, Template, 0);
        PartsWorld.Word(rig.Parts.Items, ItemIndex * 21 + 18, 5);                 // a named item: the menu's flag 0x80

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.Equal(["3BC7=1", "3BC5=1", "3BC6=1"], rig.States.Take(3));
    }

    [Fact]
    public void AnOpenMenuIsNotMadeAgain()
    {
        var rig = new Rig();
        rig.Capabilities = 4;
        rig.Menu.Open(ItemHandle, 30, 40);
        rig.Log.Clear();

        rig.Menu.Open(ItemHandle, 70, 80);

        Assert.DoesNotContain(rig.Log, e => e.StartsWith("open", StringComparison.Ordinal));
        Assert.Contains("cursor 1771 1", rig.Log);
    }

    [Fact]
    public void AnObjectWhoseIndexIsNoItemSetsTheTargetAndMakesNoWindow()
    {
        var rig = new Rig();
        rig.Parts.Handle(103, ObjectKind.Combatant, 0x270F);
        rig.World.Actors.SetVisibleIndex(103, 2);
        rig.Capabilities = 5;

        rig.Menu.Open(103, 30, 40);

        Assert.DoesNotContain(rig.Log, e => e.StartsWith("open", StringComparison.Ordinal));
        Assert.Equal(103, rig.World.ActionWindow.Target);
        Assert.Contains("cursor 1771 1", rig.Log);
    }

    [Fact]
    public void AWindowThatCannotBeMadeEndsTheCall()
    {
        var rig = new Rig();
        rig.Capabilities = 4;
        rig.WindowCanBeMade = false;

        rig.Menu.Open(ItemHandle, 30, 40);

        Assert.Null(rig.World.ActionWindow.Window);
        Assert.DoesNotContain("cursor 1771 1", rig.Log);
    }

    // ---- the callback

    private static Rig Opened(int templateClass = 0, int templateFlags = 0, int handle = ItemHandle)
    {
        var rig = new Rig(templateClass, templateFlags) { Capabilities = 4 };
        rig.Menu.Open(handle, 10, 20);
        rig.Log.Clear();
        rig.States.Clear();
        return rig;
    }

    [Fact]
    public void ACloseRequestTakesTheMenuAwayAndAnswersMinusOne()
    {
        var rig = Opened();
        var closed = 0;
        rig.World.ActionWindow.Closed = _ => closed++;
        rig.World.SuspendScene();

        var answer = rig.Menu.Message(GuiMessage.CloseRequest());

        Assert.Equal(-1, answer);
        Assert.Equal(1, closed);
        Assert.Null(rig.World.ActionWindow.Window);
        Assert.Equal(ActionWindow.NoTarget, rig.World.ActionWindow.Target);
        Assert.Equal(1, rig.World.SceneMode);
    }

    [Fact]
    public void AnythingButTheBodyOrAControlDoesNothing()
    {
        var rig = Opened();

        Assert.Equal(0, rig.Menu.Message(GuiMessage.KeyPressed(0x1E61)));
        Assert.Equal(0, rig.Menu.Message(GuiMessage.Of(GuiEvent.Five, 0x3BC5, GuiPointerAction.Enter)));
        Assert.Equal(0, rig.Click(0x3BC9));
        Assert.Equal(0, rig.Click(0x3BCE));
        Assert.Equal(0, rig.Click(0x3BC4));

        Assert.Empty(rig.Log);
        Assert.NotNull(rig.World.ActionWindow.Window);
    }

    [Fact]
    public void EnteringTheBodyGivesTheItemMenuItsCaption()
    {
        var rig = Opened();

        rig.Body(GuiPointerAction.Enter);

        Assert.Equal("ITEM", rig.Label(0x3BC8));
    }

    [Fact]
    public void EnteringTheBodyGivesTheCreatureMenuItsCaption()
    {
        var rig = Opened(handle: CreatureHandle);

        rig.Body(GuiPointerAction.Enter);

        Assert.Equal("CREAT", rig.Label(0x3BCD));
    }

    [Theory]
    [InlineData(GuiPointerAction.Release)]
    [InlineData(GuiPointerAction.RightRelease)]
    public void APressBeforeTheMenuIsArmedDoesNothing(int action)
    {
        var rig = Opened();

        rig.Body(action);

        Assert.NotNull(rig.World.ActionWindow.Window);
    }

    [Theory]
    [InlineData(GuiPointerAction.Release)]
    [InlineData(GuiPointerAction.RightRelease)]
    [InlineData(GuiPointerAction.Press)]
    [InlineData(GuiPointerAction.RightPress)]
    public void AnArmedPressOrAnArmingActionTakesTheMenuAway(int action)
    {
        var rig = Opened();
        rig.World.SpellWindow.GroupPictureArmed = true;
        rig.World.SuspendScene();

        rig.Body(action);

        Assert.Null(rig.World.ActionWindow.Window);
        Assert.Equal(1, rig.World.SceneMode);
    }

    [Fact]
    public void TheArmingActionsArmAndGoOnToClose()
    {
        var rig = Opened();

        rig.Body(GuiPointerAction.Press);

        Assert.True(rig.World.SpellWindow.GroupPictureArmed);
        Assert.Null(rig.World.ActionWindow.Window);
    }

    // the pointer in screen coordinates for a place in the window (the window is at 10, 20)
    private static (int X, int Y) At(int x, int y) => (10 + x, 20 + y);

    [Theory]
    [InlineData(0xD, 0, "TAKE")]
    [InlineData(0x1B, 0, "TAKE")]
    [InlineData(0x1C, -1, "")]
    [InlineData(0x21, 1, "TALK")]
    [InlineData(0x35, 2, "USE")]
    [InlineData(0x44, -1, "")]
    [InlineData(0xC, -1, "")]
    public void TheItemMenusButtonsGiveTheCaptionTheirText(int x, int button, string text)
    {
        var rig = Opened();
        var (px, py) = At(x, 0x3E);

        rig.Body(GuiPointerAction.Leave, px, py);

        Assert.Equal(button < 0 ? "" : text, rig.Label(0x3BC8));
        Assert.Equal(button < 0 ? [] : ["mode 6"], rig.Log);
    }

    [Fact]
    public void TheItemMenusThirdButtonOfAContainerSaysOpen()
    {
        var rig = Opened(templateFlags: 8);
        var (px, py) = At(0x35, 0x3E);

        rig.Body(GuiPointerAction.Leave, px, py);

        Assert.Equal("OPEN", rig.Label(0x3BC8));
    }

    [Theory]
    [InlineData(0x3D)]
    [InlineData(0x4D)]
    public void ARowOutsideTheButtonsGivesNoCaption(int y)
    {
        var rig = Opened();
        var (px, py) = At(0x10, y);

        rig.Body(GuiPointerAction.Leave, px, py);

        Assert.Equal("", rig.Label(0x3BC8));
    }

    [Fact]
    public void APointerOutsideTheBodyControlGivesNoCaption()
    {
        var rig = Opened();

        rig.Body(GuiPointerAction.Leave, 10 + 200, 20 + 0x3E);

        Assert.Equal("", rig.Label(0x3BC8));
        Assert.Empty(rig.Log);
    }

    [Theory]
    [InlineData(3, "TAKE")]
    [InlineData(0x17, "TALK")]
    [InlineData(0x2B, "USE")]
    public void TheCreatureMenusButtonsGiveTheCaptionTheirText(int x, string text)
    {
        var rig = Opened(handle: CreatureHandle);
        var (px, py) = At(x, 0x3B);

        rig.Body(GuiPointerAction.Leave, px, py);

        Assert.Equal(text, rig.Label(0x3BCD));
        Assert.Equal(["mode 4"], rig.Log);
    }

    [Theory]
    [InlineData(0x3BC5)]
    [InlineData(0x3BCA)]
    public void TheTalkButtonsClosesTheMenuCentresTheViewAndTalks(int control)
    {
        var rig = Opened(handle: control == 0x3BC5 ? ItemHandle : CreatureHandle);

        rig.Click(control);

        Assert.Equal([$"center {(control == 0x3BC5 ? ItemHandle : CreatureHandle)} 1", $"talk 2 {(control == 0x3BC5 ? ItemHandle : CreatureHandle)}"], rig.Log);
        Assert.Null(rig.World.ActionWindow.Window);
    }

    [Fact]
    public void TheUseButtonUsesTheObjectAndOpensAContainer()
    {
        var rig = Opened(templateFlags: 9);

        rig.Click(0x3BC6);

        Assert.Equal(["use 2 100", "container 100"], rig.Log);
        Assert.Null(rig.World.ActionWindow.Window);
    }

    [Fact]
    public void TheUseButtonOfAnObjectThatIsNoContainerOnlyUsesIt()
    {
        var rig = Opened(templateFlags: 1);

        rig.Click(0x3BC6);

        Assert.Equal(["use 2 100"], rig.Log);
    }

    [Fact]
    public void TheCreaturesUseButtonUsesTheCreature()
    {
        var rig = Opened(handle: CreatureHandle);

        rig.Click(0x3BCB);

        Assert.Equal(["use 2 101"], rig.Log);
    }

    [Fact]
    public void TheTakeButtonPicksTheObjectUpAndTheCursorShowsTheHeldItem()
    {
        var rig = Opened();

        rig.Click(0x3BC7);

        Assert.Equal(["pickup 100", "cursor 0 0"], rig.Log);
        Assert.Contains($"putdown 2 {PartsWorld.Held}", rig.Parts.Host.Log);
        Assert.Equal(0x1771, rig.World.Engine.Input.CursorResource);
    }

    [Fact]
    public void TheTakeButtonWithAnItemHeldPutsItDownAtTheCachedPosition()
    {
        var rig = Opened();
        rig.Hold();
        BinaryPrimitives.WriteUInt16LittleEndian(rig.World.Actors.RecordBytes(ItemHandle)[9..], 0x111);
        BinaryPrimitives.WriteUInt16LittleEndian(rig.World.Actors.RecordBytes(ItemHandle)[11..], 0x222);

        rig.Click(0x3BCC);

        Assert.Equal([$"dispatch {0x111} {0x222} 100", "cursor 0 0"], rig.Log);
    }

    [Fact]
    public void TheDescriptionButtonTurnsThePanelIntoTheListOfWhoCanUseTheItemAndBack()
    {
        var rig = Opened();
        PartsWorld.Word(rig.Parts.Templates, Template * 20 + 16, 0b0101);
        rig.Parts.Characters[18] = 0b0001;                                           // member 0
        rig.Parts.Characters[71 + 18] = 0b0010;                                      // member 1 cannot
        rig.Parts.Characters[142 + 18] = 0b0100;                                     // member 2
        rig.Parts.Name(0, "Anna");
        rig.Parts.Name(2, "Cai");

        rig.Click(0x3BC8);

        Assert.Equal(0, rig.World.ItemUse.DetailsToggle);
        Assert.Equal(["text 13,11 129/150 'USE BY:'", "text 13,19 129/150 'Anna'", "text 13,27 129/150 'Cai'"], rig.Canvas.Log.Where(e => e.StartsWith("text", StringComparison.Ordinal)).ToList());

        rig.Canvas.Log.Clear();
        rig.Click(0x3BC8);

        Assert.Equal(1, rig.World.ItemUse.DetailsToggle);
        Assert.Equal(["panel 3"], rig.Log.Where(e => e.StartsWith("panel", StringComparison.Ordinal)).Skip(0).TakeLast(1).ToList());
        Assert.DoesNotContain(rig.Canvas.Log, e => e.StartsWith("text", StringComparison.Ordinal));
    }

    [Fact]
    public void WithNoOneAbleToUseTheItemTheListSaysSo()
    {
        var rig = Opened();
        PartsWorld.Word(rig.Parts.Templates, Template * 20 + 16, 0b1000);

        rig.Click(0x3BC8);

        Assert.Equal(["text 13,11 129/150 'USE BY:'", "text 13,19 129/150 'NO ONE'"], rig.Canvas.Log.Where(e => e.StartsWith("text", StringComparison.Ordinal)).ToList());
    }
}
