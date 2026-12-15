using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Web.Script.Serialization;

internal static class Commands
{
    private static int Number(string value)
    {
        int n;
        if (!int.TryParse(value, out n)) throw new ArgumentException(Strings.ErrorNumber);
        return n;
    }

    private static int[] ParseRegion(string value)
    {
        string[] parts = (value ?? "").Split(',');
        if (parts.Length != 4) throw new ArgumentException(Strings.ErrorRegion);
        return new[] { Number(parts[0]), Number(parts[1]), Number(parts[2]), Number(parts[3]) };
    }

    private static object ParseActionsJson(string jsonText)
    {
        var serializer = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 12 };
        object parsed = serializer.DeserializeObject(jsonText);
        var array = parsed as object[];
        if (array != null) return array;
        var dict = parsed as Dictionary<string, object>;
        object actions;
        if (dict != null && dict.TryGetValue("actions", out actions) && actions is IList)
            return actions;
        throw new ArgumentException(Strings.ErrorSyntax);
    }

    private static object ConvertValue(Parameter parameter, string value)
    {
        switch (parameter.type)
        {
            case "string": return value;
            case "int64": return long.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            case "integer": return Number(value);
            case "boolean":
                if (parameter.field == "desktop" && value == "desktop") return true;
                if (parameter.field == "mute" && (value == "mute" || value == "unmute")) return value == "mute";
                break;
            case "string[]":
                if (parameter.field == "keys") return new[] { value };
                break;
            case "object[]":
                if (parameter.field == "actions") return ParseActionsJson(value);
                break;
        }
        throw new ArgumentException(Strings.ErrorSyntax);
    }

    private static void SetUnique(Dictionary<string, object> request, string key, object value)
    {
        if (request.ContainsKey(key)) throw new ArgumentException(Strings.ErrorSyntax);
        request.Add(key, value);
    }

    private static void AddGuard(Dictionary<string, object> request, string option, string value)
    {
        string guard = option.Substring(2);
        int expected = Number(value);
        if (expected <= 0 || request.ContainsKey(guard)) throw new ArgumentException(Strings.ErrorSyntax);
        request.Add(guard, expected);
    }

    private static string[] ProgramArguments(string[] args, int index, Dictionary<string, object> request)
    {
        var result = new List<string>();
        for (; index < args.Length; index++)
        {
            string arg = args[index];
            if (arg == "--")
            {
                result.AddRange(args.Skip(index + 1));
                break;
            }
            if (arg == "--session" || arg == "--pid")
            {
                if (++index == args.Length) throw new ArgumentException(Strings.ErrorSyntax);
                AddGuard(request, arg, args[index]);
            }
            else result.Add(arg);
        }
        return result.ToArray();
    }

    private static string NextArg(string[] args, ref int i, int end)
    {
        if (i + 1 >= end) throw new ArgumentException(Strings.ErrorSyntax);
        return args[++i];
    }

    private static bool TryConsumeFlag(string op, string[] args, ref int i, int end,
        Dictionary<string, object> request, ref string file, ref bool overwrite, ref bool useStdin)
    {
        string flag = args[i];
        if (!flag.StartsWith("--", StringComparison.Ordinal) || flag == "--") return false;
        switch (flag)
        {
            case "--session":
            case "--pid":
                AddGuard(request, flag, NextArg(args, ref i, end));
                return true;
            case "--norm1000":
                SetUnique(request, "coordSpace", "norm1000");
                return true;
            case "--coord-space":
                SetUnique(request, "coordSpace", NextArg(args, ref i, end));
                return true;
            case "--overwrite":
                if (op != "screenshot" && op != "observe" && op != "batch" && op != "computer")
                    throw new ArgumentException(Strings.ErrorSyntax);
                overwrite = true;
                return true;
            case "--out":
                if (op != "screenshot" && op != "observe" && op != "batch" && op != "computer")
                    throw new ArgumentException(Strings.ErrorSyntax);
                if (file != null) throw new ArgumentException(Strings.ErrorSyntax);
                file = NextArg(args, ref i, end);
                return true;
            case "--stdin":
                if (op != "text" && op != "clipboard" && op != "type-id" && op != "batch")
                    throw new ArgumentException(Strings.ErrorSyntax);
                useStdin = true;
                return true;
            case "--clear":
                if (op != "clipboard" && op != "type-id")
                    throw new ArgumentException(Strings.ErrorSyntax);
                SetUnique(request, "clear", true);
                return true;
            case "--desktop":
                SetUnique(request, "desktop", true);
                return true;
            case "--screenshot":
                SetUnique(request, "screenshot", true);
                return true;
            case "--observe":
                SetUnique(request, "observe", true);
                return true;
            case "--region":
                SetUnique(request, "region", ParseRegion(NextArg(args, ref i, end)));
                return true;
            case "--max-width":
                SetUnique(request, "maxWidth", Number(NextArg(args, ref i, end)));
                return true;
            case "--max-height":
                SetUnique(request, "maxHeight", Number(NextArg(args, ref i, end)));
                return true;
            case "--max-nodes":
                SetUnique(request, "maxNodes", Number(NextArg(args, ref i, end)));
                return true;
            case "--role":
                SetUnique(request, "role", NextArg(args, ref i, end));
                return true;
            case "--button":
                SetUnique(request, "button", NextArg(args, ref i, end));
                return true;
            case "--count":
                SetUnique(request, "count", Number(NextArg(args, ref i, end)));
                return true;
            case "--modifiers":
                SetUnique(request, "modifiers", new[] { NextArg(args, ref i, end) });
                return true;
            case "--dx":
                SetUnique(request, "dx", Number(NextArg(args, ref i, end)));
                return true;
            case "--dy":
                SetUnique(request, "dy", Number(NextArg(args, ref i, end)));
                return true;
            case "--direction":
                SetUnique(request, "direction", NextArg(args, ref i, end));
                return true;
            case "--amount":
                SetUnique(request, "amount", Number(NextArg(args, ref i, end)));
                return true;
            case "--timeout":
                SetUnique(request, "timeout", Number(NextArg(args, ref i, end)));
                return true;
            case "--duration":
                SetUnique(request, "duration", Number(NextArg(args, ref i, end)));
                return true;
            case "--tolerance":
                SetUnique(request, "tolerance", Number(NextArg(args, ref i, end)));
                return true;
            case "--x":
                SetUnique(request, "x", Number(NextArg(args, ref i, end)));
                return true;
            case "--y":
                SetUnique(request, "y", Number(NextArg(args, ref i, end)));
                return true;
            case "--end-x":
                SetUnique(request, "endX", Number(NextArg(args, ref i, end)));
                return true;
            case "--end-y":
                SetUnique(request, "endY", Number(NextArg(args, ref i, end)));
                return true;
            case "--text":
                SetUnique(request, "text", NextArg(args, ref i, end));
                return true;
            case "--keys":
                SetUnique(request, "keys", new[] { NextArg(args, ref i, end) });
                return true;
            default:
                throw new ArgumentException(Strings.ErrorSyntax);
        }
    }

    internal static Dictionary<string, object> Parse(string[] args, out string file)
    {
        bool overwrite, useStdin;
        return ParseWithOptions(args, out file, out overwrite, out useStdin, false);
    }

    private static Dictionary<string, object> ParseWithOptions(string[] args, out string file,
        out bool overwrite, out bool useStdin, bool allowStdinPlaceholder)
    {
        if (args == null || args.Length == 0) throw new ArgumentException(Strings.ErrorSyntax);
        Page page = Catalog.Lookup(args[0]);
        string op = page.Operation;
        if (!Catalog.Allowed(op)) throw new ArgumentException(Strings.ErrorSyntax);
        var request = new Dictionary<string, object> { { "op", op } };
        file = null;
        overwrite = false;
        useStdin = false;

        if (op == "run")
        {
            int index = 1;
            if (index >= args.Length) throw new ArgumentException(Strings.ErrorSyntax);
            request.Add("program", args[index++]);
            if (index < args.Length)
                request.Add("args", ProgramArguments(args, index, request));
            if (!Catalog.ValidRequest(request)) throw new ArgumentException(Strings.ErrorSyntax);
            return request;
        }

        int start = 1, end = args.Length;
        if (op == "text")
        {
            while (end >= start + 2 && (args[end - 2] == "--pid" || args[end - 2] == "--session"))
            {
                AddGuard(request, args[end - 2], args[end - 1]);
                end -= 2;
            }
            if (start < end && args[start] == "--")
            {
                start++;
                if (start + 1 != end) throw new ArgumentException(Strings.ErrorSyntax);
                request.Add("text", args[start]);
                if (!Catalog.ValidRequest(request)) throw new ArgumentException(Strings.ErrorSyntax);
                return request;
            }
        }

        var positional = new List<string>();
        bool literalOnly = false;
        for (int i = start; i < end; i++)
        {
            if (!literalOnly && args[i] == "--")
            {
                literalOnly = true;
                continue;
            }
            if (!literalOnly && TryConsumeFlag(op, args, ref i, end, request, ref file, ref overwrite, ref useStdin))
                continue;
            positional.Add(args[i]);
        }

        int pos = 0;
        foreach (Parameter param in page.Parameters)
        {
            if (param.field == null && file != null) continue;
            if (pos >= positional.Count)
            {
                if (param.optional) continue;
                if (useStdin && allowStdinPlaceholder && (param.field == "text" || param.field == "actions")) continue;
                if (param.field != null && request.ContainsKey(param.field)) continue;
                if ((op == "sleep" || op == "hold") && param.field == "duration" && request.ContainsKey("timeout")) continue;
                if ((op == "scroll" || op == "hscroll") && param.field == "delta" &&
                    (request.ContainsKey("direction") || request.ContainsKey("dx") || request.ContainsKey("dy"))) continue;
                throw new ArgumentException(Strings.ErrorSyntax);
            }
            if (param.field == null)
            {
                file = positional[pos++];
            }
            else if (param.variadic)
            {
                SetUnique(request, param.field, positional.Skip(pos).ToArray());
                pos = positional.Count;
            }
            else
            {
                SetUnique(request, param.field, ConvertValue(param, positional[pos++]));
            }
        }
        if (pos != positional.Count)
            throw new ArgumentException(Strings.ErrorSyntax);

        if (!(useStdin && allowStdinPlaceholder) && !Catalog.ValidRequest(request))
            throw new ArgumentException(Strings.ErrorSyntax);
        return request;
    }

    internal static Dictionary<string, object> Send(Dictionary<string, object> command)
    {
        using (var client = new NamedPipeClientStream(".", Link.ManagerPipe, PipeDirection.InOut,
            PipeOptions.None, TokenImpersonationLevel.Identification))
        {
            Link.ConnectManager(client);
            var reader = new StreamReader(client, Link.Utf8);
            var writer = new StreamWriter(client, Link.Utf8) { AutoFlush = true };
            if (reader.ReadLine() == null) throw new IOException(Strings.ErrorDisconnected);
            writer.WriteLine(Link.Encode(command));
            string line = reader.ReadLine();
            if (line == null) throw new IOException(Strings.ErrorStopped);
            return new JavaScriptSerializer { MaxJsonLength = 16000000, RecursionLimit = 12 }
                .Deserialize<Dictionary<string, object>>(line);
        }
    }

    public static int Run(string[] args, StreamWriter output)
    {
        string file;
        bool overwrite, useStdin;
        var command = ParseWithOptions(args, out file, out overwrite, out useStdin, true);
        if (useStdin)
        {
            string inputText;
            using (var reader = new StreamReader(Console.OpenStandardInput(), Link.Utf8))
                inputText = reader.ReadToEnd();
            string op = (string)command["op"];
            if (op == "batch")
                SetUnique(command, "actions", ParseActionsJson(inputText));
            else
                SetUnique(command, "text", inputText);
            if (!Catalog.ValidRequest(command))
                throw new ArgumentException(Strings.ErrorSyntax);
        }
        if (file != null) file = Path.GetFullPath(file);
        var data = Send(command);
        bool ok = (bool)data["ok"];
        if (ok && file != null && data.ContainsKey("png") && data["png"] is string)
        {
            byte[] png = Convert.FromBase64String((string)data["png"]);
            FileMode mode = overwrite ? FileMode.Create : FileMode.CreateNew;
            using (var stream = File.Open(file, mode, FileAccess.Write))
                stream.Write(png, 0, png.Length);
            data["file"] = file;
        }
        data.Remove("png");
        output.WriteLine(Link.Encode(data));
        return ok ? 0 : 2;
    }
}
