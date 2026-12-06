using System.Text;
using System.Text.RegularExpressions;

namespace LogMyDay.App.Tests.Tailwind;

/// <summary>A class name in a source file that no stylesheet styles, or that is built from pieces.</summary>
public sealed record ClassFinding(string File, string Token, ClassProblem Problem)
{
    public override string ToString() => Problem switch
    {
        ClassProblem.NoRule => $"{File}: \"{Token}\" has no CSS rule",
        _ => $"{File}: \"{Token}\" builds a class name from pieces, which Tailwind never sees whole"
    };
}

public enum ClassProblem
{
    /// <summary>No stylesheet the page loads has a rule for the class.</summary>
    NoRule,

    /// <summary>The class name is assembled from text and an expression, such as <c>w-@size</c>.</summary>
    Interpolated
}

/// <summary>
/// Finds the class names that the web and mobile apps use in their .razor and .cs sources, and checks
/// each against the class selectors of the stylesheets the app's page loads. Tailwind emits nothing for
/// a class it can't resolve, so a class without a rule is a class that does nothing.
/// </summary>
public static class ClassScanner
{
    /// <summary>The generated Tailwind stylesheet, as the real build writes it; both apps copy it.</summary>
    public static string TailwindCss => Path.Combine(SourceTree.Src, "ui", "dist", "css", "tailwind.css");

    // A class attribute: class=, Class= or a component's *Class= parameter.
    private static readonly Regex ClassAttribute = new(@"(?<![\w-])\w*[Cc]lass\s*=\s*""", RegexOptions.Compiled);

    // A C# string literal: regular, verbatim or interpolated.
    private static readonly Regex StringLiteral = new(@"(\$?)(@?)""((?:[^""\\\r\n]|\\.)*)""", RegexOptions.Compiled);

    // What a class token may look like: lowercase, no spaces; variants, arbitrary values and modifiers.
    private static readonly Regex TokenShape = new(@"^[a-z0-9!\-\[][a-z0-9:/\-\[\]._%#(),!&>*@='+]*$", RegexOptions.Compiled);

    private static readonly Regex RazorComment = new(@"@\*.*?\*@", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex StyleBlock = new(@"<style[^>]*>(.*?)</style>", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);
    private static readonly Regex InterpolationHole = new(@"\{[^{}]*\}", RegexOptions.Compiled);

    /// <summary>The classes each app's page can style: its stylesheets, the scoped .razor.css files
    /// and the &lt;style&gt; blocks of its components. Shared LogMyDay.UI components count in both.</summary>
    public static IReadOnlyDictionary<string, HashSet<string>> KnownClasses()
    {
        var tailwind = CssClasses.Parse(File.ReadAllText(TailwindCss));

        return new Dictionary<string, HashSet<string>>
        {
            ["LogMyDay.App"] = AppClasses("LogMyDay.App", Path.Combine("Components", "App.razor"), tailwind),
            ["LogMyDay.App.Mobile"] = AppClasses("LogMyDay.App.Mobile", Path.Combine("wwwroot", "index.html"), tailwind)
        };
    }

    /// <summary>The classes the generated Tailwind stylesheet holds, and their utilities' roots
    /// ("bg", "text", "ring"), which tell a class list in a string literal from other text.</summary>
    public static TailwindVocabulary Vocabulary()
    {
        var classes = CssClasses.Parse(File.ReadAllText(TailwindCss));
        var roots = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in classes)
        {
            var root = RootOf(name);
            if (root.Length > 0 && char.IsAsciiLetterLower(root[0]))
            {
                roots.Add(root);
            }
        }

        return new TailwindVocabulary(classes, roots);
    }

    /// <summary>Every class token that no stylesheet of the app styles. A shared LogMyDay.UI
    /// component's class needs a rule in at least one app.</summary>
    public static List<ClassFinding> FindClassesWithoutRules()
    {
        var known = KnownClasses();
        var findings = new List<ClassFinding>();

        foreach (var (project, file, uses) in AllUses(Vocabulary()))
        {
            foreach (var use in uses.Where(u => u.Problem == ClassProblem.NoRule))
            {
                var styled = project == "LogMyDay.UI"
                    ? known.Values.Any(set => set.Contains(use.Token))
                    : known[project].Contains(use.Token);

                if (!styled)
                {
                    findings.Add(new ClassFinding(file, use.Token, ClassProblem.NoRule));
                }
            }
        }

        return findings.Distinct().ToList();
    }

