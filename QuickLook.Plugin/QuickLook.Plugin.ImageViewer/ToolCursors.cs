using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace QuickLook.Plugin.ImageViewer;

/// <summary>
/// The ACDSee style magnifier pointer. The cursor ships as an embedded .cur so it keeps the
/// classic black ring with a light outline and reads well on dark pictures too.
/// </summary>
internal static class ToolCursors
{
    private static Cursor _magnifier;
    private static Cursor _hand;

    public static Cursor Magnifier => _magnifier ??= Load("magnifier.cur") ?? Cursors.Cross;

    /// <summary>
    /// Open palm for the hand tool: the pointing hand made the pan look like a click.
    /// </summary>
    public static Cursor Hand => _hand ??= Load("openhand.cur") ?? Cursors.Hand;

    private static Cursor Load(string fileName)
    {
        try
        {
            byte[] data;

            using (var stream = typeof(ToolCursors).Assembly
                       .GetManifestResourceStream($"QuickLook.Plugin.ImageViewer.Resources.{fileName}"))
            {
                if (stream == null)
                    return null;

                using (var memory = new MemoryStream())
                {
                    stream.CopyTo(memory);
                    data = memory.ToArray();
                }
            }

            // CreateIconFromResourceEx wants a raw RT_CURSOR blob: hotspot + DIB, no .cur header
            var blob = ToResourceBlob(data);
            if (blob == null)
                return null;

            var hCursor = CreateIconFromResourceEx(blob, (uint)blob.Length, false, 0x00030000u, 0, 0, 0);
            if (hCursor == IntPtr.Zero)
                return null;

            // The handle is owned by WPF from here on: it is never released, one cursor per run.
            return CursorInteropHelper.Create(new CursorHandle(hCursor));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Converts a .cur file (ICONDIR + one entry + DIB) into the hotspot + DIB layout that
    /// CreateIconFromResourceEx expects for cursors.
    /// </summary>
    private static byte[] ToResourceBlob(byte[] cur)
    {
        if (cur == null || cur.Length < 22)
            return null;

        var size = BitConverter.ToInt32(cur, 14);
        var offset = BitConverter.ToInt32(cur, 18);

        if (size <= 0 || offset < 0 || offset + size > cur.Length)
            return null;

        var blob = new byte[size + 4];
        Array.Copy(cur, 10, blob, 0, 4); // hotspot x and y
        Array.Copy(cur, offset, blob, 4, size);
        return blob;
    }

    private sealed class CursorHandle : SafeHandle
    {
        public CursorHandle(IntPtr handle) : base(IntPtr.Zero, true)
        {
            SetHandle(handle);
        }

        public override bool IsInvalid => handle == IntPtr.Zero;

        protected override bool ReleaseHandle()
        {
            return true;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateIconFromResourceEx(byte[] presbits, uint dwResSize, bool fIcon,
        uint dwVer, int cxDesired, int cyDesired, uint flags);
}
