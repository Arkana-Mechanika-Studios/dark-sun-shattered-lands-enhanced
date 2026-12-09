using DarkSun.Core.Scripting;

namespace DarkSun.Core.Tests;

public sealed class ScriptMachineTests
{
    internal sealed class Library(params byte[][] chunks) : IScriptLibrary
    {
        public List<int> Loads { get; } = [];

        public byte[]? Load(int chunk, int type)
        {
            Loads.Add(chunk);
            return type == ScriptMachine.Gpl && chunk >= 1 && chunk <= chunks.Length ? chunks[chunk - 1] : null;
        }
    }

    internal sealed class Names : IScriptNames
    {
        public Dictionary<int, int> Slots { get; } = [];
        public int Read(int slot) => Slots.GetValueOrDefault(slot);
        public void Write(int slot, int value) => Slots[slot] = value;
    }

    private static ScriptMachine Run(params byte[][] chunks) => Run(new Library(chunks), null);

    internal sealed class Objects : IScriptObjects
    {
        public List<(int Obj, byte[] Fields, int Value)> Writes { get; } = [];
        public int Find(int id) => 100 - id;
        public int Read(int obj, ReadOnlySpan<byte> fields) => obj * 1000 + fields.Length * 100 + fields[^1];
        public void Write(int obj, ReadOnlySpan<byte> fields, int value) => Writes.Add((obj, fields.ToArray(), value));
        public byte[] NameString(int obj) => [(byte)'N', (byte)('0' + obj)];
        public byte FieldType(int field) => (byte)(field >= 90 ? 0x90 : 0x10 + field % 8);
        public List<DarkSun.Core.Objects.ObjectSearchQuery> Searches { get; } = [];
        public int Search(DarkSun.Core.Objects.ObjectSearchQuery query)
        {
            Searches.Add(query);
            return 4242;
        }
        /// <summary>The handles the external id 7 names: 12 and 13.</summary>
        public byte[] InlineText(int address) => System.Text.Encoding.ASCII.GetBytes($"T{address}");
        public int NextWithExternalId(int start, int id) => id == -7 ? ((ushort)start <= 12 ? 12 : (ushort)start <= 13 ? 13 : 9999) : 9999;
    }

    internal sealed class TextWindow : IScriptText
    {
        public List<string> Lines { get; } = [""];
        public void Print(ReadOnlySpan<byte> text, int mode) => Lines[^1] += $"[{mode}]" + System.Text.Encoding.ASCII.GetString(text);
        public void PrintValue(int value, int mode) => Lines[^1] += $"[{mode}]{value}";
        public void NewLine() => Lines.Add("");
        public void Continue() => Lines[^1] += "[continue]";
        public int YesNo() => 0x101;
        public void ShowPicture(int picture) => Lines[^1] += $"[picture {picture}]";
        public void ClearPicture() => Lines[^1] += "[clear]";
        public Queue<int> Choices { get; } = [];
        public void MenuLine(int line, ReadOnlySpan<byte> text) => Lines[^1] += $"[{line}:{System.Text.Encoding.ASCII.GetString(text)}]";
        public int MenuChoice() => Choices.Dequeue();
    }

    internal sealed class World : IScriptWorld
    {
        public bool Fixed { get; set; }
        public List<string> Calls { get; } = [];
        public List<byte> Traced { get; } = [];
        public void TraceOpcode(byte opcode) => Traced.Add(opcode);
        public int Request(int kind, int target, int a, int b)
        {
            Calls.Add($"request {kind} {target} {a} {b}");
            return 0x12345;
        }
        public int GetRange(int source, int selector) => 999;
        public void RegisterTrigger(TriggerList list, TriggerRegistration trigger) => Calls.Add($"trigger {list} {trigger}");
        public void BindEventTile(int selector) => Calls.Add($"getxy {selector}");
        public int NextPartyMember(int previous) => previous == 9999 ? 0 : previous < 3 ? previous + 1 : 9999;

