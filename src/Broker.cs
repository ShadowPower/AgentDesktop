using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class Broker
{
    private static readonly StreamWriter Output = new StreamWriter(Console.OpenStandardOutput(), Console.IsOutputRedirected ? Link.Utf8 : Console.OutputEncoding)
        { AutoFlush = true };
    // The ActiveX control needs its STA message pump even while stdin is idle.
    private static void Pump(RdpHost host, Func<bool> done, int timeoutSeconds)
    {
        var timer = Stopwatch.StartNew();
        while (!done())
        {
            Application.DoEvents();
            if (host.DisconnectReason.HasValue)
                throw new IOException(Strings.ErrorRdp(host.DisconnectReason));
            if (timeoutSeconds > 0 && timer.Elapsed.TotalSeconds >= timeoutSeconds)
                throw new TimeoutException(Strings.ErrorTimeout);
            Thread.Sleep(2);
        }
    }

    private static void Serve(bool resume, bool askOnce)
    {
        if (Session.Current <= 0 || !Environment.UserInteractive || !Session.Enabled)
            throw new InvalidOperationException(Strings.ErrorParent);
        int previous = Session.Child;
        if (previous != -1 && (!resume || Session.State(previous) != 4))
            throw new InvalidOperationException(Strings.ErrorExists);
        var input = new RequestLines(new StreamReader(Console.OpenStandardInput(), Link.Utf8));
        using (var password = askOnce ? Login.Ask() : Login.Receive())
        {
            while (true)
            {
                int next = RunConnection(previous, password, input);
                if (next == -1) return;
                previous = next;
                var timer = Stopwatch.StartNew();
                while (Session.Child == previous && Session.State(previous) != 4 && timer.Elapsed.TotalSeconds < 10)
                    Thread.Sleep(100);
                if (Session.Child != previous || Session.State(previous) != 4)
                    throw new InvalidOperationException(Strings.ErrorUnavailable);
            }
        }
    }

    private static int RunConnection(int previous, System.Security.SecureString password, RequestLines input)
    {
        using (var host = new RdpHost())
        {
            host.Show();
            try
            {
                Wallpaper.PreserveForTransition();
                host.ConnectChild(password);
                Pump(host, () => host.LoggedIn && Session.Child > 0, 120);
                int child = Session.Child;
                if (child <= 0 || child == Session.Current || child == Session.WTSGetActiveConsoleSessionId() ||
                    (previous > 0 && previous != child) || Session.State(child) != 0)
                    throw new InvalidOperationException(Strings.ErrorUnexpected);
                string name = "AgentDesktop-" + Guid.NewGuid().ToString("N");
                using (var pipe = Link.CreatePipe(name))
                {
                    Task incoming = pipe.WaitForConnectionAsync();
                    ChildLauncher.Run(child, name, Privileges.Administrator, Environment.GetEnvironmentVariable("WAD_PREVIEW"), delegate {
                        Pump(host, () => incoming.IsCompleted, 30);
                        incoming.GetAwaiter().GetResult();
                        Link.VerifyPeer(pipe, child, true);
                    });
                    var reader = new StreamReader(pipe, Link.Utf8);
                    var writer = new StreamWriter(pipe, Link.Utf8) { AutoFlush = true };

                    Output.WriteLine(Link.Encode(new { ok = true, ready = true, parent = Session.Current, child }));
                    while (true)
                    {
                        Task<string> request = input.Next();
                        Pump(host, () => request.IsCompleted, 0);
                        string line = request.GetAwaiter().GetResult();
                        if (line == null) return -1;
                        if (Session.Child != child || Session.State(child) != 0)
                            throw new IOException(Strings.ErrorChanged);
                        if (input.TooLong)
                        {
                            Output.WriteLine(Link.Encode(new { ok = false, code = "request_too_large", error = Strings.ErrorLength }));
                            continue;
                        }
                        if (password != null && IsReconnect(line)) return child;
                        writer.WriteLine(line);
                        Task<string> response = reader.ReadLineAsync();
                        Pump(host, () => response.IsCompleted, 25);
                        string reply = response.GetAwaiter().GetResult();
                        if (reply == null) throw new EndOfStreamException(Strings.ErrorWorkerExit);
                        Output.WriteLine(reply);
                    }
                }
            }
            finally
            {
                Wallpaper.PreserveForTransition();
                host.Disconnect();
                if (Environment.GetEnvironmentVariable("WAD_PREVIEW") == null) Thread.Sleep(2000);
            }
        }
    }

    private static bool IsReconnect(string line)
    {
        if (line.IndexOf("reconnect", StringComparison.Ordinal) < 0) return false;
        try
        {
            var request = new System.Web.Script.Serialization.JavaScriptSerializer { RecursionLimit = 8 }
                .Deserialize<System.Collections.Generic.Dictionary<string, object>>(line);
            object op;
            return request != null && request.TryGetValue("op", out op) && (op as string) == "reconnect";
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    private static void Attach()
    {
        using (var client = new NamedPipeClientStream(".", Link.ManagerPipe, PipeDirection.InOut,
            PipeOptions.None, TokenImpersonationLevel.Identification))
        {
            Link.ConnectManager(client);
            var reader = new StreamReader(client, Link.Utf8);
            var writer = new StreamWriter(client, Link.Utf8) { AutoFlush = true };
            var input = new RequestLines(new StreamReader(Console.OpenStandardInput(), Link.Utf8));
            string hello = reader.ReadLine();
            if (hello == null) throw new IOException(Strings.ErrorBusy);
            Output.WriteLine(hello);
            string line;
            while ((line = input.Next().GetAwaiter().GetResult()) != null)
            {
                if (input.TooLong)
                {
                    Output.WriteLine(Link.Encode(new { ok = false, code = "request_too_large", error = Strings.ErrorLength }));
                    continue;
                }
                writer.WriteLine(line);
                string response = reader.ReadLine();
                if (response == null) throw new IOException(Strings.ErrorClosed);
                Output.WriteLine(response);
            }
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (Help.Show(args, Output)) return 0;
            if (args[0] == "schema")
            {
                Help.Schema(args, Output);
                return 0;
            }
            Session.SetProcessDPIAware();
            string command = string.Join(" ", args);
            int target;
            if (args[0] == "mcp")
            {
                McpServer.Run(args, Output);
                return 0;
            }
            if (args.Length == 2 && args[0] == "logoff" && int.TryParse(args[1], out target))
            {
                Session.LogOffDisconnectedChild(target);
                Output.WriteLine(Link.Encode(new { ok = true, loggedOff = target }));
                return 0;
            }
            switch (command)
            {
                case "status": break;
                case "attach": Attach(); return 0;
                case "enable": Session.Enabled = true; break;
                case "disable":
                    if (Session.Child != -1) throw new InvalidOperationException(Strings.ErrorDisable);
                    Session.Enabled = false;
                    break;
                case "serve": case "serve --resume":
                case "serve --ask-once": case "serve --resume --ask-once": case "serve --ask-once --resume":
                    Serve(Array.IndexOf(args, "--resume") >= 0, Array.IndexOf(args, "--ask-once") >= 0);
                    return 0;
                default: return Commands.Run(args, Output);
            }
            int? childState;
            int child = Session.ReadChild(out childState);
            Output.WriteLine(Link.Encode(new { ok = true, session = Session.Current, enabled = Session.Enabled, child, childState }));
            return 0;
        }
        catch (Exception e)
        {
            string topic = args.Length > 0 && Catalog.All.ContainsKey(args[0]) ? " " + args[0] + " --help" : "";
            string code = e is ArgumentException || e is FormatException || e is OverflowException
                ? "invalid_argument" : "local_error";
            using (var error = new StreamWriter(Console.OpenStandardError(),
                Console.IsErrorRedirected ? Link.Utf8 : Console.OutputEncoding))
                error.WriteLine(Link.Encode(new { ok = false, code, error = e.Message, help = "AgentDesktop" + topic }));
            return 1;
        }
    }
}
