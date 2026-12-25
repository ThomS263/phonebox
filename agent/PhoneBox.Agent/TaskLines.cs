using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// One task of an issue's task list, as the phone gets it: its text without Markdown, and whether it is ticked.
/// <paramref name="Id"/> names its line when the phone ticks it; it says nothing of the line itself.
/// </summary>
public sealed record TaskLine(string Id, string Text, bool Done);

/// <summary>
/// A task found in an issue's text. <paramref name="Line"/>: its line as written, with an empty box whether it is ticked
/// or not. <paramref name="Column"/> and <paramref name="Mark"/>: where the character in the box is, in that line and in the whole text.
/// </summary>
internal sealed record FoundTask(string Text, bool Done, string Line, int Column, int Mark);

/// <summary>
/// The task lines (<c>- [ ]</c>, <c>- [x]</c>, also with <c>*</c>, <c>+</c> or a number) of an issue's Markdown, without
/// those inside code blocks and HTML comments, where GitHub shows no checkbox either.
/// </summary>
internal static partial class TaskLines
{
    /// <summary>The longest line looked at: a task's text is cut to <see cref="TrelloMonitor.MaxName"/> characters anyway.</summary>
    private const int MaxLine = 2000;

    public static List<FoundTask> Parse(string? body)
    {
        var tasks = new List<FoundTask>();
        var next = 0;                 // where the next line starts in the text
        var items = new Stack<int>(); // the columns where the text of the list items we are in starts
        var fence = "";               // the marks that opened the code block we are in; empty outside one
        string? until = null;         // inside an HTML comment or <pre>: what ends it
        foreach (var raw in (body ?? "").Split('\n'))
        {
            var start = next;
            next += raw.Length + 1;
            var (indent, whole, at) = Unindent(raw, 0); // what ends a block is looked for in the whole line
            var line = whole.Length > MaxLine ? whole[..MaxLine] : whole;
            if (line.Length == 0) continue;
            var column = items.TryPeek(out var top) ? top : 0;
            // a line left of the list item that holds a block ends the item, and the block with it
            if ((fence.Length > 0 || until != null) && indent >= column)
            {
                if (until != null && whole.Contains(until, StringComparison.OrdinalIgnoreCase)) until = null;
                if (fence.Length > 0 && indent < column + 4 && line.Length >= fence.Length && line.All(ch => ch == fence[0])) fence = "";
                continue;
            }
            (fence, until) = ("", null);
            // four columns past the text around it is an indented code block (or the rest of a paragraph): never a task
            if (indent >= column + 4) continue;
            while (items.TryPeek(out top) && indent < top) items.Pop();
            // what follows a list mark is read like a line of its own: "- ```" opens a block, "- - [ ] a" is a nested task
            while (line.Length > 0)
            {
                if (FencePattern().Match(line) is { Success: true } open) { fence = open.Groups[1].Value; break; }
                if (line.StartsWith("<!--", StringComparison.Ordinal))
                {
                    if (!whole.Contains("-->", StringComparison.Ordinal)) until = "-->";
                    break;
                }
                if (PrePattern().IsMatch(line))
                {
                    if (!whole.Contains("</pre>", StringComparison.OrdinalIgnoreCase)) until = "</pre>";
                    break;
                }
                if (ItemPattern().Match(line) is not { Success: true } item) break;
                var after = indent + item.Length;
                (indent, line, var skipped) = Unindent(line[item.Length..], after);
                at += item.Length + skipped; // where this text starts in the line
                // nothing after the mark, or five columns and more (the item holds an indented code block): its text
                // starts one column after the mark
                var code = line.Length == 0 || indent - after > 4;
                items.Push(code ? after + 1 : indent);
                if (code) break;
                if (TaskPattern().Match(line) is not { Success: true } task) continue;
                if (PlainText(task.Groups[2].Value) is { } text)
                    tasks.Add(new(text, task.Groups[1].Value != " ", Untick(raw.TrimEnd('\r'), at + 1), at + 1, start + at + 1));
                break;
            }
        }
        return tasks;
    }

    private static string Untick(string line, int column) => line[..column] + ' ' + line[(column + 1)..];

