using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// Separate the ActiveX STA and the Agent pipe. Credentials are never sent to the worker.
internal sealed class DesktopClient
{
    public static readonly string Program = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AgentDesktop.exe");
    private readonly SemaphoreSlim transaction = new SemaphoreSlim(1, 1);
    private Process process;
    private Task<string> diagnostic;
    private int child;
    private StreamWriter input;
    private NamedPipeServerStream adminEndpoint, userEndpoint;
    private StandardChannel standardChannel;
    private readonly object sync = new object();
    private int generation;
    public PreviewChannel Preview { get; private set; }
    public event Action<string, bool> CommandCompleted;
    public string Resolution = "1280x720";
    public volatile bool Online;
    public bool Exited { get { return process == null || process.HasExited; } }

    public static Dictionary<string, object> Decode(string line)
    {
        var json = new JavaScriptSerializer { MaxJsonLength = 16000000, RecursionLimit = 12 };
        var data = json.Deserialize<Dictionary<string, object>>(line);
        if (data == null) throw new InvalidDataException(Strings.InvalidResponse);
        return data;
    }

    private async Task<string> Receive(Process source, int timeout)
    {
        var read = source.StandardOutput.ReadLineAsync();
        using (var timer = new CancellationTokenSource())
        {
            if (await Task.WhenAny(read, Task.Delay(timeout, timer.Token)).ConfigureAwait(false) != read)
            {
                // Abandon this transport. A late reply must never be returned for the next request.
                try { if (!source.HasExited) source.Kill(); } catch (InvalidOperationException) { }
                throw new TimeoutException(Strings.ErrorTimeout);
            }
            timer.Cancel();
        }
        string line = await read.ConfigureAwait(false);
        if (line != null) return line;
        string detail = null;
        if (diagnostic != null && await Task.WhenAny(diagnostic, Task.Delay(500)).ConfigureAwait(false) == diagnostic)
        {
            string message = await diagnostic.ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(message))
            {
                try
                {
                    object value;
                    if (Decode(message).TryGetValue("error", out value)) detail = value as string;
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
        }
        throw new IOException(detail ?? Strings.ConnectionLost);
    }

    private void AcceptConnection(Dictionary<string, object> data, int expected)
    {
        if (!data.ContainsKey("ready") || !true.Equals(data["ready"]) ||
            (int)data["parent"] != Session.Current) throw new IOException(Strings.ConnectionFailed);
        int next = (int)data["child"];
        if (next <= 0 || next == Session.Current || (expected > 0 && expected != next) ||
            next != Session.Child || Session.State(next) != 0) throw new IOException(Strings.ErrorChanged);
        child = next;
        Online = true;
        Preview.Start(child);
        SetEndpoint(true);
    }

    public async Task Start(System.Security.SecureString password)
    {
        var start = new ProcessStartInfo(Program, "serve --resume") {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, StandardOutputEncoding = Link.Utf8,
            RedirectStandardError = true, StandardErrorEncoding = Link.Utf8
        };
        Preview = new PreviewChannel();
        start.EnvironmentVariables["WAD_SIZE"] = Resolution;
        start.EnvironmentVariables["WAD_PREVIEW"] = Preview.Name;
        Process source;
        using (var login = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable))
        {
            start.EnvironmentVariables["WAD_LOGIN_HANDLE"] = login.GetClientHandleAsString();
            source = process = Process.Start(start);
            diagnostic = source.StandardError.ReadToEndAsync();
            login.DisposeLocalCopyOfClientHandle();
            Login.Send(login, password);
        }
        input = new StreamWriter(source.StandardInput.BaseStream, Link.Utf8) { AutoFlush = true };
        var data = Decode(await Receive(source, 165000));
        if (source != process) throw new IOException(Strings.ConnectionFailed);
        AcceptConnection(data, -1);
    }

    public async Task Reconnect()
    {
        SetEndpoint(false);
        Preview.Dispose();
        Preview = new PreviewChannel(Preview.Name);
        var data = Decode(await Request("{\"op\":\"reconnect\"}", null, 180000));
        AcceptConnection(data, child);
    }

