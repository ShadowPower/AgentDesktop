using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

// One-command MCP client configuration helper (install / uninstall / config).
// Updates only the agent-desktop entry in each client's config using atomic writes.
internal static class McpSetup
{
    private static readonly string[] AllClients = { "codex", "claude-code", "claude-desktop", "cursor", "vscode" };
    private static readonly string[] WorkspaceClients = { "claude-code", "cursor", "vscode" };

    private static string ResolveExecutable(string overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath)) return Path.GetFullPath(overridePath);
        string installed = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Programs\AgentDesktop\AgentDesktop.exe");
        var entry = Assembly.GetEntryAssembly();
        if (entry != null && !string.IsNullOrEmpty(entry.Location) &&
            string.Equals(Path.GetFileName(entry.Location), "AgentDesktop.exe", StringComparison.OrdinalIgnoreCase))
            return Path.GetFullPath(entry.Location);
        return installed;
    }

    private static string[] BuildArgs(string coordSpace)
    {
        if (!string.IsNullOrEmpty(coordSpace) &&
            (coordSpace == "norm1000" || coordSpace == "normalized"))
            return new[] { "mcp", "--norm1000" };
        return new[] { "mcp" };
    }

    private static string ClientConfigPath(string client, string workspace, Dictionary<string, string> overrides)
    {
        string forced;
        if (overrides != null && overrides.TryGetValue(client, out forced) && !string.IsNullOrEmpty(forced))
            return Path.GetFullPath(forced);

        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        switch (client)
        {
            case "codex":
                {
                    string codexHome = Environment.GetEnvironmentVariable("CODEX_HOME");
                    if (string.IsNullOrEmpty(codexHome)) codexHome = Path.Combine(user, ".codex");
                    return Path.Combine(codexHome, "config.toml");
                }
            case "claude-code":
                return !string.IsNullOrEmpty(workspace)
                    ? Path.Combine(Path.GetFullPath(workspace), ".mcp.json")
                    : Path.Combine(user, ".claude.json");
            case "claude-desktop":
                return Path.Combine(appData, "Claude", "claude_desktop_config.json");
            case "cursor":
                return !string.IsNullOrEmpty(workspace)
                    ? Path.Combine(Path.GetFullPath(workspace), ".cursor", "mcp.json")
                    : Path.Combine(user, ".cursor", "mcp.json");
            case "vscode":
                return !string.IsNullOrEmpty(workspace)
                    ? Path.Combine(Path.GetFullPath(workspace), ".vscode", "mcp.json")
                    : Path.Combine(appData, "Code", "User", "mcp.json");
            default:
                throw new ArgumentException(Strings.ErrorMcpClient);
        }
    }

    private static bool IsClientPresent(string client, string path, string workspace)
    {
        if (File.Exists(path)) return true;
        if (!string.IsNullOrEmpty(workspace) && (client == "claude-code" || client == "cursor" || client == "vscode"))
            return Directory.Exists(workspace);
        string dir = Path.GetDirectoryName(path);
        if (client == "claude-code")
        {
            string claudeDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
            return Directory.Exists(claudeDir);
        }
        return !string.IsNullOrEmpty(dir) && Directory.Exists(dir);
    }

    private static void AtomicWrite(string path, string content)
    {
        string dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temp = Path.Combine(dir ?? ".", ".agentdesktop-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally
        {
            if (File.Exists(temp))
            {
                try { File.Delete(temp); }
                catch (IOException) { }
            }
        }
    }

    private static string TomlString(string value)
    {
        if (value.IndexOf('\'') < 0 && value.IndexOf('\r') < 0 && value.IndexOf('\n') < 0)
            return "'" + value + "'";
        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private static string BuildTomlSnippet(string executable, string[] args)
    {
        string argsLiteral = string.Join(", ", args.Select(a => "\"" + a.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"").ToArray());
        return "[mcp_servers.agent_desktop]\ncommand = " + TomlString(executable) + "\nargs = [" + argsLiteral + "]\n";
    }

    private static string StripTomlComment(string line)
    {
        bool inDouble = false, inSingle = false, escape = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inDouble)
            {
                if (escape) escape = false;
                else if (c == '\\') escape = true;
                else if (c == '"') inDouble = false;
            }
            else if (inSingle)
            {
                if (c == '\'') inSingle = false;
            }
            else
            {
                if (c == '"') inDouble = true;
                else if (c == '\'') inSingle = true;
                else if (c == '#') return line.Substring(0, i);
            }
        }
        return line;
    }

    private static bool TryParseTomlHeader(string line, out string[] segments)
    {
        segments = null;
        string cleaned = StripTomlComment(line).Trim();
        if (cleaned.Length < 3 || !cleaned.StartsWith("[", StringComparison.Ordinal) || !cleaned.EndsWith("]", StringComparison.Ordinal))
            return false;
        string inner = cleaned.StartsWith("[[", StringComparison.Ordinal) && cleaned.EndsWith("]]", StringComparison.Ordinal)
            ? cleaned.Substring(2, cleaned.Length - 4).Trim()
            : cleaned.Substring(1, cleaned.Length - 2).Trim();
        var parts = new List<string>();
        var current = new StringBuilder();
        bool inDouble = false, inSingle = false, escape = false;
        for (int i = 0; i < inner.Length; i++)
        {
            char c = inner[i];
            if (inDouble)
            {
                if (escape) { current.Append(c); escape = false; }
                else if (c == '\\') escape = true;
                else if (c == '"') inDouble = false;
                else current.Append(c);
            }
            else if (inSingle)
            {
                if (c == '\'') inSingle = false;
                else current.Append(c);
            }
            else
            {
                if (c == '"') inDouble = true;
                else if (c == '\'') inSingle = true;
                else if (c == '.')
                {
                    parts.Add(current.ToString().Trim());
                    current.Length = 0;
                }
                else current.Append(c);
            }
        }
        parts.Add(current.ToString().Trim());
        segments = parts.ToArray();
        return true;
    }

    private static bool IsAgentDesktopTomlHeader(string[] segments)
    {
        return segments != null && segments.Length >= 2 &&
               string.Equals(segments[0], "mcp_servers", StringComparison.OrdinalIgnoreCase) &&
               (string.Equals(segments[1], "agent_desktop", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(segments[1], "agent-desktop", StringComparison.OrdinalIgnoreCase));
    }

    private static string UpdateToml(string path, string executable, string[] args, bool remove, out bool changed)
    {
        bool existed = File.Exists(path);
        string original = existed ? File.ReadAllText(path, Link.Utf8) : "";
        string newline = original.Contains("\r\n") ? "\r\n" : "\n";
        var kept = new List<string>();
        bool found = false;
        if (original.Length > 0)
        {
            string[] lines = original.Replace("\r\n", "\n").Split('\n');
            bool skipping = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string[] segments;
                if (TryParseTomlHeader(lines[i], out segments))
                {
                    if (IsAgentDesktopTomlHeader(segments))
                    {
                        skipping = true;
                        found = true;
                        continue;
                    }
                    skipping = false;
                }
                if (!skipping) kept.Add(lines[i]);
            }
        }
        while (kept.Count > 0 && kept[kept.Count - 1].Trim().Length == 0)
            kept.RemoveAt(kept.Count - 1);

        if (remove)
        {
            changed = found;
            if (!found) return existed ? "not_found" : "absent";
            string output = kept.Count == 0 ? "" : string.Join(newline, kept.ToArray()) + newline;
            AtomicWrite(path, output);
            return "removed";
        }

        string block = BuildTomlSnippet(executable, args).Replace("\n", newline);
        string updated = kept.Count == 0 ? block : string.Join(newline, kept.ToArray()) + newline + newline + block;
        changed = !string.Equals(original, updated, StringComparison.Ordinal);
        if (changed || !existed) AtomicWrite(path, updated);
        return existed ? (found ? "updated" : "added") : "created";
    }

    private static Dictionary<string, object> BuildJsonEntry(string client, string executable, string[] args)
    {
        var entry = new Dictionary<string, object>();
        if (client == "claude-code" || client == "vscode")
            entry["type"] = "stdio";
        entry["command"] = executable;
        entry["args"] = args;
        return entry;
    }

    private static string JsonRootKey(string client)
    {
        return client == "vscode" ? "servers" : "mcpServers";
    }

    private static void WriteJsonValue(StringBuilder sb, object value, int indent, JavaScriptSerializer serializer)
    {
        var dict = value as IDictionary<string, object>;
        if (dict != null)
        {
            if (dict.Count == 0) { sb.Append("{}"); return; }
            sb.Append("{\n");
            int i = 0;
            foreach (var pair in dict)
            {
                sb.Append(' ', indent + 2);
                sb.Append(serializer.Serialize(pair.Key));
                sb.Append(": ");
                WriteJsonValue(sb, pair.Value, indent + 2, serializer);
                if (++i < dict.Count) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append(' ', indent);
            sb.Append('}');
            return;
        }
        var list = value as IList;
        if (list != null)
        {
            if (list.Count == 0) { sb.Append("[]"); return; }
            bool simple = true;
            foreach (object item in list)
                if (item is IDictionary<string, object> || item is IList) { simple = false; break; }
            if (simple)
            {
                sb.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(serializer.Serialize(list[i]));
                }
                sb.Append(']');
                return;
            }
            sb.Append("[\n");
            for (int i = 0; i < list.Count; i++)
            {
                sb.Append(' ', indent + 2);
                WriteJsonValue(sb, list[i], indent + 2, serializer);
                if (i + 1 < list.Count) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append(' ', indent);
            sb.Append(']');
            return;
        }
        sb.Append(serializer.Serialize(value));
    }

    private static string PrettyJson(object value)
    {
        var serializer = new JavaScriptSerializer { MaxJsonLength = 16000000, RecursionLimit = 16 };
        var sb = new StringBuilder();
        WriteJsonValue(sb, value, 0, serializer);
        sb.Append('\n');
        return sb.ToString();
    }

    private static string UpdateJson(string client, string path, string executable, string[] args, bool remove, out bool changed)
    {
        bool existed = File.Exists(path);
        var serializer = new JavaScriptSerializer { MaxJsonLength = 16000000, RecursionLimit = 16 };
        string original = existed ? File.ReadAllText(path, Link.Utf8) : null;
        Dictionary<string, object> root;
        if (existed)
        {
            if (string.IsNullOrWhiteSpace(original))
                root = new Dictionary<string, object>();
            else
            {
                root = serializer.Deserialize<Dictionary<string, object>>(original);
                if (root == null) throw new InvalidDataException(Strings.ErrorJson);
            }
        }
        else
        {
            if (remove) { changed = false; return "absent"; }
            root = new Dictionary<string, object>();
        }

        string rootKey = JsonRootKey(client);
        Dictionary<string, object> servers = null;
        object existingSection;
        if (root.TryGetValue(rootKey, out existingSection) && existingSection != null)
        {
            servers = existingSection as Dictionary<string, object>;
            if (servers == null) throw new InvalidDataException(Strings.ErrorJson);
        }
        else if (!remove)
        {
            servers = new Dictionary<string, object>();
            root[rootKey] = servers;
        }

        if (remove)
        {
            bool removed = false;
            if (servers != null)
            {
                if (servers.Remove("agent-desktop")) removed = true;
                if (servers.Remove("agent_desktop")) removed = true;
            }
            changed = removed;
            if (!removed) return "not_found";
            AtomicWrite(path, PrettyJson(root));
            return "removed";
        }

        bool hadEntry = servers.ContainsKey("agent-desktop") || servers.ContainsKey("agent_desktop");
        servers.Remove("agent_desktop");
        servers["agent-desktop"] = BuildJsonEntry(client, executable, args);
        string updated = PrettyJson(root);
        changed = !existed || !string.Equals(original, updated, StringComparison.Ordinal);
        if (changed) AtomicWrite(path, updated);
        return existed ? (hadEntry ? "updated" : "added") : "created";
    }

    private static string BuildSnippet(string client, string executable, string[] args)
    {
        if (client == "codex") return BuildTomlSnippet(executable, args);
        var inner = new Dictionary<string, object> { { "agent-desktop", BuildJsonEntry(client, executable, args) } };
        var wrapper = new Dictionary<string, object> { { JsonRootKey(client), inner } };
        return PrettyJson(wrapper);
    }

    internal static Dictionary<string, object> Configure(string action, string target, string coordSpace,
        string workspace, string executableOverride = null, Dictionary<string, string> pathOverrides = null)
    {
        string mode = (action ?? "").ToLowerInvariant();
        if (mode != "install" && mode != "uninstall" && mode != "config")
            throw new ArgumentException(Strings.ErrorSyntax);

        string normalizedTarget = string.IsNullOrEmpty(target) ? "auto" : target.ToLowerInvariant();
        string[] candidates;
        bool explicitTarget = true;
        if (normalizedTarget == "auto")
        {
            candidates = !string.IsNullOrEmpty(workspace) ? WorkspaceClients : AllClients;
            explicitTarget = false;
        }
        else if (normalizedTarget == "all")
        {
            candidates = !string.IsNullOrEmpty(workspace) ? WorkspaceClients : AllClients;
        }
        else if (Array.IndexOf(AllClients, normalizedTarget) >= 0)
        {
            candidates = new[] { normalizedTarget };
        }
        else
        {
            throw new ArgumentException(Strings.ErrorMcpClient);
        }

        string executable = ResolveExecutable(executableOverride);
        string[] args = BuildArgs(coordSpace);
        var entries = new List<object>();

        foreach (string client in candidates)
        {
            string path = ClientConfigPath(client, workspace, pathOverrides);
            bool detected = IsClientPresent(client, path, workspace);
            if (mode == "config")
            {
                if (!explicitTarget && !detected && normalizedTarget != "all") continue;
                entries.Add(new {
                    client,
                    path,
                    detected,
                    format = client == "codex" ? "toml" : "json",
                    snippet = BuildSnippet(client, executable, args)
                });
                continue;
            }

            if (!explicitTarget && !detected) continue;

            bool changed;
            string status = client == "codex"
                ? UpdateToml(path, executable, args, mode == "uninstall", out changed)
                : UpdateJson(client, path, executable, args, mode == "uninstall", out changed);
            entries.Add(new { client, path, status, changed });
        }

        if (mode == "config" && entries.Count == 0)
        {
            foreach (string client in AllClients)
            {
                string path = ClientConfigPath(client, workspace, pathOverrides);
                entries.Add(new {
                    client,
                    path,
                    detected = false,
                    format = client == "codex" ? "toml" : "json",
                    snippet = BuildSnippet(client, executable, args)
                });
            }
        }

        var result = new Dictionary<string, object> {
            { "ok", true },
            { "action", mode },
            { "target", normalizedTarget },
            { "executable", executable },
            { "args", args },
            { "clients", entries.ToArray() }
        };
        if (mode == "install" && entries.Count == 0)
            result["hint"] = Strings.McpNoClientsDetected;
        return result;
    }

    public static bool TryRun(string[] args, TextWriter output)
    {
        if (args.Length < 2) return false;
        string sub = args[1].ToLowerInvariant();
        if (sub != "install" && sub != "uninstall" && sub != "config") return false;

        string target = null, coordSpace = null, workspace = null;
        for (int i = 2; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--norm1000") coordSpace = "norm1000";
            else if (arg == "--coord-space" && i + 1 < args.Length)
            {
                string val = args[++i].ToLowerInvariant();
                if (val != "pixel" && val != "pixels" && val != "norm1000" && val != "normalized")
                    throw new ArgumentException(Strings.ErrorCoordSpace);
                coordSpace = val;
            }
            else if (arg == "--workspace" && i + 1 < args.Length)
            {
                workspace = args[++i];
                if (string.IsNullOrWhiteSpace(workspace)) throw new ArgumentException(Strings.ErrorSyntax);
            }
            else if (!arg.StartsWith("--", StringComparison.Ordinal) && target == null)
            {
                target = arg;
            }
            else
            {
                throw new ArgumentException(Strings.ErrorSyntax);
            }
        }

        var result = Configure(sub, target, coordSpace, workspace);
        output.WriteLine(Link.Encode(result));
        return true;
    }
}
