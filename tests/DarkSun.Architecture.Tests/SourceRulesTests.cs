using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DarkSun.Architecture.Tests;

/// <summary>
/// The naming and comment rules of docs/ARCHITECTURE-RULES.md, checked on the source of src. Each rule holds for the code as
/// it is: what still breaks one is a known exception with its reason, so the test is green and blocks every new break. A known
/// exception that no longer breaks the rule fails the test too: take it off the list. The lists only shrink.
/// </summary>
public sealed class SourceRulesTests
{
    /// <summary>
    /// A declared name that only says "the byte, word, field or flag at this hex number" (Byte1A, word_02C, Unknown4, sub_3F2A) tells
    /// the reader nothing. It needs at least one digit; the address of the original goes in the // orig: line, not in a name.
    /// </summary>
    private static readonly Regex Opaque =
        new(@"^(?i:(?:byte|word|dword|field|flag|unknown|data|scratch|counter)_?(?=[0-9a-f]*[0-9])[0-9a-f]+|sub_[0-9a-f]+)$", RegexOptions.CultureInvariant);

    [Fact]
    public void TheOpaqueNamePatternMatchesWhatItShould()
    {
        foreach (var name in new[] { "Byte1A", "word_02C", "Dword0", "Field12", "Flag3", "Unknown4", "Data0F", "Scratch1", "Counter2", "sub_3F2A", "SUB_34DA6" })
        {
            Assert.Matches(Opaque, name);
        }
        foreach (var name in new[] { "Bytes", "ByteCount", "Word", "FieldFace", "Flags", "DataBank", "Counter", "Unknown", "subtract" })
        {
            Assert.DoesNotMatch(Opaque, name);
        }
    }