        public void ClearVisibility(int selector) => Calls.Add($"clearlos {selector}");
        public void WriteOrderScript(OrderScriptPacket packet, OrderScriptMode mode, int extra, byte flags) =>
            Calls.Add($"orderscript {mode} {packet} {extra} {flags}");
        public int Clone(int template, int count, int tileX, int tileY, int placementClass, int search)
        {
            Calls.Add($"clone {template} {count} {tileX} {tileY} {placementClass} {search}");
            return count;
        }
        public void PassTime(int amount) => Calls.Add($"time {amount}");
        public void Shop(int selector) => Calls.Add($"shop {selector}");
        public void IssueOrder(int selector, int kind, int first, int second) => Calls.Add($"order {selector} {kind} {first} {second}");
        public int ReadOrderKind(int slot) => slot == 3 ? 15 : 0;
        public int? Teleport(int selector, int region, int tileX, int tileY, int search)
        {
            Calls.Add($"tport {selector} {region} {tileX} {tileY} {search}");
            return selector == 0 ? null : 1;
        }
        public int TeleportParty(int region, int tileX, int tileY)
        {
            Calls.Add($"tport party {region} {tileX} {tileY}");
            return 1;
        }
        public void Sound(int sound) => Calls.Add($"sound {sound}");
        public void Music(int music) => Calls.Add($"music {music}");
        public void Fight() => Calls.Add("fight");
        public int LineOfSight(int source, int selector, int radius)
        {
            Calls.Add($"los {source} {selector} {radius}");
            return 1;
        }
        public int RecordedStatus(int id)
        {
            Calls.Add($"status {id}");
            return -3;
        }
        public void AwardExperience(int actor, int amount) => Calls.Add($"award {actor} {amount}");
        public int Give(int count, int item, int receiver, int giver)
        {
            Calls.Add($"give {count} {item} {receiver} {giver}");
            return -2;
        }
        public int NextThing(int container, int previous)
        {
            Calls.Add($"thing {container} {previous}");
            return previous == 9999 ? 530 : 9999;
        }
    }

    internal static ScriptMachine Run(Library library, Action<ScriptMachine>? setUp, Objects? objects = null, TextWindow? text = null,
        World? world = null)
    {
        var machine = new ScriptMachine(library,
            new ScriptHost(new Names(), objects ?? new Objects(), text ?? new TextWindow(), world ?? new World(), () => 0x4000));
        setUp?.Invoke(machine);
        machine.Run(1, 0, ScriptMachine.Gpl);
        return machine;
    }

    private static short Word(ScriptMachine m, int i) => m.Variables.GlobalWords[i];

    [Fact]
    public void LoadVariableStoresTheValueAndTheChunkEndStops()
    {
        var m = Run([0x16, 0x00, 0x07, 0x87, 5,           // LoadCell 7 -> word 5
                     0x16, 0x00, 0x01, 0x8D, 9]);         // LoadCell 1 -> flag 9
        Assert.Equal(7, Word(m, 5));
        Assert.Equal(0b10, m.Variables.GlobalFlags[1]);
        Assert.Equal(1, m.Accumulator);
        Assert.False(m.Stopped);                          // Run clears the stop it ended on
        Assert.Equal(1, m.InScript);
    }

    [Theory]
    [InlineData(0, 0, 2)]
    [InlineData(1, 1, 0)]
    public void IfRunsOnePartAndElseTheOther(byte condition, short thenWord, short elseWord)
    {
        var m = Run([0x18, 0x00, condition,               //  0: SetAccumulator condition
                     0x3E, 0x00, 11,                      //  3: If (else at 11)
                     0x16, 0x00, 0x01, 0x87, 1,           //  6:   word 1 = 1
                     0x3F, 0x00, 19,                      // 11: Else (end at 19)
                     0x16, 0x00, 0x02, 0x87, 2,           // 14:   word 2 = 2
                     0x67]);                              // 19: EndIf
        Assert.Equal((thenWord, elseWord), (Word(m, 1), Word(m, 2)));
    }

    // orig: vm_dispatch (the unpublished byte-exact C reconstruction) calls the trace hook vm_trace_hook with every opcode up to 0x80 before its handler
    [Fact]
    public void EveryDispatchedOpcodeGoesToTheTraceHookFirst()
    {
        var world = new World();
        Run(new Library([0x16, 0x00, 0x07, 0x87, 5,           // LoadCell 7 -> word 5
                         0x31]), null, world: world);           // ExitScript
        Assert.Equal([0x16, 0x31], world.Traced);
    }

