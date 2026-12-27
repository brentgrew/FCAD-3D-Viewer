using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using FCAD3DViewer.Models;

namespace FCAD3DViewer.ThumbnailHandler;

[StructLayout(LayoutKind.Sequential)]
public struct RECT
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;

    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("8895b1c6-b41f-4c1c-a562-0d564250836f")]
public interface IPreviewHandler
{
    void SetWindow(IntPtr hwnd, ref RECT rect);
    void SetRect(ref RECT rect);
    void DoPreview();
    void Unload();
    void SetFocus();
    void QueryFocus(out IntPtr phwnd);
    [PreserveSig]
    uint TranslateAccelerator(ref MSG pmsg);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("00000114-0000-0000-C000-000000000046")]
public interface IOleWindow
{
    void GetWindow(out IntPtr phwnd);
    void ContextSensitiveHelp([MarshalAs(UnmanagedType.Bool)] bool fEnterMode);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("FC4801A3-2BA9-11CF-A229-00AA003D7352")]
public interface IObjectWithSite
{
    void SetSite([MarshalAs(UnmanagedType.IUnknown)] object? pUnkSite);
    void GetSite(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppvSite);
}

[StructLayout(LayoutKind.Sequential)]
public struct MSG
{
    public IntPtr hwnd;
    public uint message;
    public IntPtr wParam;
    public IntPtr lParam;
    public uint time;
    public int ptX;
    public int ptY;
}

