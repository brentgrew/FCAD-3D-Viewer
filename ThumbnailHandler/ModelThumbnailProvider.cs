using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace FCAD3DViewer.ThumbnailHandler;

public enum WTS_ALPHATYPE : uint
{
    WTSAT_UNKNOWN = 0,
    WTSAT_RGB = 1,
    WTSAT_ARGB = 2
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("B824B49D-22AC-4161-AC8A-9916E8FA3F7F")]
public interface IInitializeWithStream
{
    void Initialize(IStream pstream, uint grfMode);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("B7D14566-0509-4CCE-A71F-0A554233BD9B")]
public interface IInitializeWithFile
{
    void Initialize([MarshalAs(UnmanagedType.LPWStr)] string pszFilePath, uint grfMode);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("E357FCCD-A995-4576-B01F-234630154E96")]
public interface IThumbnailProvider
{
    void GetThumbnail(uint cx, out IntPtr phbmp, out WTS_ALPHATYPE pdwAlpha);
}

[ComVisible(true)]
[Guid(ClsidString)]
[ClassInterface(ClassInterfaceType.None)]
public sealed class ModelThumbnailProvider : IInitializeWithStream, IInitializeWithFile, IThumbnailProvider
{
    public const string ClsidString = "A47E5C8B-9F2D-4C1E-8B3A-6D1F2E4C9A71";
    private const long MaxFileBytes = 32L * 1024 * 1024; // Keep folder browsing separate from full preview loads

    private byte[]? _data;
    private string? _extensionHint;

    public void Initialize(IStream pstream, uint grfMode)
    {
        try
        {
            pstream.Stat(out STATSTG stat, 1 /* STATFLAG_NONAME */);
            long size = stat.cbSize;
            if (size <= 0 || size > MaxFileBytes)
                return;

            var buffer = new byte[size];
            int totalRead = 0;
            IntPtr bytesReadPtr = Marshal.AllocCoTaskMem(sizeof(int));
            try
            {
                byte[] chunk = new byte[Math.Min(65536, (int)size)];
                while (totalRead < buffer.Length)
                {
                    int toRead = Math.Min(chunk.Length, buffer.Length - totalRead);
                    pstream.Read(chunk, toRead, bytesReadPtr);
                    int read = Marshal.ReadInt32(bytesReadPtr);
                    if (read <= 0) break;
                    Buffer.BlockCopy(chunk, 0, buffer, totalRead, read);
                    totalRead += read;
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(bytesReadPtr);
            }

            if (totalRead == buffer.Length)
                _data = buffer;
            else if (totalRead > 0)
                _data = buffer.AsSpan(0, totalRead).ToArray();
        }
        catch
        {
            _data = null;
        }
    }

    public void Initialize(string pszFilePath, uint grfMode)
    {
        try
        {
            if (string.IsNullOrEmpty(pszFilePath) || !File.Exists(pszFilePath))
                return;
            var fi = new FileInfo(pszFilePath);
            if (fi.Length <= 0 || fi.Length > MaxFileBytes)
                return;
            _extensionHint = fi.Extension;
            _data = File.ReadAllBytes(pszFilePath);
        }
        catch
        {
            _data = null;
        }
    }

    public void GetThumbnail(uint cx, out IntPtr phbmp, out WTS_ALPHATYPE pdwAlpha)
    {
        phbmp = IntPtr.Zero;
        pdwAlpha = WTS_ALPHATYPE.WTSAT_UNKNOWN;

        byte[]? data = _data;
        if (data is null || data.Length == 0)
            Marshal.ThrowExceptionForHR(unchecked((int)0x80004005)); // E_FAIL

        try
        {
            int size = (int)Math.Clamp(cx, 32, 256);
            // Sample large binary STL files before expanding triangles into vertex buffers.
            if (data!.Length > 84 + 50000 * 50 && BitConverter.ToUInt32(data,80) * 50L + 84 == data.Length)
            {
                var sample = new byte[84 + 50000 * 50];
                Buffer.BlockCopy(data,0,sample,0,80);
                BitConverter.TryWriteBytes(sample.AsSpan(80),50000);
                int count = (data.Length - 84) / 50;
                for (int i=0; i<50000; i++)
                    Buffer.BlockCopy(data,84+(int)((long)i*count/50000)*50,sample,84+i*50,50);
                data = sample;
            }
            var (mesh, isZUp) = StreamModelLoader.LoadFromBytes(data!, _extensionHint);
            if (mesh.TriangleCount == 0)
                Marshal.ThrowExceptionForHR(unchecked((int)0x80004005));

            byte[] bgra = SoftwareRenderer.RenderBgra(mesh, isZUp, size);
            phbmp = CreateArgbBitmap(size, size, bgra);
            if (phbmp == IntPtr.Zero)
                Marshal.ThrowExceptionForHR(unchecked((int)0x80004005));

            pdwAlpha = WTS_ALPHATYPE.WTSAT_ARGB;
        }
        catch (TimeoutException)
        {
            // Let the shell display the registered file icon instead of blocking.
            Marshal.ThrowExceptionForHR(unchecked((int)0x80004005));
        }
        finally
        {
            // Release memory immediately after rendering
            _data = null;
        }
    }

    private static unsafe IntPtr CreateArgbBitmap(int width, int height, byte[] bgra)
    {
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height, // Negative = top-down DIB
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0 // BI_RGB
        };

        IntPtr hbmp = CreateDIBSection(IntPtr.Zero, ref bmi, 0 /* DIB_RGB_COLORS */, out IntPtr bits, IntPtr.Zero, 0);
        if (hbmp == IntPtr.Zero || bits == IntPtr.Zero)
            return IntPtr.Zero;

        Marshal.Copy(bgra, 0, bits, bgra.Length);
        return hbmp;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(
        IntPtr hdc,
        ref BITMAPINFOHEADER pbmi,
        uint usage,
        out IntPtr ppvBits,
        IntPtr hSection,
        uint offset);
}