    [Fact]
    public void WhileLoopsUntilTheAccumulatorIsZero()
    {
        var m = Run([0x18, 0x87, 1, 0xDA, 0x00, 3,        //  0: SetAccumulator word 1 < 3
                     0x63, 0x00, 15,                      //  6: While (end at 15)
                     0x06, 0x87, 1,                       //  9:   word 1 += 1
                     0x64, 0x00, 0x00]);                  // 12: EndWhile (back to 0)
        Assert.Equal(3, Word(m, 1));
    }

    [Fact]
    public void CompareRunsTheMatchingCaseOnly()
    {
        var m = Run([0x17, 0x00, 2,                       //  0: Compare 2
                     0x27, 0x00, 1, 0x00, 16,             //  3: CompareIf 1 (next at 16)
                     0x16, 0x00, 10, 0x87, 1,             //  8:   word 1 = 10
                     0x29, 0x00, 29,                      // 13: CompareOr (end at 29)
                     0x27, 0x00, 2, 0x00, 29,             // 16: CompareIf 2 (next at 29)
                     0x16, 0x00, 20, 0x87, 1,             // 21:   word 1 = 20
                     0x29, 0x00, 29,                      // 26: CompareOr (end at 29)
                     0x61]);                              // 29: EndCompare
        Assert.Equal(20, Word(m, 1));
    }

    [Fact]
    public void SubroutinesReturnLocallyAndAcrossChunks()
    {
        var library = new Library(
            [0x13, 0x00, 9,                               //  0: CallLocal 9
             0x14, 0x00, 0x00, 0x00, 2,                   //  3: CallGlobal entry 0 of chunk 2
             0x31,                                        //  8: ExitScript
             0x16, 0x00, 1, 0x87, 1,                      //  9: word 1 = 1
             0x15],                                       // 14: ReturnLocal
            [0x16, 0x00, 2, 0x87, 2,                      //  0: word 2 = 2
             0x19]);                                      //  5: ReturnGlobal
        var m = Run(library, null);
        Assert.Equal((1, 2), (Word(m, 1), Word(m, 2)));
        Assert.Equal([1, 2, 1], library.Loads);          // the caller's chunk is reloaded on return
    }

    [Fact]
    public void LocalsAreClearedWhenAnotherChunkLoads()
    {
        var m = Run([0x16, 0x00, 5, 0x82, 0,              // local word 0 = 5
                     0x14, 0x00, 0x00, 0x00, 2,           // CallGlobal chunk 2
                     0x16, 0x82, 0, 0x87, 4],             // word 4 = local word 0 (after the return)
                    [0x16, 0x82, 0, 0x87, 3,              // word 3 = local word 0
                     0x19]);
        Assert.Equal((0, 0), (Word(m, 3), Word(m, 4)));
        Assert.True(m.Memory.LocalsChanged);
    }

    [Fact]
    public void ArithmeticWritesThroughTheCellAtTheHandlersWidth()
    {
        var m = Run(new Library([0x05, 0x87, 1,           // IncrementByte word 1: its low byte only
                                 0x7C, 0x87, 2, 0x00, 3,  // MultiplyWord word 2 *= 3
                                 0x01, 0x8A, 0, 0x00, 2,  // DivideLong long 0 /= 2
                                 0x7F, 0x80, 0x00, 1]),   // SubtractLong on a literal: the accumulator
            m =>
            {
                m.Variables.GlobalWords[1] = 0x01FF;
                m.Variables.GlobalWords[2] = -1;          // read zero-extended: 65535 * 3
                m.Variables.GlobalLongs[0] = -7;
            });
        Assert.Equal(0x0100, Word(m, 1));
        Assert.Equal(unchecked((short)(65535 * 3)), Word(m, 2));
        Assert.Equal(-3, m.Variables.GlobalLongs[0]);
        Assert.Equal(-1, m.Accumulator);
    }