/// <summary>
/// Interactive 3D Preview Handler for Windows Explorer's Preview Pane (Alt+P).
/// All model parsing and software rasterization run off the UI thread so Explorer never freezes.
/// </summary>
[ComVisible(true)]
[Guid(ClsidString)]
[ClassInterface(ClassInterfaceType.None)]
public sealed class ModelPreviewHandler :
    IPreviewHandler,
    IInitializeWithStream,
    IInitializeWithFile,
    IOleWindow,
    IObjectWithSite
{
    public const string ClsidString = "B58F6D9C-1A3E-4B2F-9C4D-7E2F3A5B8C82";
    private const long MaxFileBytes = 80L * 1024 * 1024;
    private const string WindowClassName = "FCAD3DViewerPreviewPaneWnd";
    private const int MaxRenderDim = 960;

    private object? _site;
    private IntPtr _parentHwnd;
    private IntPtr _hwnd;
    private RECT _bounds;

    private byte[]? _rawData;
    private string? _extensionHint;
    private volatile MeshData? _mesh;
    private bool _isZUp;
    private volatile bool _isLoading;
    private volatile bool _loadFailed;

    // Interactive camera state
    private float _yaw = 38f * (MathF.PI / 180f);
    private float _pitch = 26f * (MathF.PI / 180f);
    private float _zoom = 1.0f;
    private float _panX;
    private float _panY;

    // Mouse drag state
    private bool _orbiting;
    private bool _panning;
    private int _lastX;
    private int _lastY;

    // Thread-safe double-buffered rendered frame
    private readonly object _frameLock = new();
    private byte[]? _frameBgra;
    private int _frameW;
    private int _frameH;
    private int _renderVersion;
    private volatile bool _unloaded;

    private static bool _classRegistered;

    public void Initialize(IStream pstream, uint grfMode)
    {
        try
        {
            pstream.Stat(out STATSTG stat, 1);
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

            _rawData = totalRead == buffer.Length ? buffer : buffer.AsSpan(0, totalRead).ToArray();
        }
        catch
        {
            _rawData = null;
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
            _rawData = File.ReadAllBytes(pszFilePath);
        }
        catch
        {
            _rawData = null;
        }
    }

    public void SetWindow(IntPtr hwnd, ref RECT rect)
    {
        _parentHwnd = hwnd;
        _bounds = rect;

        if (_hwnd != IntPtr.Zero)
        {
            SetParent(_hwnd, _parentHwnd);
            MoveWindow(_hwnd, rect.Left, rect.Top, rect.Width, rect.Height, true);
        }
    }

    public void SetRect(ref RECT rect)
    {
        _bounds = rect;
        if (_hwnd != IntPtr.Zero)
        {
            MoveWindow(_hwnd, rect.Left, rect.Top, rect.Width, rect.Height, true);
            RequestAsyncRender();
        }
    }

    public void DoPreview()
    {
        if (_parentHwnd == IntPtr.Zero)
            return;

        _unloaded = false;
        EnsureWindow();
        if (_hwnd != IntPtr.Zero)
        {
            ShowWindow(_hwnd, SW_SHOW);
            InvalidateRect(_hwnd, IntPtr.Zero, false);
        }

        // Load mesh and render first frame on a background thread so Explorer's UI thread NEVER blocks
        byte[]? data = _rawData;
        string? ext = _extensionHint;
        _rawData = null;

        if (_mesh is null && data is not null && data.Length > 0)
        {
            _isLoading = true;
            _loadFailed = false;
            Task.Run(() =>
            {
                try
                {
                    if (_unloaded) return;
                    var (mesh, isZUp) = StreamModelLoader.LoadFromBytes(data, ext);
                    if (_unloaded) return;
                    if (mesh.TriangleCount > 0)
                    {
                        _mesh = mesh;
                        _isZUp = isZUp;
                    }
                    else
                    {
                        _loadFailed = true;
                    }
                }
                catch
                {
                    _loadFailed = true;
                }
                finally
                {
                    _isLoading = false;
                }

                if (!_unloaded)
                    RequestAsyncRender();
            });
        }
        else
        {
            RequestAsyncRender();
        }
    }

    private int _rendering;
    private void RequestAsyncRender()
    {
        if (_unloaded || _hwnd == IntPtr.Zero)
            return;

        MeshData? mesh = _mesh;
        if (mesh is null)
        {
            InvalidateRect(_hwnd, IntPtr.Zero, false);
            return;
        }

        int version = Interlocked.Increment(ref _renderVersion);
        // Keep one render in flight. Mouse moves update the next camera pose.
        if (Interlocked.Exchange(ref _rendering, 1) != 0) return;
        int w = Math.Max(32, _bounds.Width);
        int h = Math.Max(32, _bounds.Height);

        // Limit the frame buffer when the pane is maximized
        if (w > MaxRenderDim || h > MaxRenderDim)
        {
            float s = Math.Min((float)MaxRenderDim / w, (float)MaxRenderDim / h);
            w = Math.Max(32, (int)(w * s));
            h = Math.Max(32, (int)(h * s));
        }

        float yaw = _yaw, pitch = _pitch, zoom = _zoom, panX = _panX, panY = _panY;
        bool isZUp = _isZUp;
        IntPtr targetHwnd = _hwnd;

        Task.Run(() =>
        {
            try
            {
                if (_unloaded) return;
                byte[] bgra = SoftwareRenderer.RenderViewportBgra(mesh, isZUp, w, h, yaw, pitch, zoom, panX, panY);
                if (_unloaded) return;

                lock (_frameLock)
                {
                    _frameBgra = bgra;
                    _frameW = w;
                    _frameH = h;
                }

                if (!_unloaded && targetHwnd != IntPtr.Zero)
                    InvalidateRect(targetHwnd, IntPtr.Zero, false);
            }
            catch
            {
                // Ignore transient render errors
            }
            finally
            {
                Interlocked.Exchange(ref _rendering, 0);
                if (!_unloaded && version != Volatile.Read(ref _renderVersion))
                    RequestAsyncRender();
            }
        });
    }

    public void Unload()
    {
        _unloaded = true;
        Interlocked.Increment(ref _renderVersion);
        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
        _mesh = null;
        _rawData = null;
        lock (_frameLock)
        {
            _frameBgra = null;
        }
    }

    public void SetFocus()
    {
        if (_hwnd != IntPtr.Zero)
            Win32SetFocus(_hwnd);
    }

    public void QueryFocus(out IntPtr phwnd) => phwnd = GetFocus();

    public uint TranslateAccelerator(ref MSG pmsg) => 1; // S_FALSE

    public void GetWindow(out IntPtr phwnd) => phwnd = _hwnd;

    public void ContextSensitiveHelp(bool fEnterMode) { }

    public void SetSite(object? pUnkSite) => _site = pUnkSite;

    public void GetSite(ref Guid riid, out object? ppvSite) => ppvSite = _site;

    private void EnsureWindow()
    {
        if (_hwnd != IntPtr.Zero)
            return;

        IntPtr hInstance = GetModuleHandle(null);

        if (!_classRegistered)
        {
            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                style = CS_DBLCLKS | CS_HREDRAW | CS_VREDRAW,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(StaticWndProcDelegate),
                hInstance = hInstance,
                hCursor = LoadCursor(IntPtr.Zero, IDC_ARROW),
                lpszClassName = WindowClassName
            };
            RegisterClassEx(ref wc);
            _classRegistered = true;
        }

        var handle = GCHandle.Alloc(this);
        _hwnd = CreateWindowEx(
            0,
            WindowClassName,
            string.Empty,
            WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS,
            _bounds.Left,
            _bounds.Top,
            Math.Max(1, _bounds.Width),
            Math.Max(1, _bounds.Height),
            _parentHwnd,
            IntPtr.Zero,
            hInstance,
            GCHandle.ToIntPtr(handle));

        if (_hwnd == IntPtr.Zero)
            handle.Free();
    }

    private static readonly WndProcDelegate StaticWndProcDelegate = StaticWndProc;

    private static IntPtr StaticWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_NCCREATE)
        {
            var cs = Marshal.PtrToStructure<CREATESTRUCT>(lParam);
            SetWindowLongPtr(hwnd, GWLP_USERDATA, cs.lpCreateParams);
            return DefWindowProc(hwnd, msg, wParam, lParam);
        }

        IntPtr userData = GetWindowLongPtr(hwnd, GWLP_USERDATA);
        if (userData != IntPtr.Zero)
        {
            var gch = GCHandle.FromIntPtr(userData);
            if (gch.Target is ModelPreviewHandler handler)
            {
                IntPtr res = handler.WndProc(hwnd, msg, wParam, lParam);
                if (msg == WM_NCDESTROY)
                {
                    SetWindowLongPtr(hwnd, GWLP_USERDATA, IntPtr.Zero);
                    gch.Free();
                }
                return res;
            }
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_ERASEBKGND:
                return (IntPtr)1;

            case WM_SIZE:
                RequestAsyncRender();
                return IntPtr.Zero;

            case WM_LBUTTONDOWN:
                Win32SetFocus(hwnd);
                _orbiting = true;
                _lastX = GetX(lParam);
                _lastY = GetY(lParam);
                SetCapture(hwnd);
                return IntPtr.Zero;

            case WM_LBUTTONUP:
                if (_orbiting)
                {
                    _orbiting = false;
                    ReleaseCapture();
                }
                return IntPtr.Zero;

            case WM_RBUTTONDOWN:
                Win32SetFocus(hwnd);
                _panning = true;
                _lastX = GetX(lParam);
                _lastY = GetY(lParam);
                SetCapture(hwnd);
                return IntPtr.Zero;

            case WM_RBUTTONUP:
                if (_panning)
                {
                    _panning = false;
                    ReleaseCapture();
                }
                return IntPtr.Zero;

            case WM_MOUSEMOVE:
                if (_orbiting || _panning)
                {
                    int x = GetX(lParam);
                    int y = GetY(lParam);
                    int dx = x - _lastX;
                    int dy = y - _lastY;
                    _lastX = x;
                    _lastY = y;

                    if (_orbiting)
                    {
                        _yaw += dx * 0.012f;
                        _pitch = Math.Clamp(_pitch + dy * 0.012f, -1.50f, 1.50f);
                    }
                    else if (_panning)
                    {
                        _panX += dx;
                        _panY += dy;
                    }

                    RequestAsyncRender();
                }
                return IntPtr.Zero;

            case WM_MOUSEWHEEL:
                {
                    short delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
                    float factor = delta > 0 ? 1.15f : (1f / 1.15f);
                    _zoom = Math.Clamp(_zoom * factor, 0.25f, 8.0f);
                    RequestAsyncRender();
                    return IntPtr.Zero;
                }

            case WM_LBUTTONDBLCLK:
                _yaw = 38f * (MathF.PI / 180f);
                _pitch = 26f * (MathF.PI / 180f);
                _zoom = 1.0f;
                _panX = 0f;
                _panY = 0f;
                RequestAsyncRender();
                return IntPtr.Zero;

            case WM_PAINT:
                OnPaint(hwnd);
                return IntPtr.Zero;
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void OnPaint(IntPtr hwnd)
    {
        IntPtr hdc = BeginPaint(hwnd, out PAINTSTRUCT ps);
        try
        {
            GetClientRect(hwnd, out RECT rc);
            int w = Math.Max(1, rc.Width);
            int h = Math.Max(1, rc.Height);

            byte[]? frame;
            int fw, fh;
            lock (_frameLock)
            {
                frame = _frameBgra;
                fw = _frameW;
                fh = _frameH;
            }

            if (frame is not null && fw > 0 && fh > 0)
            {
                var bmi = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = fw,
                    biHeight = -fh,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                };

                SetStretchBltMode(hdc, HALFTONE);
                StretchDIBits(
                    hdc,
                    0, 0, w, h,
                    0, 0, fw, fh,
                    frame,
                    ref bmi,
                    0,
                    SRCCOPY);

                SetBkMode(hdc, TRANSPARENT);
                SetTextColor(hdc, 0x00A8A098);
                var hintRect = new RECT { Left = 8, Top = Math.Max(0, h - 24), Right = w - 8, Bottom = h - 4 };
                DrawTextW(hdc, "Drag to orbit  ·  Scroll to zoom  ·  Right-drag to pan  ·  Double-click to reset", -1, ref hintRect, DT_CENTER | DT_SINGLELINE | DT_VCENTER);
            }
            else
            {
                IntPtr brush = CreateSolidBrush(0x002B2521);
                FillRect(hdc, ref rc, brush);
                DeleteObject(brush);

                SetBkMode(hdc, TRANSPARENT);
                SetTextColor(hdc, 0x00C8C0B8);
                string msg = _loadFailed ? "Unable to preview this 3D model." : "Loading 3D preview...";
                DrawTextW(hdc, msg, -1, ref rc, DT_CENTER | DT_SINGLELINE | DT_VCENTER);
            }
        }
        finally
        {
            EndPaint(hwnd, ref ps);
        }
    }

    private static int GetX(IntPtr lParam) => (short)(lParam.ToInt64() & 0xFFFF);
    private static int GetY(IntPtr lParam) => (short)((lParam.ToInt64() >> 16) & 0xFFFF);

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const uint WS_CHILD = 0x40000000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_CLIPSIBLINGS = 0x04000000;
    private const uint CS_VREDRAW = 0x0001;
    private const uint CS_HREDRAW = 0x0002;
    private const uint CS_DBLCLKS = 0x0008;
    private const int SW_SHOW = 5;
    private const int GWLP_USERDATA = -21;
    private const int IDC_ARROW = 32512;
    private const uint SRCCOPY = 0x00CC0020;
    private const int TRANSPARENT = 1;
    private const int HALFTONE = 4;
    private const uint DT_CENTER = 0x00000001;
    private const uint DT_VCENTER = 0x00000004;
    private const uint DT_SINGLELINE = 0x00000020;

    private const uint WM_NCCREATE = 0x0081;
    private const uint WM_NCDESTROY = 0x0082;
    private const uint WM_SIZE = 0x0005;
    private const uint WM_PAINT = 0x000F;
    private const uint WM_ERASEBKGND = 0x0014;
    private const uint WM_MOUSEMOVE = 0x0200;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_RBUTTONDOWN = 0x0204;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_MOUSEWHEEL = 0x020A;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CREATESTRUCT
    {
        public IntPtr lpCreateParams;
        public IntPtr hInstance;
        public IntPtr hMenu;
        public IntPtr hwndParent;
        public int cy;
        public int cx;
        public int y;
        public int x;
        public int style;
        public IntPtr lpszName;
        public IntPtr lpszClass;
        public uint dwExStyle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public IntPtr hdc;
        public bool fErase;
        public RECT rcPaint;
        public bool fRestore;
        public bool fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] rgbReserved;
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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll")]
    private static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr hInstance, int lpCursorName);

    [DllImport("user32.dll", EntryPoint = "SetFocus")]
    private static extern IntPtr Win32SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();

    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hwnd, out PAINTSTRUCT lpPaint);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DrawTextW(IntPtr hdc, string lpchText, int cchText, ref RECT lprc, uint format);

    [DllImport("user32.dll")]
    private static extern int FillRect(IntPtr hDC, ref RECT lprc, IntPtr hbr);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateSolidBrush(uint crColor);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern int SetBkMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    private static extern uint SetTextColor(IntPtr hdc, uint color);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    private static extern int StretchDIBits(
        IntPtr hdc, int xDest, int yDest, int destWidth, int destHeight,
        int xSrc, int ySrc, int srcWidth, int srcHeight,
        byte[] lpBits, ref BITMAPINFOHEADER lpbmi, uint iUsage, uint rop);
}
