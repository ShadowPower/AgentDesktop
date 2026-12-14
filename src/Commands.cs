using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.IO.Pipes;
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
        }
        throw new ArgumentException(Strings.ErrorSyntax);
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

    internal static Dictionary<string, object> Parse(string[] args, out string file)
    {
        Page page = Catalog.Lookup(args[0]);
        string op = page.Operation;
        if (!Catalog.Allowed(op)) throw new ArgumentException(Strings.ErrorSyntax);
        var request = new Dictionary<string, object> { { "op", op } };
        file = null;
        int index = 1, end = args.Length;
        if (op == "text" && end > 1 && args[1] == "--") index++;
        while (op != "run" && end >= index + 2 && (args[end-2] == "--pid" || args[end-2] == "--session"))
        {
            AddGuard(request, args[end-2], args[end-1]);
            end -= 2;
        }
        foreach (Parameter param in page.Parameters)
        {
            if (index >= end)
            {
                if (param.optional) continue;
                throw new ArgumentException(Strings.ErrorSyntax);
            }
            if (param.field == null) file = args[index++];
            else if (param.type == "string[]")
            {
                request.Add(param.field, param.field == "args" ? ProgramArguments(args, index, request)
                    : args.Skip(index).Take(end-index).ToArray());
                index = end;
            }
            else
            {
                if (request.ContainsKey(param.field)) throw new ArgumentException(Strings.ErrorSyntax);
                request.Add(param.field, ConvertValue(param, args[index++]));
            }
        }
        if (index != end || !Catalog.ValidRequest(request))
            throw new ArgumentException(Strings.ErrorSyntax);
        return request;
    }

    public static int Run(string[] args, StreamWriter output)
    {
        string file;
        var command = Parse(args, out file);
        if (file != null) file = Path.GetFullPath(file);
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
            var data = new JavaScriptSerializer { MaxJsonLength = 16000000 }.Deserialize<Dictionary<string, object>>(line);
            bool ok = (bool)data["ok"];
            if (ok && file != null)
            {
                byte[] png = Convert.FromBase64String((string)data["png"]);
                using (var stream = File.Open(file, FileMode.CreateNew, FileAccess.Write))
                    stream.Write(png, 0, png.Length);
                data["file"] = file;
            }
            data.Remove("png");
            output.WriteLine(Link.Encode(data));
            return ok ? 0 : 2;
        }
    }
}