    [Fact]
    public void TestsAndRandomNumbersSetTheAccumulator()
    {
        Assert.Equal(1, Run([0x20, 0x00, 0b0111, 0x00, 0b0101]).Accumulator);   // TestBits: all bits set
        Assert.Equal(0, Run([0x20, 0x00, 0b0011, 0x00, 0b0101]).Accumulator);
        Assert.Equal(5, Run([0x52, 0x00, 9]).Accumulator);                       // Rand 9 with rand() = 16384
        Assert.Equal(-6, Run([0x1E, 0x00, 6]).Accumulator);                      // NegateNameId
        Assert.Equal(1, Run([0x0E]).Accumulator);                                // NotAccumulator
    }

    [Fact]
    public void ZeroAndUnimplementedOpcodesEndTheScript()
    {
        var zero = Run([0x00, 0x16, 0x00, 1, 0x87, 1]);
        Assert.Equal((-1, (short)0), (zero.InScript, Word(zero, 1)));
        Assert.Equal(-1, Run([0x26]).InScript);
        Assert.Equal(-1, Run([0x81]).InScript);                                  // above the table
    }

    [Fact]
    public void BrokenScriptsAreFatalOrUnsupported()
    {
        Assert.Throws<ScriptFatalException>(() => Run([0x13, 0x00, 0x00]));     // CallLocal to itself: the ring overflows
        Assert.Throws<ScriptFatalException>(() => Run([0x67]));                  // EndIf without If
        Assert.Throws<ScriptFatalException>(() => Run([0x14, 0x00, 0x00, 0x00, 9])); // a chunk that does not exist
        Assert.Throws<ScriptFatalException>(() => Run([0x79, 0x87, 1, 0x00, 0]));  // divide by zero
        Assert.Throws<ScriptUnsupportedException>(() => Run([0x2D, 0x00, 1, 0x00, 5]));  // Damage: the world has no objects to hurt
    }

    // orig: sub_163D5 (EndIf) calls sub_74EE7 when its depth goes below 0: with the fatal handler connected the machine is told and stopped, nothing is thrown
    [Fact]
    public void AnEndIfWithoutIfGoesToTheFatalHandlerWhenOneIsConnected()
    {
        var told = 0;
        var m = Run(new Library([0x67, 0x16, 0x00, 0x07, 0x87, 5]), machine => machine.Fatal = stop =>
        {
            told++;
            stop();
        });
        Assert.Equal(1, told);
        Assert.Equal(0, Word(m, 5));                                             // stopped: the load after it never ran
    }

    /// <summary>Packs text as the scripts store it: 7-bit characters, most significant bit first.</summary>
    internal static byte[] Pack(string text)
    {
        var bits = text.SelectMany(c => Enumerable.Range(0, 7).Select(b => ((c >> (6 - b)) & 1) != 0)).ToList();
        while (bits.Count % 8 != 0)
        {
            bits.Add(false);
        }
        return [.. bits.Chunk(8).Select(b => (byte)b.Aggregate(0, (v, bit) => (v << 1) | (bit ? 1 : 0)))];
    }

    private static string Text(ScriptMachine m) =>
        System.Text.Encoding.ASCII.GetString(m.Memory.StringBuffer.AsSpan(0, Array.IndexOf(m.Memory.StringBuffer, (byte)0)));

    [Fact]
    public void PackedStringsUnpackIntoTheStringBuffer()
    {
        var m = Run([0x23, 0x05, .. Pack("Hello,\tworld\u0003")]);       // TraceSource reads a string
        Assert.Equal("Hello, world", Text(m));                               // the tab becomes a space
        Assert.True(m.Traced);
    }

    [Fact]
    public void ATextThatRunsTo299CharactersSkipsAFollowingZero()
    {
        var m = Run([0x23, 0x05, .. Pack(new string('a', 299)), 0x00, 0x16, 0x00, 1, 0x87, 1]);
        Assert.Equal(new string('a', 299), Text(m));
        Assert.Equal((1, (short)1), (m.InScript, Word(m, 1)));               // the Zero opcode was skipped once
    }

    // orig: exe 0xD07D: the text at 377E:0000 (the executable's, OriginalMessage.NameStringPrefix), then the name of the object in slot 0x25
    [Fact]
    public void NameStringsAreTheSharedTextThenTheNameOfTheObjectInSlot0x25()
    {
        var m = Run(new Library([0x23, 0x01]), m => m.Names.Write(0x25, 7));
        Assert.Equal(DarkSun.Core.Text.OriginalText.Get(DarkSun.Core.Text.OriginalMessage.NameStringPrefix) + "N7", Text(m));
    }