    /// <summary>Every class name built from pieces. In a class attribute it needs no stylesheet;
    /// in a string literal elsewhere it counts only when the literal reads as a class list.</summary>
    public static List<ClassFinding> FindInterpolatedClasses(TailwindVocabulary? vocabulary = null)
    {
        return AllUses(vocabulary)
            .SelectMany(f => f.Uses)
            .Where(u => u.Problem == ClassProblem.Interpolated)
            .Distinct()
            .ToList();
    }

    /// <summary>Every class attribute in the apps' .razor files that uses one of <paramref name="names"/>,
    /// as "file: class".</summary>
    public static List<string> FindUsesOf(IReadOnlySet<string> names)
    {
        return AllUses(null)
            .SelectMany(f => f.Uses)
            .Where(u => u.Problem == ClassProblem.NoRule && names.Contains(u.Token))
            .Select(u => $"{u.File}: \"{u.Token}\"")
            .Distinct()
            .ToList();
    }

    private static IEnumerable<(string Project, string File, List<ClassFinding> Uses)> AllUses(TailwindVocabulary? vocabulary)
    {
        foreach (var project in new[] { "LogMyDay.App", "LogMyDay.App.Mobile", "LogMyDay.UI" })
        {
            foreach (var path in SourceTree.Files(project, "*.razor"))
            {
                var file = SourceTree.Relative(path);

                yield return (project, file, ScanRazor(File.ReadAllText(path), file, vocabulary));
            }

            if (vocabulary == null)
            {
                continue;
            }

            foreach (var path in SourceTree.Files(project, "*.cs"))
            {
                var file = SourceTree.Relative(path);
                var uses = new List<ClassFinding>();
                ScanLiterals(File.ReadAllText(path), file, vocabulary, uses);

                yield return (project, file, uses);
            }
        }
    }

    /// <summary>
    /// The classes a .razor file uses: every word of its class attributes, the strings their
    /// expressions return, and, given the Tailwind <paramref name="vocabulary"/>, the class lists in
    /// its C# blocks. Each is reported as <see cref="ClassProblem.NoRule"/> for the caller to check
    /// against the stylesheets, or as <see cref="ClassProblem.Interpolated"/>.
    /// </summary>
    public static List<ClassFinding> ScanRazor(string razor, string file, TailwindVocabulary? vocabulary)
    {
        var text = RazorComment.Replace(razor, m => Blank(m.Value));
        text = StyleBlock.Replace(text, m => Blank(m.Value));
        var uses = new List<ClassFinding>();

        text = ScanClassAttributes(text, file, uses);

        if (vocabulary != null)
        {
            foreach (var code in CodeBlocks(text))
            {
                ScanLiterals(code, file, vocabulary, uses);
            }
        }

        return uses;
    }

    // ── Class attributes ──

    /// <summary>Collects the classes of every class attribute and returns the text with those
    /// attribute values blanked, so the literal scan doesn't read them again.</summary>
    private static string ScanClassAttributes(string text, string file, List<ClassFinding> uses)
    {
        var blanked = new StringBuilder(text);

        foreach (Match match in ClassAttribute.Matches(text))
        {
            var start = match.Index + match.Length;
            var segments = ParseAttributeValue(text, start, out var end);

            for (var i = 0; i < segments.Count; i++)
            {
                var segment = segments[i];
                var gluedBefore = i > 0 && IsGlued(segments[i - 1], segment);
                var gluedAfter = i < segments.Count - 1 && IsGlued(segment, segments[i + 1]);

                if (!segment.IsExpression)
                {
                    // Text glued to an expression ("bi-@icon", "@size-4") is half a class name,
                    // reported with the expression.
                    var tokens = Tokens(segment.Text).ToList();
                    if (gluedBefore && tokens.Count > 0)
                    {
                        tokens.RemoveAt(0);
                    }

                    if (gluedAfter && tokens.Count > 0)
                    {
                        tokens.RemoveAt(tokens.Count - 1);
                    }

                    uses.AddRange(tokens.Select(t => new ClassFinding(file, t, ClassProblem.NoRule)));

                    continue;
                }

                if (gluedBefore || gluedAfter)
                {
                    var before = gluedBefore ? LastToken(segments[i - 1].Text) : "";
                    var after = gluedAfter ? FirstToken(segments[i + 1].Text) : "";
                    uses.Add(new ClassFinding(file, $"{before}@{segment.Text}{after}", ClassProblem.Interpolated));

                    continue;
                }

                foreach (var (literal, interpolated) in ResultLiterals(segment.Text))
                {
                    AddLiteralTokens(literal, interpolated, file, uses, requireClassList: null);
                }
            }

            for (var i = start; i < end; i++)
            {
                if (blanked[i] != '\n')
                {
                    blanked[i] = ' ';
                }
            }
        }

        return blanked.ToString();
    }

