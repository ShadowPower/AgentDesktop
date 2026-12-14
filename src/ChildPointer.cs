using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

internal static class ChildPointer
{
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int size, flags;
        public IntPtr cursor;
        public Point position;
    }

    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
    private static readonly Dictionary<IntPtr, PointerShape> Stock = LoadStock();

    private static Dictionary<IntPtr, PointerShape> LoadStock()
    {
        var result = new Dictionary<IntPtr, PointerShape>();
        // IDC_* system resources. Neither LoadCursor nor GetCursorInfo transfers ownership.
        var ids = new Dictionary<int, PointerShape> {
            { 32512, PointerShape.Arrow }, { 32513, PointerShape.Text }, { 32514, PointerShape.Wait },
            { 32515, PointerShape.Cross }, { 32516, PointerShape.Up }, { 32642, PointerShape.DiagonalNW },
            { 32643, PointerShape.DiagonalNE }, { 32644, PointerShape.Horizontal }, { 32645, PointerShape.Vertical },
            { 32646, PointerShape.Move }, { 32648, PointerShape.No }, { 32649, PointerShape.Hand },
            { 32650, PointerShape.Busy }, { 32651, PointerShape.Help }
        };
        foreach (var entry in ids)
        {
            IntPtr handle = LoadCursor(IntPtr.Zero, new IntPtr(entry.Key));
            if (handle != IntPtr.Zero) result[handle] = entry.Value;
        }
        return result;
    }

    // Do not transfer native handles or draw remote cursors into captured frames.
    // A hidden or custom guest cursor still gets a visible host pointer.
    public static PointerShape Read()
    {
        var info = new CursorInfo { size = Marshal.SizeOf(typeof(CursorInfo)) };
        PointerShape shape;
        return GetCursorInfo(ref info) && (info.flags & 1) != 0 && Stock.TryGetValue(info.cursor, out shape)
            ? shape : PointerShape.Arrow;
    }
}
