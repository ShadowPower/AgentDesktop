using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Web.Script.Serialization;

// A windowless, self-terminating application for tests/run.ps1.
internal static class RunProbe
{
    private static int Main(string[] args)
    {
        if (args.Length == 0) return 1;
        try
        {
            using (var process = Process.GetCurrentProcess())
            using (var identity = WindowsIdentity.GetCurrent())
            {
                var result = new {
                    pid = process.Id, session = process.SessionId,
                    elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator),
                    directory = Environment.CurrentDirectory, args = args.Skip(1).ToArray()
                };
                File.WriteAllText(args[0] + ".tmp", new JavaScriptSerializer().Serialize(result));
                File.Move(args[0] + ".tmp", args[0]);
            }
            return 0;
        }
        catch (Exception) { return 2; }
    }
}