    private sealed record Segment(string Text, bool IsExpression);

    /// <summary>Splits an attribute value into literal text and Razor expressions (@(…), @name,
    /// @name.Member(…)), ending at the closing quote.</summary>
    private static List<Segment> ParseAttributeValue(string text, int start, out int end)
    {
        var segments = new List<Segment>();
        var literal = new StringBuilder();
        var i = start;

        while (i < text.Length && text[i] != '"')
        {
            if (text[i] == '@' && i + 1 < text.Length && text[i + 1] == '@')
            {
                literal.Append('@');
                i += 2;

                continue;
            }

            if (text[i] == '@' && i + 1 < text.Length && (text[i + 1] == '(' || char.IsLetter(text[i + 1]) || text[i + 1] == '_'))
            {
                segments.Add(new Segment(literal.ToString(), false));
                literal.Clear();
                var exprStart = i + 1;
                i = text[i + 1] == '(' ? SkipBalanced(text, i + 1) : SkipImplicitExpression(text, i + 1);
                segments.Add(new Segment(text[exprStart..i], true));

                continue;
            }

            literal.Append(text[i]);
            i++;
        }

        segments.Add(new Segment(literal.ToString(), false));
        end = i;

        return segments;
    }

    // @name, @name.Member, @Method(args), @list[0]
    private static int SkipImplicitExpression(string text, int i)
    {
        while (i < text.Length)
        {
            if (char.IsLetterOrDigit(text[i]) || text[i] == '_')
            {
                i++;
            }
            else if (text[i] == '.' && i + 1 < text.Length && (char.IsLetter(text[i + 1]) || text[i + 1] == '_'))
            {
                i++;
            }
            else if (text[i] == '(' || text[i] == '[')
            {
                i = SkipBalanced(text, i);
            }
            else
            {
                break;
            }
        }

        return i;
    }

    /// <summary>Skips a bracketed C# span from its opening ( [ or {, minding string literals.</summary>
    private static int SkipBalanced(string text, int i)
    {
        var depth = 0;

        while (i < text.Length)
        {
            var c = text[i];

            if (c == '"')
            {
                i = SkipString(text, i);

                continue;
            }

            if (c == '\'' && i + 2 < text.Length)
            {
                var close = text.IndexOf('\'', i + 1 + (text[i + 1] == '\\' ? 2 : 1));
                i = close < 0 ? i + 1 : close + 1;

                continue;
            }

            if (c is '(' or '[' or '{')
            {
                depth++;
            }
            else if (c is ')' or ']' or '}')
            {
                depth--;
                if (depth == 0)
                {
                    return i + 1;
                }
            }

            i++;
        }

        return i;
    }

    private static int SkipString(string text, int i)
    {
        var verbatim = i > 0 && text[i - 1] == '@';
        i++;

        while (i < text.Length)
        {
            if (!verbatim && text[i] == '\\')
            {
                i += 2;

                continue;
            }

            if (text[i] == '"')
            {
                if (verbatim && i + 1 < text.Length && text[i + 1] == '"')
                {
                    i += 2;

                    continue;
                }

                return i + 1;
            }

            if (text[i] == '\n' && !verbatim)
            {
                return i;
            }

            i++;
        }

        return i;
    }

    /// <summary>The string literals an expression can evaluate to, leaving out call arguments and
    /// comparison operands ("/activities" in IsActive("/activities") is not a class).</summary>
    private static IEnumerable<(string Literal, bool Interpolated)> ResultLiterals(string expression)
    {
        foreach (Match m in StringLiteral.Matches(expression))
        {
            var before = expression[..m.Index].TrimEnd();

            if (before.EndsWith("==", StringComparison.Ordinal) || before.EndsWith("!=", StringComparison.Ordinal)
                || before.EndsWith(',') || Regex.IsMatch(before, @"[\w>\]]\s*\($"))
            {
                continue;
            }

            yield return (m.Groups[3].Value, m.Groups[1].Value == "$");
        }
    }

