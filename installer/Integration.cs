using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.Win32;

// Executed from the installer's temporary directory, never left in the app directory.
// The stock NSIS string buffer is too short to round-trip an arbitrary user PATH.
internal static class Integration
{
    private const string Product = @"Software\AgentDesktop\Setup";
    private const string Skill = "windows-agent-desktop";
    private static readonly string InstallDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\AgentDesktop");
    private static readonly string[] SkillFiles = { "SKILL.md", @"agents\openai.yaml" };
    private static readonly string[] Executables = { "DesktopManager.exe", "DesktopWorker.exe", "AgentDesktop.exe" };

    // Replace only package-owned files. Stage on the destination volume so each
    // File.Replace is atomic. Restore earlier files if a later replacement fails.
    private static void InstallFiles(string payload, string destination, Action integrate)
    {
        string[] files = Executables.Concat(new[] { "LUCIDE-LICENSE.txt", "Uninstall.exe" })
            .Concat(SkillFiles.Select(f => Path.Combine("skills", Skill, f))).ToArray();
        foreach (string file in Executables)
        {
            string version = FileVersionInfo.GetVersionInfo(Path.Combine(payload, file)).FileVersion;
            if (version != typeof(Integration).Assembly.GetName().Version.ToString())
                throw new InvalidDataException("Mixed application versions.");
        }

        string temp = Path.Combine(destination, ".setup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var replaced = new Stack<string>();
        bool canClean = true;
        try
        {
            foreach (string file in files)
                File.Copy(Path.Combine(payload, file), Path.Combine(temp, Path.GetFileName(file)));
            foreach (string file in files)
            {
                string dest = Path.Combine(destination, file);
                string staged = Path.Combine(temp, Path.GetFileName(file));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                if (File.Exists(dest)) File.Replace(staged, dest, staged + ".old");
                else File.Move(staged, dest);
                replaced.Push(dest);
            }
            // Do not discard the old executables until updating PATH succeeds.
            integrate();
        }
        catch
        {
            canClean = false;
            bool restored = true;
            foreach (string dest in replaced)
            {
                string backup = Path.Combine(temp, Path.GetFileName(dest) + ".old");
                try
                {
                    if (File.Exists(backup)) File.Replace(backup, dest, null);
                    else File.Delete(dest);
                }
                catch (IOException) { restored = false; }
                catch (UnauthorizedAccessException) { restored = false; }
            }
            canClean = restored;
            throw;
        }
        finally
        {
            if (canClean)
            {
                try { Directory.Delete(temp, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static bool IsInstallDir(string entry)
    {
        return string.Equals(Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"')).TrimEnd('\\'),
            InstallDir, StringComparison.OrdinalIgnoreCase);
    }

    private static void UpdatePath(RegistryKey state, bool install)
    {
        using (var environment = Registry.CurrentUser.CreateSubKey("Environment"))
        {
            var raw = environment.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (raw != null && !(raw is string)) throw new InvalidDataException();
            string path = (string)raw ?? "";
            var kind = raw == null ? RegistryValueKind.ExpandString : environment.GetValueKind("Path");
            var entries = path.Split(';').ToList();
            if (install)
            {
                if (entries.Any(IsInstallDir)) return;
                string updated = path.Length == 0 ? InstallDir : path + ";" + InstallDir;
                if (updated.Length >= 32767) throw new InvalidDataException();
                state.SetValue("PathAdded", 1);
                state.SetValue("PathWasAbsent", raw == null ? 1 : 0);
                environment.SetValue("Path", updated, kind);
            }
            else if ((int)state.GetValue("PathAdded", 0) == 1)
            {
                int index = entries.FindLastIndex(s => s.Equals(InstallDir, StringComparison.OrdinalIgnoreCase));
                if (index < 0) return;
                entries.RemoveAt(index);
                if (entries.Count == 0 && (int)state.GetValue("PathWasAbsent", 0) == 1)
                    environment.DeleteValue("Path", false);
                else
                    environment.SetValue("Path", string.Join(";", entries), kind);
            }
        }
    }

    private static string Hash(string path)
    {
        using (var algorithm = SHA256.Create())
        using (var stream = File.OpenRead(path))
            return Convert.ToBase64String(algorithm.ComputeHash(stream));
    }

    private static void UpdateSkill(RegistryKey state, bool install)
    {
        string dir = state.GetValue("SkillDirectory") as string;
        if (dir == null)
        {
            if (!install) return;
            string home = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (string.IsNullOrEmpty(home))
                home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            dir = Path.GetFullPath(Path.Combine(home, "skills", Skill));
            if (Directory.Exists(dir)) return; // Never take ownership of a pre-existing skill.
            state.SetValue("SkillDirectory", dir);
        }
        foreach (var file in SkillFiles)
        {
            string name = Path.GetFileName(file);
            string dest = Path.Combine(dir, file);
            if (File.Exists(dest) && Hash(dest) != (state.GetValue(name) as string)) continue;
            if (install)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(Path.Combine(InstallDir, "skills", Skill, file), dest, true);
                state.SetValue(name, Hash(dest));
            }
            else if (File.Exists(dest)) File.Delete(dest);
        }
        if (!install)
        {
            foreach (string folder in new[] { Path.Combine(dir, "agents"), dir })
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                    Directory.Delete(folder);
        }
    }

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1) return 1;
            if (args[0] == "check")
            {
                foreach (var name in Executables)
                {
                    string file = Path.Combine(InstallDir, name);
                    if (File.Exists(file))
                        using (File.Open(file, FileMode.Open, FileAccess.Write, FileShare.None)) { }
                }
                return 0;
            }
            if (args[0] != "install" && args[0] != "remove") return 1;
            bool install = args[0] == "install";
            using (var state = Registry.CurrentUser.CreateSubKey(Product))
            {
                if (install) InstallFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "payload"),
                    InstallDir, () => UpdatePath(state, true));
                else UpdatePath(state, false);
                try { UpdateSkill(state, install); }
                catch (IOException) { return 2; }
                catch (UnauthorizedAccessException) { return 2; }
                catch (ArgumentException) { return 2; }
                catch (NotSupportedException) { return 2; }
            }
            if (!install) Registry.CurrentUser.DeleteSubKey(Product, false);
            return 0;
        }
        catch (Exception) { return 1; }
    }
}