    /// <summary>No new opaque names: fields, properties, methods and parameters are named for what they are or do.</summary>
    [Fact]
    public void NoNewOpaqueMemberNames()
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in SourceFiles.All)
        {
            foreach (var (key, name) in DeclaredNames(file))
            {
                if (Opaque.IsMatch(name))
                {
                    found.Add(key);
                }
            }
        }
        RuleCheck.Compare(found, KnownOpaqueNames, "new opaque names (name them for what they are; the address goes in the // orig: line)");
    }

    /// <summary>Opaque names left today, each with the reason it stays ("Project:Type.member" or "Project:Type.Method(parameter)").</summary>
    private static readonly Dictionary<string, string> KnownOpaqueNames = new()
    {
        ["DarkSun.Content:CharacterRecord..ctor(Unknown14)"] = "bytes of a saved record whose meaning the original never shows (kept so the record writes back byte for byte)",
        ["DarkSun.Content:ItemRecord.Unknown14"] = "the old name of ItemRecord.Enchantment (byte +20), kept because the persistence recorder under oracle/ reads it",
        ["DarkSun.Content:CombatantRecord..ctor(Unknown0E)"] = "bytes of a saved record whose meaning the original never shows (kept so the record writes back byte for byte)",
        ["DarkSun.Core:FmMidiPort.Send(data1)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Core:FmMidiPort.Send(data2)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Core:IMidiPort.Send(data1)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Core:IMidiPort.Send(data2)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Core:ISoundDevice.SendChannelMessage(data1)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Core:ISoundDevice.SendChannelMessage(data2)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Core:XmidiEvent..ctor(Data1)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Core:XmidiEvent..ctor(Data2)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Host.Sdl:SdlSoundDevice.SendChannelMessage(data1)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Host.Sdl:SdlSoundDevice.SendChannelMessage(data2)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Host.Sdl:SilentMidiPort.Send(data1)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Host.Sdl:SilentMidiPort.Send(data2)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Host.Sdl:WinMidiPort.Send(data1)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Host.Sdl:WinMidiPort.Send(data2)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Presentation:SilentSoundDevice.SendChannelMessage(data1)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Presentation:SilentSoundDevice.SendChannelMessage(data2)"] = "MIDI's own terms: the first and second data byte of a channel message",
        ["DarkSun.Core:GapBuffer.Word10"] = "words of the original's edit-box and gap-buffer records that nothing reads yet; they get a name when a reader appears",
        ["DarkSun.Core:GapBuffer.Word12"] = "words of the original's edit-box and gap-buffer records that nothing reads yet; they get a name when a reader appears",
        ["DarkSun.Core:GuiEbox.Word90"] = "words of the original's edit-box and gap-buffer records that nothing reads yet; they get a name when a reader appears",
        ["DarkSun.Core:GuiEbox.Word92"] = "words of the original's edit-box and gap-buffer records that nothing reads yet; they get a name when a reader appears",
        ["DarkSun.Core:RegionGrid.Flag20"] = "old names of the region-grid cell bits `Occupied`, `Blocked` and `BlocksSight`, kept as aliases for the oracle replay program and the tests",
        ["DarkSun.Core:RegionGrid.Flag40"] = "old names of the region-grid cell bits `Occupied`, `Blocked` and `BlocksSight`, kept as aliases for the oracle replay program and the tests",
        ["DarkSun.Core:RegionGrid.Flag80"] = "old names of the region-grid cell bits `Occupied`, `Blocked` and `BlocksSight`, kept as aliases for the oracle replay program and the tests",
    };

    /// <summary>Every non-private type has a /// summary saying what it is (a partial type on one of its parts).</summary>
    [Fact]
    public void EveryNonPrivateTypeHasASummary()
    {
        // a partial type needs a summary on one of its parts
        var documented = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var file in SourceFiles.All)
        {
            foreach (var node in file.Root.DescendantNodes().Where(IsTypeDeclaration))
            {
                if (!IsPrivate(node))
                {
                    var key = file.Project + ":" + SourceFiles.TypePath(node);
                    documented[key] = documented.GetValueOrDefault(key) || HasSummary(node);
                }
            }
        }
        var found = new SortedSet<string>(documented.Where(d => !d.Value).Select(d => d.Key), StringComparer.Ordinal);
        RuleCheck.Compare(found, KnownMissingSummaries, "types without a /// summary (say in one sentence what the type is)");
    }

    /// <summary>Non-private types without a summary today ("Project:Type"), each with the reason (none).</summary>
    private static readonly Dictionary<string, string> KnownMissingSummaries = new();

    private static bool IsTypeDeclaration(SyntaxNode node) => node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax;

    private static SyntaxTokenList Modifiers(SyntaxNode node) => node switch
    {
        BaseTypeDeclarationSyntax t => t.Modifiers,
        DelegateDeclarationSyntax d => d.Modifiers,
        _ => default,
    };

    /// <summary>A nested type with no access modifier is private; a type inside a private type cannot be seen either.</summary>
    private static bool IsPrivate(SyntaxNode node)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            if (!IsTypeDeclaration(current))
            {
                continue;
            }
            var modifiers = Modifiers(current);
            if (modifiers.Any(SyntaxKind.PrivateKeyword) && !modifiers.Any(SyntaxKind.ProtectedKeyword))
            {
                return true;
            }
            var nested = current.Parent is TypeDeclarationSyntax;
            if (nested && !modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword) || m.IsKind(SyntaxKind.InternalKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword)))
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasSummary(SyntaxNode node)
    {
        foreach (var trivia in node.GetLeadingTrivia())
        {
            if (trivia.GetStructure() is DocumentationCommentTriviaSyntax doc)
            {
                var summaries = doc.Content.OfType<XmlElementSyntax>().Where(e => e.StartTag.Name.ToString() == "summary");
                if (summaries.Any(e => e.Content.ToString().Replace("///", "").Trim().Length > 0)
                    || doc.Content.OfType<XmlEmptyElementSyntax>().Any(e => e.Name.ToString() == "inheritdoc"))
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>Fields, properties, methods and parameters declared in a file, each as (key, name).</summary>
    private static IEnumerable<(string Key, string Name)> DeclaredNames(SourceFile file)
    {
        foreach (var node in file.Root.DescendantNodes())
        {
            var owner = file.Project + ":" + SourceFiles.TypePath(node);
            switch (node)
            {
                case VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: BaseFieldDeclarationSyntax } } v:
                    yield return ($"{owner}.{v.Identifier.Text}", v.Identifier.Text);
                    break;
                case PropertyDeclarationSyntax p:
                    yield return ($"{owner}.{p.Identifier.Text}", p.Identifier.Text);
                    break;
                case MethodDeclarationSyntax m:
                    yield return ($"{owner}.{m.Identifier.Text}", m.Identifier.Text);
                    break;
                case ParameterSyntax { Parent: ParameterListSyntax list } par when par.Identifier.Text.Length > 0:
                    var method = list.Parent switch
                    {
                        MethodDeclarationSyntax md => md.Identifier.Text,
                        ConstructorDeclarationSyntax => ".ctor",
                        LocalFunctionStatementSyntax lf => lf.Identifier.Text,
                        BaseTypeDeclarationSyntax => ".ctor",
                        _ => null,
                    };
                    if (method is not null)
                    {
                        yield return ($"{owner}.{method}({par.Identifier.Text})", par.Identifier.Text);
                    }
                    break;
            }
        }
    }
}

/// <summary>The "known exceptions that may only shrink" comparison shared by the rules.</summary>
internal static class RuleCheck
{
    /// <summary>Fails for a break not on the list and for a listed exception that no longer breaks.</summary>
    public static void Compare(IReadOnlyCollection<string> found, IReadOnlyDictionary<string, string> known, string what)
    {
        Assert.All(known.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
        var added = found.Except(known.Keys).Order(StringComparer.Ordinal).ToList();
        var gone = known.Keys.Except(found).Order(StringComparer.Ordinal).ToList();
        Assert.True(added.Count == 0, $"{what}: {added.Count} new\n" + string.Join("\n", added.Take(400)));
        Assert.True(gone.Count == 0, $"known exceptions that no longer apply (take them off the list): {gone.Count}\n" + string.Join("\n", gone.Take(400)));
    }
}
