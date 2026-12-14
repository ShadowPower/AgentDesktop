using System;
using System.IO;
using System.Security.Principal;

internal static class ChildLauncher
{
    // The task has no triggers and is removed as soon as the child connects.
    public static void Run(int child, string pipeName, bool elevated, string preview, Action waitForWorker)
    {
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DesktopWorker.exe");
        if (!File.Exists(path)) throw new FileNotFoundException(path);
        dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
        scheduler.Connect();
        dynamic folder = scheduler.GetFolder("\\");
        dynamic definition = scheduler.NewTask(0);
        definition.Principal.RunLevel = elevated ? 1 : 0; // TASK_RUNLEVEL_HIGHEST or TASK_RUNLEVEL_LUA
        definition.Settings.DisallowStartIfOnBatteries = false;
        definition.Settings.StopIfGoingOnBatteries = false;
        // The worker's lifetime follows the pipe, including sessions longer
        // than Task Scheduler's default 72-hour limit.
        definition.Settings.ExecutionTimeLimit = "PT0S";
        dynamic action = definition.Actions.Create(0);
        action.Path = path;
        action.WorkingDirectory = Path.GetDirectoryName(path);
        action.Arguments = Session.Current + " " + child + " " + pipeName;
        if (!elevated) action.Arguments += " --standard";
        else if (!string.IsNullOrEmpty(preview) && System.Text.RegularExpressions.Regex.IsMatch(preview, @"^AgentDesktop-Frames-[0-9a-f]{32}$"))
            action.Arguments += " " + preview;
        string user = WindowsIdentity.GetCurrent().Name;
        dynamic task = folder.RegisterTaskDefinition(pipeName, definition, 2, user, null, 3); // CREATE, INTERACTIVE_TOKEN
        try
        {
            task.RunEx(null, 4, child, null); // TASK_RUN_USE_SESSION_ID
            waitForWorker();
        }
        finally { folder.DeleteTask(pipeName, 0); }
    }
}