    // ── String literals in code ──

    /// <summary>The C# blocks of a .razor file: @code, @functions and @{ … }.</summary>
    private static IEnumerable<string> CodeBlocks(string text)
    {
        foreach (Match m in Regex.Matches(text, @"@(?:code|functions)\s*\{|@\{"))
        {
            var open = m.Index + m.Length - 1;
            var close = SkipBalanced(text, open);

            yield return text[open..close];
        }
    }

    private static void ScanLiterals(string code, string file, TailwindVocabulary vocabulary, List<ClassFinding> uses)
    {
        foreach (Match m in StringLiteral.Matches(code))
        {
            AddLiteralTokens(m.Groups[3].Value, m.Groups[1].Value == "$", file, uses, vocabulary);
        }
    }

    /// <summary>
    /// Adds a literal's class tokens. With a <paramref name="requireClassList"/> vocabulary, the
    /// literal counts only if every word could be a class and one of them is a Tailwind class with
    /// a dash ("min-w-20"), a variant of a Tailwind utility ("focus-visible:ring-2") or a Tailwind
    /// utility glued to a {hole} ("w-{n}"), so that keys, codes and messages ("no-store") are left
    /// out. In an interpolated string a word touching a {hole} is half a class name.
    /// </summary>
    private static void AddLiteralTokens(string literal, bool interpolated, string file, List<ClassFinding> uses, TailwindVocabulary? requireClassList)
    {
        var words = new List<(string Word, bool Glued)>();

        foreach (var raw in literal.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (interpolated && raw.Contains('{'))
            {
                var rest = InterpolationHole.Replace(raw.Replace("{{", "").Replace("}}", ""), "");
                if (rest.Length > 0)
                {
                    words.Add((raw, true));
                }

                continue;
            }

            words.Add((raw, false));
        }

        if (words.Count == 0)
        {
            return;
        }

        if (requireClassList != null)
        {
            var whole = words.Where(w => !w.Glued).Select(w => w.Word).ToList();
            var shapes = words.All(w => TokenShape.IsMatch(w.Glued ? InterpolationHole.Replace(w.Word, "x") : w.Word));
            var tailwindLike = words.Any(w => w.Glued
                ? InterpolationHole.Replace(w.Word, "").Contains('-') && requireClassList.Roots.Contains(RootOf(InterpolationHole.Replace(w.Word, "")))
                : (w.Word.Contains('-') && requireClassList.Classes.Contains(w.Word))
                    || (HasVariant(w.Word) && requireClassList.Roots.Contains(RootOf(w.Word))));

            if (!shapes || !tailwindLike)
            {
                return;
            }
        }

        foreach (var (word, glued) in words)
        {
            uses.Add(new ClassFinding(file, word, glued ? ClassProblem.Interpolated : ClassProblem.NoRule));
        }
    }

    // ── Helpers ──

    private static bool HasVariant(string token) => VariantEnd(token) >= 0;

    // The colon that ends the variants ("dark:hover:"), outside arbitrary values ("[&:hover]").
    private static int VariantEnd(string token)
    {
        var depth = 0;
        var cut = -1;

        for (var i = 0; i < token.Length; i++)
        {
            switch (token[i])
            {
                case '[': depth++; break;
                case ']': depth--; break;
                case ':' when depth == 0: cut = i; break;
            }
        }

        return cut;
    }

    /// <summary>"dark:hover:bg-sky-500/20" → "bg"; "-mt-2" → "mt"; "!p-0" → "p".</summary>
    public static string RootOf(string token)
    {
        var utility = token[(VariantEnd(token) + 1)..].TrimStart('!', '-');
        var stop = utility.IndexOfAny(['-', '/', '[']);

        return stop < 0 ? utility : utility[..stop];
    }

    // An expression and the text next to it with no space between make one class name.
    private static bool IsGlued(Segment left, Segment right)
    {
        if (left.IsExpression == right.IsExpression)
        {
            return false;
        }

        return left.IsExpression
            ? right.Text.Length > 0 && !char.IsWhiteSpace(right.Text[0])
            : left.Text.Length > 0 && !char.IsWhiteSpace(left.Text[^1]);
    }