    [Fact]
    public void ComplexOperandsReadAndWriteObjectFields()
    {
        var objects = new Objects();
        var m = Run(new Library([0x18, 0xB1, 0x80, 0x26, 2, 10, 11,       // SetAccumulator (object in slot 0x26).10.11
                                 0x16, 0x00, 7, 0xB1, 0x00, 5, 1, 4,       // LoadCell 7 -> (object id -5).4
                                 0x16, 0x00, 8, 0xB1, 0x80, 0x27, 1, 4]),  //              8 -> (object 2: reserved).4
            m =>
            {
                m.Names.Write(0x26, 12);
                m.Names.Write(0x27, 2);
            }, objects);
        Assert.Equal(8, m.Accumulator);                                      // the last value loaded
        Assert.Equal((105, 4, 7), (objects.Writes.Single().Obj, objects.Writes.Single().Fields.Single(), objects.Writes.Single().Value));
        Assert.Equal(12 * 1000 + 200 + 11, Run(new Library([0x18, 0xB1, 0x80, 0x26, 2, 10, 11]), m => m.Names.Write(0x26, 12)).Accumulator);
        Assert.Equal(0, Run([0x18, 0xB1, 0x80, 0x20]).Accumulator);         // slot 0x20 holds no object: nothing read
    }

    [Fact]
    public void SearchReadsItsOperandsAndTakesTheObjectSystemsAnswer()
    {
        var objects = new Objects();
        // the party, fields 77 to 80, then field 72 (type 0x10: a value follows) tested for equality with 9
        var m = Run(new Library([0x33, 0x7F, 0xFE, 77, 80, 72, 4, 0x00, 0x09]), null, objects);
        var query = objects.Searches.Single();
        Assert.Equal(4242, m.Accumulator);
        Assert.Equal((0x7FFE, (byte)77, (byte)80, 0, (byte)4, 9), (query.Object, query.Start, query.End, query.PathMode, query.Test, query.Comparison));
        Assert.Equal<ushort>([72], query.Path);
    }

    [Fact]
    public void SearchSegmentsAreJoinedBy53AndOnlyTheFirstValueIsTheComparison()
    {
        var objects = new Objects();
        // field 10 (type 0x12) = 7, then field 11 (type 0x13) greater than 8
        Run(new Library([0x33, 0x00, 0x05, 0, 0, 10, 4, 0x00, 0x07, 0x53, 11, 5, 0x00, 0x08]), null, objects);
        var query = objects.Searches.Single();
        Assert.Equal((5, -1, (byte)5, 7), (query.Object, query.PathMode, query.Test, query.Comparison));
        Assert.Equal<ushort>([10, 11, 8], query.Path);
    }

    [Fact]
    public void SearchReadsNoValueForOtherTestsOrTypes()
    {
        var objects = new Objects();
        // test 2 (a sum) takes no value; field 15 has type 0x17, which takes none either, so the earlier 7 is reused
        Run(new Library([0x33, 0x00, 0x05, 0, 0, 10, 2, 0x53, 10, 4, 0x00, 0x07, 0x53, 15, 4, 0x33, 0x00, 0x06, 0, 0, 10, 2]), null, objects);
        Assert.Equal(2, objects.Searches.Count);
        Assert.Equal<ushort>([10, 10, 7, 15, 7], objects.Searches[0].Path);
        Assert.Equal((-2, (byte)4), (objects.Searches[0].PathMode, objects.Searches[0].Test));
        Assert.Equal((6, 0, (byte)2), (objects.Searches[1].Object, objects.Searches[1].PathMode, objects.Searches[1].Test));
    }

    [Fact]
    public void PrintOpcodesWriteTextsNumbersAndLines()
    {
        var text = new TextWindow();
        Run(new Library([0x4F, 0x00, 1, 0x92, 0x05, .. Pack("Hi\u0003"),   // PrintText 1, "Hi"
                         0x50, 0x00, 0, 0x87, 4,                           // PrintValue 0, word 4
                         0x51,                                             // NewLine
                         0x4F, 0x00, 2, 0x86, 1]),                         // PrintText 2, global string 1
            m =>
            {
                m.Variables.GlobalWords[4] = -12;
                "Tyr"u8.CopyTo(m.Variables.GlobalStrings.AsSpan(ScriptVariables.StringSize));
            }, text: text);
        Assert.Equal(["[1]Hi[0]-12", "[2]Tyr"], text.Lines);
    }

