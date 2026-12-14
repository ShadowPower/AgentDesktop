using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;

// Binary preview stream. Commands use a different pipe, so dragging never waits for a frame.
internal static class FrameStream
{
    public static void Run(string name, int parent)
    {
        try
        {
            using (var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
                PipeOptions.None, TokenImpersonationLevel.Identification))
            {
                pipe.Connect(15000);
                Link.VerifyPeer(pipe, parent, false);
                var size = Screen.PrimaryScreen.Bounds.Size;
                var rect = new Rectangle(Point.Empty, size);
                // Keep cursor metadata and pixels in one write to the pipe.
                byte[] pixels = new byte[checked(size.Width * size.Height * 4 + 1)];
                using (var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb))
                using (var writer = new BinaryWriter(pipe))
                {
                    writer.Write(size.Width);
                    writer.Write(size.Height);
                    while (pipe.ReadByte() == 1 && Session.State(Session.Current) == 0 &&
                        Session.Current != Session.WTSGetActiveConsoleSessionId())
                    {
                        if (size != Screen.PrimaryScreen.Bounds.Size) return;
                        Worker.CopyPixels(bitmap);
                        pixels[pixels.Length - 1] = (byte)ChildPointer.Read();
                        var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                        try { Marshal.Copy(data.Scan0, pixels, 0, pixels.Length - 1); }
                        finally { bitmap.UnlockBits(data); }
                        pipe.Write(pixels, 0, pixels.Length);
                    }
                }
            }
        }
        catch (Exception) { } // The GUI falls back to individual captures on disconnect.
    }
}
