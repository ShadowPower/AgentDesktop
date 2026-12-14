using System;
using System.IO;
using System.IO.Pipes;
using System.Threading.Tasks;

// One frame in flight at a time. The receiver consumes the buffer before requesting another.
internal sealed class PreviewChannel : IDisposable
{
    private readonly NamedPipeServerStream pipe;
    private byte[] pixels;
    public readonly string Name = "AgentDesktop-Frames-" + Guid.NewGuid().ToString("N");
    public int Width { get; private set; }
    public int Height { get; private set; }
    public volatile bool Ready;
    public PreviewChannel(string existing = null)
    {
        if (existing != null) Name = existing;
        pipe = Link.CreatePipe(Name);
    }
    public async void Start(int child)
    {
        try
        {
            await pipe.WaitForConnectionAsync().ConfigureAwait(false);
            Link.VerifyPeer(pipe, child, true);
            var reader = new BinaryReader(pipe);
            Width = reader.ReadInt32();
            Height = reader.ReadInt32();
            if (Width < 1 || Height < 1 || Width > 4096 || Height > 4096) throw new InvalidDataException();
            pixels = new byte[checked(Width * Height * 4 + 1)];
            Ready = true;
        }
        catch (Exception) { Dispose(); }
    }
    public async Task<byte[]> Read()
    {
        // If the frame producer stops responding, the next refresh can use
        // individual captures on the command channel.
        using (var watchdog = new System.Threading.Timer(_ => Dispose(), null, 5000, -1))
        try
        {
            pipe.WriteByte(1);
            int count = 0;
            while (count < pixels.Length)
            {
                int n = await pipe.ReadAsync(pixels, count, pixels.Length - count).ConfigureAwait(false);
                if (n == 0) throw new EndOfStreamException();
                count += n;
            }
            return pixels;
        }
        catch { Dispose(); throw; }
    }
    public void Dispose() { Ready = false; pipe.Dispose(); }
}