    [Fact]
    public void ServiceOpcodesCallTheTextWindowAndTheWorld()
    {
        var (text, world) = (new TextWindow(), new World());
        var m = Run(new Library([0x54, 0x00, 7, 0x2B, 0x2A,                 // ShowPicture 7, Continue, ClearPicture
                                 0x5D, 0x00, 3, 0x5F, 0x00, 4,             // Sound 3, Music 4
                                 0x30, 0x00, 60, 0x62, 0x00, 5,            // PassTime 60, Wait 5
                                 0x47,                                     // LockDoorFlag
                                 0x38, 0x16, 0x80, 0x87, 1,                // AskYesNo, word 1 = accumulator
                                 0x22, 0x00, 1, 0x8F, 0xFE, 0x00, 3, 0x00, 4, // Request 1, -2, 3, 4
                                 0x35, 0x51]),                             // Fight (stops: NewLine never runs)
            null, text: text, world: world);
        Assert.Equal(["[picture 7][continue][clear]"], text.Lines);
        Assert.Equal(["sound 3", "music 4", "time 60", "order 5 17 0 0", "request 1 -2 3 4", "fight"], world.Calls);
        Assert.Equal(1, m.Variables.GlobalWords[1]);                         // the answer's low byte
        Assert.Equal(0x2345, m.Accumulator);                                 // the request's low word
        Assert.True(m.LockDoor);
    }

    [Fact]
    public void TheShopOpcodePassesItsOperandToTheWorld()
    {
        var world = new World();
        Run(new Library([0x24, 0x00, 9,                                        // Shop 9
                         0x24, 0x8F, 0xFE, 0x00]),                              // Shop -2 (a negative operand is an external id)
            null, world: world);
        Assert.Equal(["shop 9", "shop -2"], world.Calls);
    }

    [Fact]
    public void AnInlineFieldBecomesTheResultCellStringOperandsRead()
    {
        var text = new TextWindow();
        var m = Run(new Library([0x4F, 0x00, 1, 0xB1, 0x80, 0x26, 1, 90,           // PrintText 1, (slot 0x26).field 90 (inline text)
                                 0x4F, 0x00, 2, 0xB1, 0x80, 0x26, 1, 5]),           // field 5 is a plain number: nothing to read as text
            m => m.Names.Write(0x26, 12), text: text);
        Assert.Equal(["[1]T12190[2]"], text.Lines);                                   // the address 12 * 1000 + 100 + 90; the second prints the old cell
    }

    [Fact]
    public void GlobalCallsThatNeverEndOverflowTheSixteenContexts()
    {
        // two stubs calling each other, as GPL 14:1581 and 14:1587 do in the installed scripts
        var m = Assert.Throws<ScriptFatalException>(() => Run(new Library([0x14, 0x00, 0, 0x00, 2, ScriptCode.ExitScript],
                                                                          [0x14, 0x00, 0, 0x00, 1, ScriptCode.ExitScript]), null));
        Assert.Contains("16 contexts", m.Message);
    }

    [Fact]
    public void GlobalCallsMayNestFifteenDeep()
    {
        // each chunk calls the next; the fifteenth returns: 15 contexts are allowed, a sixteenth is not
        byte[][] chain = [.. Enumerable.Range(1, 15).Select(n => n < 15 ? new byte[] { 0x14, 0x00, 0, 0x00, (byte)(n + 1), 0x19 }
            : [0x16, 0x00, 7, 0x87, 1, 0x19])];
        Assert.Equal(7, Word(Run(chain), 1));
    }