    /// <summary>How many lines of the text are the task's own, ticked or not, also ones that are no task (in a code block).</summary>
    public static int Count(string body, FoundTask task) => body.Split('\n').Select(l => l.TrimEnd('\r')).Count(l =>
        l.Length == task.Line.Length && l[task.Column] is ' ' or 'x' or 'X' && Untick(l, task.Column) == task.Line);

    /// <summary>The text with this one box ticked or emptied; every other character stays as it is.</summary>
    public static string SetDone(string body, FoundTask task, bool done) => body[..task.Mark] + (done ? 'x' : ' ') + body[(task.Mark + 1)..];

    /// <summary>Skips the white space before a text that starts at <paramref name="column"/> (a tab goes to the next multiple of 4).</summary>
    private static (int Column, string Text, int Skipped) Unindent(string raw, int column)
    {
        var i = 0;
        for (; i < raw.Length && raw[i] is ' ' or '\t'; i++) column += raw[i] == '\t' ? 4 - column % 4 : 1;
        return (column, raw[i..].TrimEnd(), i);
    }

    /// <summary>A task's text without Markdown marks, HTML tags and link addresses, on one line and cut; null when nothing is left.</summary>
    internal static string? PlainText(string markdown)
    {
        // code spans and escaped characters are kept as they are written: set aside while the marks go
        var kept = new List<string>();
        string Keep(string text) { kept.Add(text); return $"\uE000{kept.Count - 1}\uE001"; }
        var s = markdown.Replace("\uE000", "").Replace("\uE001", "");
        s = CodeSpan().Replace(s, m => Keep(m.Groups[2].Value.Trim()));
        s = Escaped().Replace(s, m => Keep(m.Groups[1].Value));
        s = Comment().Replace(s, "");
        for (var i = 0; i < 2; i++) s = Link().Replace(s, "$1"); // twice: a picture can be a link's text
        s = AutoLink().Replace(s, "$1");
        s = Tag().Replace(s, "");
        s = Stars().Replace(s, "");
        s = Underscores().Replace(s, "$1");
        s = WebUtility.HtmlDecode(s);
        s = Kept().Replace(s, m => int.TryParse(m.Groups[1].Value, out var i) && i < kept.Count ? kept[i] : "");
        return TrelloMonitor.Clean(s);
    }

    [GeneratedRegex(@"^(`{3,}(?=[^`]*$)|~{3,})")] private static partial Regex FencePattern();
    [GeneratedRegex(@"^<pre(?:[\s>]|$)", RegexOptions.IgnoreCase)] private static partial Regex PrePattern();
    [GeneratedRegex(@"^(?:[-*+]|[0-9]{1,9}[.)])(?=[ \t]|$)")] private static partial Regex ItemPattern();
    [GeneratedRegex(@"^\[([ xX])\][ \t]+(.+)$")] private static partial Regex TaskPattern();
    [GeneratedRegex(@"(?<!`)(`{1,8})(?!`)(.+?)(?<!`)\1(?!`)")] private static partial Regex CodeSpan();
    [GeneratedRegex(@"\\([!-/:-@\[-`{-~])")] private static partial Regex Escaped();
    [GeneratedRegex(@"<!--.*?(?:-->|$)")] private static partial Regex Comment();
    // the address ends at the parenthesis that closes the first one, whatever pairs it holds
    [GeneratedRegex(@"!?\[([^\[\]]*)\](?:\((?>[^()]+|(?<o>\()|(?<-o>\)))*(?(o)(?!))\)|\[[^\[\]]*\])")] private static partial Regex Link();
    [GeneratedRegex(@"<((?:https?://|mailto:)[^<>\s]+)>")] private static partial Regex AutoLink();
    [GeneratedRegex(@"</?[A-Za-z][^<>]*>")] private static partial Regex Tag();
    // a mark that touches text on one side: "2 * 3" and "a ~ b" stay
    [GeneratedRegex(@"(?:\*{1,3}|~~)(?=\S)|(?<=\S)(?:\*{1,3}|~~)")] private static partial Regex Stars();
    [GeneratedRegex(@"(?<![\p{L}\p{N}_])_{1,3}(?=\S)(.+?)(?<=\S)_{1,3}(?![\p{L}\p{N}_])")] private static partial Regex Underscores();
    [GeneratedRegex("\uE000([0-9]+)\uE001")] private static partial Regex Kept();
}