    private static IEnumerable<string> Tokens(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static string LastToken(string text) => Tokens(text).LastOrDefault() ?? "";

    private static string FirstToken(string text) => Tokens(text).FirstOrDefault() ?? "";

    private static string Blank(string value) => new(value.Select(c => c == '\n' ? '\n' : ' ').ToArray());

    private static HashSet<string> AppClasses(string project, string hostPage, HashSet<string> tailwind)
    {
        var classes = new HashSet<string>(tailwind, StringComparer.Ordinal);
        var projectDir = Path.Combine(SourceTree.Src, project);
        var wwwroot = Path.Combine(projectDir, "wwwroot");

        // The stylesheets the host page links; Tailwind's comes from the fresh build output instead
        // of the copy in wwwroot, and the scoped-CSS bundle from the .razor.css files themselves.
        foreach (var href in CssClasses.StylesheetLinks(File.ReadAllText(Path.Combine(projectDir, hostPage))))
        {
            if (href.EndsWith("css/tailwind.css", StringComparison.Ordinal) || href.EndsWith(".styles.css", StringComparison.Ordinal))
            {
                continue;
            }

            var path = Path.Combine(wwwroot, href.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(path))
            {
                classes.UnionWith(CssClasses.Parse(File.ReadAllText(path)));
            }
        }

        foreach (var dir in new[] { project, "LogMyDay.UI" })
        {
            foreach (var path in SourceTree.Files(dir, "*.razor.css"))
            {
                classes.UnionWith(CssClasses.Parse(File.ReadAllText(path)));
            }

            foreach (var path in SourceTree.Files(dir, "*.razor"))
            {
                foreach (Match block in StyleBlock.Matches(File.ReadAllText(path)))
                {
                    classes.UnionWith(CssClasses.Parse(block.Groups[1].Value));
                }
            }
        }

        return classes;
    }
}

/// <summary>The generated Tailwind stylesheet's classes and their utilities' roots.</summary>
public sealed record TailwindVocabulary(HashSet<string> Classes, HashSet<string> Roots);

/// <summary>Class selectors in a stylesheet, unescaped as Tailwind writes them
/// (<c>.dark\:bg-sky-500\/20</c> → <c>dark:bg-sky-500/20</c>).</summary>
public static class CssClasses
{
    private static readonly Regex Comment = new(@"/\*.*?\*/", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex Selector = new(@"\.((?:\\[0-9a-fA-F]{1,6}\s?|\\.|[A-Za-z0-9_\-\u00A0-\uFFFF])+)", RegexOptions.Compiled);
    private static readonly Regex HexEscape = new(@"\\([0-9a-fA-F]{1,6})\s?", RegexOptions.Compiled);
    private static readonly Regex CharEscape = new(@"\\(.)", RegexOptions.Compiled);
    private static readonly Regex Link = new(@"<link\b[^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Href = new(@"href=""(?:@Assets\[\\?"")?([^""\\\]]+)", RegexOptions.Compiled);

    public static HashSet<string> Parse(string css)
    {
        var classes = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match m in Selector.Matches(Comment.Replace(css, " ")))
        {
            var name = HexEscape.Replace(m.Groups[1].Value, h => char.ConvertFromUtf32(Convert.ToInt32(h.Groups[1].Value, 16)));
            classes.Add(CharEscape.Replace(name, c => c.Groups[1].Value));
        }

        return classes;
    }

    /// <summary>The local stylesheets a host page links, as paths under wwwroot.</summary>
    public static IEnumerable<string> StylesheetLinks(string page)
    {
        foreach (Match link in Link.Matches(page))
        {
            if (!link.Value.Contains("stylesheet", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var href = Href.Match(link.Value);
            if (href.Success && !href.Groups[1].Value.Contains("://", StringComparison.Ordinal))
            {
                yield return href.Groups[1].Value;
            }
        }
    }
}

/// <summary>The repository's src folder, found from the test assembly.</summary>
public static class SourceTree
{
    public static string Src { get; } = FindSrc();

    public static IEnumerable<string> Files(string project, string pattern)
    {
        var dir = Path.Combine(Src, project);

        return Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories).Where(f => !IsBuildOutput(f)).OrderBy(f => f, StringComparer.Ordinal)
            : [];
    }

    public static string Relative(string path) => Path.GetRelativePath(Src, path).Replace('\\', '/');

    private static bool IsBuildOutput(string path)
    {
        var parts = Path.GetRelativePath(Src, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        return parts.Contains("obj") || parts.Contains("bin") || parts.Contains("node_modules");
    }

    private static string FindSrc()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);

        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LogMyDay.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("LogMyDay.sln was not found above the test assembly.");
    }
}