    [Fact]
    public void GetlosAndGetstatusAskTheWorldAndKeepItsAnswer()
    {
        var world = new World();
        var m = Run(new Library([0x10, 0x00, 7, 0x8F, 0xFE, 0x00, 0x1FF - 0x100,     // LineOfSight 7, -2, 255: the byte 1
                                 0x16, 0x80, 0x87, 1,                              // word 1 = accumulator
                                 0x0F, 0x8F, 0xFE,                                 // StoryStatus -2: the signed answer
                                 0x16, 0x80, 0x87, 2]), null, world: world);
        Assert.Equal(["los 7 -2 255", "status -2"], world.Calls);
        Assert.Equal(1, m.Variables.GlobalWords[1]);
        Assert.Equal(-3, m.Variables.GlobalWords[2]);
    }

    [Fact]
    public void GiveAndSetthingPassTheirOperandsAndKeepTheAnswers()
    {
        var world = new World();
        var m = Run(new Library([0x39, 0x00, 4, 0x00, 7, 0x00, 9, 0x00, 8,          // Give 4, 7, 9, 8: the word -2
                                 0x16, 0x80, 0x87, 1,                              // word 1 = accumulator
                                 0x49, 0x00, 6, 0x27, 0x0F,                        // NextHeldItem 6, 9999: found
                                 0x16, 0x80, 0x87, 2,
                                 0x49, 0x00, 6, 0x00, 1,                           // NextHeldItem 6, 1: none
                                 0x16, 0x80, 0x87, 3]), null, world: world);
        Assert.Equal(["give 4 7 9 8", "thing 6 9999", "thing 6 1"], world.Calls);
        Assert.Equal((-2, 1, 0), (Word(m, 1), Word(m, 2), Word(m, 3)));
    }

    [Fact]
    public void MenusOfferEnabledItemsAndCallTheChosenOne()
    {
        var text = new TextWindow();
        text.Choices.Enqueue(0x100);                                         // low byte 0: no item, asked again
        text.Choices.Enqueue(3);                                             // past the two enabled items: again
        text.Choices.Enqueue(2);
        byte[] menu = [0x48, 0x92, 0x05, .. Pack("Go?\u0003"),                // Menu, title
                       0x92, 0x05, .. Pack("A\u0003"), 0x00, 200, 0x00, 1,         //   "A" -> 200, enabled
                       0x92, 0x05, .. Pack("B\u0003"), 0x00, 210, 0x00, 0,         //   "B" -> 210, disabled
                       0x92, 0x05, .. Pack("C\u0003"), 0x00, 220, 0x00, 1,         //   "C" -> 220, enabled
                       0x4A];                                               // end of the menu
        var chunk = menu.Concat(Enumerable.Repeat(ScriptCode.ExitScript, 230 - menu.Length)).ToArray();   // ExitScript after the menu
        foreach (var (at, value) in new[] { (200, 1), (210, 2), (220, 3) })
        {
            byte[] item = [0x16, 0x00, (byte)value, 0x87, 1, 0x15];          // word 1 = value; ReturnLocal
            item.CopyTo(chunk, at);
        }
        var m = Run(new Library(chunk), null, text: text);
        Assert.Equal(["[0:Go?][1:A][2:C]"], text.Lines);
        Assert.Equal(3, m.Variables.GlobalWords[1]);                         // the second enabled item ran, then returned
    }

    [Fact]
    public void StringCopyCopiesTextBetweenCells()
    {
        var m = Run([0x0A, 0x86, 2, 0x92, 0x05, .. Pack("Dune\u0003")]);     // CopyText global string 2 <- "Dune"
        Assert.Equal("Dune"u8.ToArray(), m.Variables.GlobalStrings.AsSpan(2 * ScriptVariables.StringSize, 5).ToArray()[..4]);
        Assert.Equal(0, m.Variables.GlobalStrings[2 * ScriptVariables.StringSize + 4]);
    }

    [Fact]
    public void SetotherAndGetpartySetTheirNameSlots()
    {
        var m = Run([0x41, 0x8F, 0xFB,                                   // SetOtherObject -5: looked up (handle 105)
                     0x16, 0x80, 0x87, 1,                               // word 1 = accumulator
                     0x41, 0x00, 7,                                     // SetOtherObject 7: a handle as is
                     0x34, 0x00, 0x02]);                                // NextPartyMember after 2: member 3
        Assert.Equal(1, m.Variables.GlobalWords[1]);
        Assert.Equal(7, m.Names.Read(0x2C));
        Assert.Equal((3, 3), (m.Names.Read(0x28), m.Accumulator));
    }
}
