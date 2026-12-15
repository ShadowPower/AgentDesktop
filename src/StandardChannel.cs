using System;
using System.IO;
using System.IO.Pipes;
using System.Threading.Tasks;

// Owned by a single standard-user CLI listener for one child connection.
// Keep a separate worker alive across CLI invocations for held keys and UIA IDs.
// Never retry an input or fall back to the elevated preview worker.
internal sealed class StandardChannel : IDisposable
{
    private readonly int child;
    private readonly object sync = new object();
    private NamedPipeServerStream pipe;
    private StreamWriter writer;
    private StreamReader reader;
    private bool disposed;

    public StandardChannel(int child) { this.child = child; }

    private void Connect()
    {
        string name = "AgentDesktop-User-" + Guid.NewGuid().ToString("N");
        NamedPipeServerStream next;
        lock (sync)
        {
            if (disposed || Session.Child != child || Session.State(child) != 0)
                throw new IOException(Strings.ConnectionClosed);
            next = pipe = Link.CreatePipe(name, standardPeer: true);
        }
        var connected = next.WaitForConnectionAsync();
        ChildLauncher.Run(child, name, false, null, delegate {
            if (!connected.Wait(8000)) throw new TimeoutException(Strings.ErrorTimeout);
            Link.VerifyPeer(next, child, true, standardPeer: true);
        });
        reader = new StreamReader(next, Link.Utf8);
        writer = new StreamWriter(next, Link.Utf8) { AutoFlush = true };
    }

    public async Task<string> Request(string command)
    {
        try
        {
            if (writer == null) await Task.Run((Action)Connect).ConfigureAwait(false);
            await writer.WriteLineAsync(command).ConfigureAwait(false);
            Task<string> response = reader.ReadLineAsync();
            using (var timeout = new System.Threading.CancellationTokenSource())
            {
                if (await Task.WhenAny(response, Task.Delay(25000, timeout.Token)).ConfigureAwait(false) != response)
                    throw new TimeoutException(Strings.ErrorTimeout);
                timeout.Cancel();
            }
            string result = await response.ConfigureAwait(false);
            if (result == null) throw new IOException(Strings.ErrorWorkerExit);
            return result;
        }
        catch (Exception e)
        {
            lock (sync)
            {
                if (pipe != null) pipe.Dispose();
                pipe = null;
                writer = null;
                reader = null;
            }
            return Link.Encode(new { ok = false, code = "standard_worker_unavailable", error = e.Message });
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            disposed = true;
            if (pipe != null) pipe.Dispose();
        }
    }
}
