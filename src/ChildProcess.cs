using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

// Only DesktopWorker calls this, after checking the child session and guards.
// Launch directly under the worker's token, without shell verbs or a command interpreter.
internal static class ChildProcess
{
    private static bool Absolute(string path)
    {
        return path.StartsWith(@"\\", StringComparison.Ordinal) ||
            (path.Length >= 3 && path[1] == ':' && path[2] == '\\' && char.IsLetter(path[0]));
    }

    private static string Registered(string name, RegistryHive hive, RegistryView view)
    {
        using (var root = RegistryKey.OpenBaseKey(hive, view))
        using (var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + name))
        {
            string path = key == null ? null : key.GetValue(null) as string;
            if (string.IsNullOrEmpty(path)) return null;
            path = path.Trim().Trim('"');
            return Absolute(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(path) ? path : null;
        }
    }

    private static string Resolve(string program)
    {
        if (string.IsNullOrWhiteSpace(program) || program.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
            program.IndexOfAny(new[] { '*', '?' }) >= 0)
            throw new ArgumentException(Strings.ErrorProgram);
        string name = program.Replace('/', '\\');
        if (!Path.HasExtension(name)) name += ".exe";
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(Strings.ErrorProgram);
        if (Absolute(name)) return Path.GetFullPath(name);
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException(Strings.ErrorProgram);

        // Do not search the manager's installation or current directory implicitly.
        string path = Path.Combine(Environment.SystemDirectory, name);
        if (File.Exists(path)) return path;
        path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), name);
        if (File.Exists(path)) return path;
        foreach (RegistryHive hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            path = Registered(name, hive, RegistryView.Registry64) ?? Registered(name, hive, RegistryView.Registry32);
            if (path != null) return path;
        }
        foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            string directory = entry.Trim().Trim('"');
            if (!Absolute(directory) || directory.IndexOfAny(Path.GetInvalidPathChars()) >= 0) continue;
            path = Path.Combine(directory, name);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    // .NET Framework has no ProcessStartInfo.ArgumentList. In a quoted Windows
    // argument, double backslashes before a quote (including the closing quote).
    internal static string Arguments(string[] args)
    {
        if (args == null) return "";
        var result = new StringBuilder();
        foreach (string arg in args)
        {
            if (arg == null || arg.IndexOf('\0') >= 0) throw new ArgumentException(Strings.ErrorProgram);
            if (result.Length > 0) result.Append(' ');
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '\r', '\n', '"' }) < 0)
            {
                result.Append(arg);
                continue;
            }
            result.Append('"');
            int slashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\') { slashes++; continue; }
                result.Append('\\', c == '"' ? 2 * slashes + 1 : slashes).Append(c);
                slashes = 0;
            }
            result.Append('\\', 2 * slashes).Append('"');
        }
        return result.ToString();
    }

    public static object Start(string program, string[] args)
    {
        try
        {
            string path = Resolve(program);
            if (path == null) return new { ok = false, code = "program_not_found", error = Strings.ErrorProgramMissing };
            string arguments = Arguments(args);
            // 32767 UTF-16 units including the quoted executable, space and terminator.
            if (path.Length + arguments.Length + (arguments.Length == 0 ? 3 : 4) > 32767)
                throw new ArgumentException(Strings.ErrorLength);
            var start = new ProcessStartInfo(path, arguments) {
                UseShellExecute = false,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };
            using (var process = Process.Start(start))
                return new { ok = true, session = Session.Current, pid = process.Id,
                    process = Path.GetFileNameWithoutExtension(path) };
        }
        catch (Win32Exception e)
        {
            if (e.NativeErrorCode == 2 || e.NativeErrorCode == 3)
                return new { ok = false, code = "program_not_found", error = Strings.ErrorProgramMissing };
            if (e.NativeErrorCode == 740)
                return new { ok = false, code = "elevation_required", error = Strings.ErrorProgramElevation };
            return new { ok = false, code = "launch_failed", error = e.Message, win32 = e.NativeErrorCode };
        }
    }
}
