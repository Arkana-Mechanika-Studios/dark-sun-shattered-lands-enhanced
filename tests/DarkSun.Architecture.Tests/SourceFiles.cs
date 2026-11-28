using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DarkSun.Architecture.Tests;

/// <summary>The C# source of src, parsed once: the rules about names and comments read the syntax, not the compiled code.</summary>
internal static class SourceFiles
{
    /// <summary>The rewrite folder of this checkout, found by walking up from the test program to DarkSun.slnx.</summary>
    public static string RewriteRoot { get; } = FindRewriteRoot();

    private static readonly Lazy<IReadOnlyList<SourceFile>> Parsed = new(Parse);

    /// <summary>Every .cs file of every product project (no bin or obj output).</summary>
    public static IReadOnlyList<SourceFile> All => Parsed.Value;

    private static string FindRewriteRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "DarkSun.slnx");
            if (File.Exists(candidate))
            {
                return Path.Combine(dir.FullName);
            }
        }
        throw new InvalidOperationException("DarkSun.slnx not found above " + AppContext.BaseDirectory);
    }

    private static IReadOnlyList<SourceFile> Parse()
    {
        var src = Path.Combine(RewriteRoot, "src");
        var options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest).WithDocumentationMode(DocumentationMode.Parse);
        var files = new List<SourceFile>();
        foreach (var path in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(src, path).Replace('\\', '/');
            var parts = relative.Split('/');
            if (parts.Contains("obj") || parts.Contains("bin"))
            {
                continue;
            }
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path), options, path);
            files.Add(new SourceFile(parts[0], relative, tree.GetCompilationUnitRoot()));
        }
        return files;
    }

    /// <summary>The name of a type with its enclosing types (Outer.Inner), without the namespace.</summary>
    public static string TypePath(SyntaxNode node)
    {
        var names = node.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().Select(t => t.Identifier.Text).Reverse().ToList();
        if (node is DelegateDeclarationSyntax d)
        {
            names.Add(d.Identifier.Text);
        }
        return string.Join('.', names);
    }
}

/// <summary>One source file: its project folder, its path under src and its syntax tree root.</summary>
internal sealed record SourceFile(string Project, string Path, CompilationUnitSyntax Root);