    public async Task<string> Request(string request, int? ticket = null, int timeout = 30000)
    {
        int owner = ticket ?? Volatile.Read(ref generation);
        await transaction.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!Online || owner != Volatile.Read(ref generation))
                throw new IOException(Strings.ConnectionClosed);
            Process source = process;
            await input.WriteLineAsync(request).ConfigureAwait(false);
            return await Receive(source, timeout).ConfigureAwait(false);
        }
        finally { transaction.Release(); }
    }

    private void SetEndpoint(bool enable)
    {
        lock (sync)
        {
            int current = Interlocked.Increment(ref generation);
            if (adminEndpoint != null) adminEndpoint.Dispose();
            if (userEndpoint != null) userEndpoint.Dispose();
            if (standardChannel != null) standardChannel.Dispose();
            adminEndpoint = userEndpoint = null;
            standardChannel = null;
            if (enable && Online)
            {
                var channel = standardChannel = new StandardChannel(child);
                Task.Run(() => Listen(current, null));
                Task.Run(() => Listen(current, channel));
            }
        }
    }

    // The manager, not an attached Agent, owns session lifecycle operations.
    private async Task Listen(int ticket, StandardChannel channel)
    {
        // The listener determines the destination. JSON cannot select the privileged channel.
        bool standard = channel != null;
        while (ticket == Volatile.Read(ref generation))
        {
            try
            {
                NamedPipeServerStream pipe;
                lock (sync)
                {
                    if (ticket != generation) return;
                    pipe = Link.CreatePipe(Link.ManagerPipeFor(standard), standard);
                    if (standard) userEndpoint = pipe;
                    else adminEndpoint = pipe;
                }
                using (pipe)
                {
                    await pipe.WaitForConnectionAsync();
                    Link.VerifyPeer(pipe, Session.Current, true, true, standard);
                    var reader = new RequestLines(new StreamReader(pipe, Link.Utf8));
                    var writer = new StreamWriter(pipe, Link.Utf8) { AutoFlush = true };
                    if (ticket != Volatile.Read(ref generation)) return;
                    int expected = child;
                    if (expected != Session.Child) throw new IOException(Strings.ErrorChanged);
                    await writer.WriteLineAsync(Link.Encode(new { ok = true, ready = true, parent = Session.Current, child = expected }));
                    string line;
                    while ((line = await reader.Next()) != null)
                    {
                        string response;
                        try
                        {
                            if (reader.TooLong)
                            {
                                await writer.WriteLineAsync(Link.Encode(new { ok = false, code = "request_too_large", error = Strings.ErrorLength }));
                                continue;
                            }
                            var command = Decode(line);
                            if (!Catalog.ValidRequest(command)) throw new InvalidDataException();
                            if (ticket != Volatile.Read(ref generation)) return;
                            if (expected != Session.Child || Session.State(expected) != 0)
                                throw new IOException(Strings.ErrorChanged);
                            command["session"] = command.ContainsKey("session") ? command["session"] ?? expected : expected;
                            response = standard
                                ? await channel.Request(Link.Encode(command))
                                : await Request(Link.Encode(command), ticket);
                            if (CommandCompleted != null)
                            {
                                string summary = History.Format(command);
                                CommandCompleted(summary.Substring(0, Math.Min(512, summary.Length)),
                                    response.StartsWith("{\"ok\":true", StringComparison.Ordinal));
                            }
                        }
                        catch (IOException) { throw; }
                        catch (Exception) { response = Link.Encode(new { ok = false, code = "invalid_request", error = Strings.ErrorAgent }); }
                        await writer.WriteLineAsync(response);
                    }
                }
            }
            catch (Exception)
            {
                if (ticket != Volatile.Read(ref generation)) return;
                Thread.Sleep(100); // avoid spinning if pipe creation repeatedly fails
            }
        }
    }

    public async Task Stop()
    {
        Online = false;
        SetEndpoint(false);
        if (Preview != null) Preview.Dispose();
        Wallpaper.PreserveForTransition();
        await transaction.WaitAsync();
        try
        {
            Process source = process;
            process = null;
            if (source == null) return;
            using (source)
            {
                try { if (input != null) input.Close(); } catch (IOException) { }
                input = null;
                diagnostic = null;
                if (!source.HasExited) await Task.Run(() => {
                    try
                    {
                        if (!source.WaitForExit(5000) && !source.HasExited) source.Kill();
                    }
                    catch (InvalidOperationException) { }
                });
            }
        }
        finally { transaction.Release(); }
    }
}
