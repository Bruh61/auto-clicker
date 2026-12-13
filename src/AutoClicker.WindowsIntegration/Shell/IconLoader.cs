using System.Buffers.Binary;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Shell;

/// <summary>Creates a native HICON from the bytes of an .ico file (PNG or BMP entries).</summary>
public static unsafe class IconLoader
{
    private const int SM_CXSMICON = 49;

    public static int SmallIconSize => Math.Max(16, GetSystemMetrics(SM_CXSMICON));

    /// <returns>An HICON the caller must free with <see cref="Destroy"/>; 0 on failure.</returns>
    public static nint FromIco(ReadOnlySpan<byte> ico, int desiredSize)
    {
        if (ico.Length < 6) return 0;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(ico[4..]);
        int bestOffset = -1, bestLength = 0, bestSize = 0;
        for (var i = 0; i < count; i++)
        {
            var entry = ico.Slice(6 + i * 16, 16);
            var size = entry[0] == 0 ? 256 : entry[0];
            var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            var offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            if (offset < 0 || length <= 0 || offset + length > ico.Length) continue;

            // Prefer the smallest image that is at least the desired size, else the largest one.
            var better = bestOffset < 0
                         || (size >= desiredSize && (bestSize < desiredSize || size < bestSize))
                         || (size < desiredSize && bestSize < desiredSize && size > bestSize);
            if (better)
            {
                bestOffset = offset;
                bestLength = length;
                bestSize = size;
            }
        }

        if (bestOffset < 0) return 0;
        fixed (byte* p = ico.Slice(bestOffset, bestLength))
        {
            return CreateIconFromResourceEx(p, (uint)bestLength, true, 0x00030000, desiredSize, desiredSize, 0);
        }
    }

    public static void Destroy(nint icon)
    {
        if (icon != 0) DestroyIcon(icon);
    }
}
