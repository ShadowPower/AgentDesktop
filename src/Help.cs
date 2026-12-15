using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

internal static class Help
{
    // Parse documentation examples through the CLI itself. Example arguments
    // use plain words, double-quoted strings, or single-quoted JSON strings.
    private static object Request(string example)
    {
        string file;
        string[] args = Regex.Matches(example, "\"[^\"]*\"|'[^']*'|\\S+").Cast<Match>()
            .Select(m => {
                string v = m.Value;
                if (v.Length >= 2 && ((v[0] == '"' && v[v.Length - 1] == '"') || (v[0] == '\'' && v[v.Length - 1] == '\'')))
                    return v.Substring(1, v.Length - 2);
                return v;
            }).ToArray();
        return Commands.Parse(args, out file);
    }

    private static string Usage(Page page)
    {
        const string guards = " [--session ID] [--pid PID]";
        if (page.Operation == "run") return "AgentDesktop " + page.Usage.Replace(" [--]", guards + " [--]");
        return "AgentDesktop " + page.Usage + (Catalog.Allowed(page.Operation) ? guards : "");
    }

    private static IEnumerable<string> Details(Page page)
    {
        string op = page.Operation;
        yield return page.Body;
        if (page.Parameters.Any(p => p.field == "x") || op == "info" || op == "observe" || op == "screenshot" || op == "computer" || op == "batch")
            yield return Strings.HelpCoordinates;
        if (page.Parameters.Any(p => p.token == "KEY[+KEY...]") || op == "click" || op == "double" || op == "triple" || op == "right" || op == "middle" || op == "computer")
            yield return Strings.HelpKeyNames +
                " Ctrl Shift Alt Win Esc Backspace Enter Tab Space Delete F1..F24 A..Z 0..9 Left Right Up Down Home End PageUp PageDown Plus Minus (Web/X11 aliases: ArrowDown, Page_Down, Control_L, Super, Comma, Period, Slash).";
        if (op == "find" || op == "tree" || op == "observe" || op == "click-id" || op == "double-id" || op == "right-id" || op == "focus-id" || op == "type-id")
            yield return Strings.HelpNodes;
        if (op == "pixel" || op == "find-color" || op == "wait-pixel")
            yield return Strings.HelpColors;
        if (op == "hold" || op == "scan" || op == "move-by" || op == "screenshot")
            yield return Strings.HelpFullscreen;
        if (op == "attach" || op == "serve")
            yield return Strings.HelpJson;
        if (op == "run")
            yield return Strings.HelpRunResult;
        else if (Catalog.Allowed(op))
            yield return Strings.HelpGuards;
    }

    public static void Schema(string[] args, TextWriter output)
    {
        if (args.Length > 2) throw new ArgumentException(Strings.ErrorSyntax);
        IEnumerable<Page> pages = args.Length == 1 ? Catalog.All.Values.AsEnumerable() :
            new[] { Catalog.Lookup(args[1]) };
        Version version = typeof(Help).Assembly.GetName().Version;
        var commands = pages.Select(page => new {
            name = page.Command, title = page.Title, usage = Usage(page), details = Details(page).ToArray(),
            examples = page.Examples.Select(e => "AgentDesktop " + e).ToArray(), returns = page.Returns,
            parameters = page.Parameters.ToArray(),
            requests = Catalog.Allowed(page.Operation) ? page.Examples.Select(Request).ToArray() : null
        }).ToArray();
        output.WriteLine(Link.Encode(new { ok = true, version = version.ToString(3), commands }));
    }

    public static bool Show(string[] args, TextWriter output)
    {
        string topic;
        if (args.Length == 0) topic = "";
        else if (args[0] == "--help" || args[0] == "help" || args[0] == "-h" || args[0] == "/?")
        {
            if (args.Length > 2) throw new ArgumentException(Strings.ErrorSyntax);
            topic = args.Length > 1 ? args[1] : "";
        }
        else if (args.Length == 2 && (args[1] == "--help" || args[1] == "-h")) topic = args[0];
        else if (args.Length == 3 && args[0] == "mcp" && (args[2] == "--help" || args[2] == "-h")) topic = "mcp";
        else return false;
        if (topic.Length == 0)
        {
            output.WriteLine(Strings.HelpIndex + "    AgentDesktop <command> --help    /    AgentDesktop help <command>");
            output.WriteLine();
            foreach (var page in Catalog.All.Values) output.WriteLine("  " + page.Command.PadRight(14) + page.Title);
            output.WriteLine();
            output.WriteLine(Strings.HelpIndexFooter);
            return true;
        }
        Page match = Catalog.Lookup(topic);
        output.WriteLine(match.Title);
        output.WriteLine();
        output.WriteLine("  " + Usage(match));
        output.WriteLine();
        foreach (string line in Details(match)) output.WriteLine(line);
        output.WriteLine(Strings.HelpReturns(string.Join(", ", match.Returns)));
        output.WriteLine();
        output.WriteLine(Strings.HelpExamples);
        foreach (string example in match.Examples) output.WriteLine("  AgentDesktop " + example);
        if (Catalog.Allowed(match.Operation))
        {
            output.WriteLine();
            output.WriteLine(Strings.HelpWire);
            foreach (string example in match.Examples.Take(topic == "run" ? 2 : 1))
                output.WriteLine("  " + Link.Encode(Request(example)));
        }
        if (topic == "attach" || topic == "serve")
        {
            output.WriteLine();
            output.WriteLine(Strings.HelpWire);
            foreach (Page page in Catalog.Desktop)
            {
                if (page.Operation != page.Command) continue;
                foreach (string example in page.Examples) output.WriteLine("  " + Link.Encode(Request(example)));
            }
            if (topic == "serve") output.WriteLine("  {\"op\":\"reconnect\"}");
        }
        output.WriteLine();
        output.WriteLine(Strings.HelpExitCodes);
        return true;
    }
}
