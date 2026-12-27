using System.Runtime.InteropServices.ComTypes;

namespace FCAD3DViewer.ThumbnailHandler;

// Two sequential passes, with bounded memory even for multi-million facet STLs.
internal sealed class StlBlocks
{
    private const int Facets = 16384;
    private readonly FileStream? file;
    private readonly IStream? stream;
    private readonly long started = Environment.TickCount64;
    private int loaded = -1;
    public byte[] Buffer { get; } = new byte[50 * Facets];
    public int ColorHeader { get; }
    public System.Numerics.Vector3? ObjectColor { get; }
    public int Count { get; }

    public StlBlocks(FileStream? file, IStream? stream)
    {
        this.file = file;
        this.stream = stream;
        long length;
        if (file != null) length = file.Length;
        else { stream!.Stat(out var stat, 1); length = stat.cbSize; }
        Read(0, 84);
        ColorHeader = Buffer.AsSpan(0, 80).IndexOf("COLOR="u8);
        if (ColorHeader is >= 0 and <= 70)
            ObjectColor = new System.Numerics.Vector3(Buffer[ColorHeader+6], Buffer[ColorHeader+7], Buffer[ColorHeader+8]) / 255f;
        Count = BitConverter.ToInt32(Buffer, 80);
        if (Count <= 0 || Count > 40000000 || 84 + Count * 50L != length)
            throw new InvalidDataException("Unsupported large model.");
    }

    public int Offset(int triangle)
    {
        int block = triangle / Facets;
        if (block != loaded)
        {
            if (Environment.TickCount64 - started > 4000) throw new TimeoutException();
            int first = block * Facets;
            Read(84 + first * 50L, Math.Min(Count - first, Facets) * 50);
            loaded = block;
        }
        return 12 + (triangle % Facets) * 50;
    }

    private unsafe void Read(long position, int size)
    {
        if (file != null)
        {
            file.Position = position;
            file.ReadExactly(Buffer, 0, size);
            return;
        }
        stream!.Seek(position, 0, IntPtr.Zero);
        int read = 0;
        stream.Read(Buffer, size, (IntPtr)(&read));
        if (read != size) throw new EndOfStreamException();
    }
}
