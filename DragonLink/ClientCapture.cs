using System;
using System.Runtime.InteropServices;

// Use on a single thread. The caller's guard checks game identity, focus and stop.
// Grab returns a borrowed, top-down BGRX buffer. Never queue or retain the array.
internal sealed class ClientCapture : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct Point { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Rect Bounds,Work; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, Bits;
        public uint Compression, ImageSize;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ColorsUsed, ColorsImportant;
    }

    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd,ref Point p);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd,uint flags);
    [DllImport("user32.dll",EntryPoint="GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr h,ref MonitorInfo info);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader info,
        uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h,
        IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();

    const uint SrcCopy = 0x00CC0020;
    readonly IntPtr window;
    readonly Action guard;
    readonly byte[] pixels;
    Point origin;
    IntPtr memory, bitmap, previous, bits;
    public int Width { get; private set; }
    public int Height { get; private set; }

    // Call before any window APIs in the vision process, so client units are pixels.
    public static void EnableDpiAwareness()
    {
        try {
            SetProcessDpiAwarenessContext(new IntPtr(-4)); // PER_MONITOR_AWARE_V2
            // A manifest may already have set the process mode. Check the effective one.
            if(GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext()) != 2)
                throw new InvalidOperationException("CAPTURE_DPI_UNAVAILABLE");
        } catch(EntryPointNotFoundException) {
            throw new PlatformNotSupportedException("CAPTURE_DPI_UNAVAILABLE");
        }
    }

    Rect CheckWindow()
    {
        guard();
        Rect rect;
        if(!IsWindowVisible(window) || IsIconic(window) || !GetClientRect(window, out rect))
            throw new OperationCanceledException("CAPTURE_WINDOW_UNAVAILABLE");
        if(rect.Left != 0 || rect.Top != 0 || rect.Right < 960 || rect.Bottom < 540 ||
            rect.Right > 4096 || rect.Bottom > 2304)
            throw new InvalidOperationException("CAPTURE_UNSUPPORTED_SIZE");
        if(Width != 0 && (rect.Right != Width || rect.Bottom != Height))
            throw new OperationCanceledException("CAPTURE_WINDOW_RESIZED");
        var point=new Point();
        var monitor=new MonitorInfo { Size=Marshal.SizeOf(typeof(MonitorInfo)) };
        if(!ClientToScreen(window,ref point) || !GetMonitorInfo(MonitorFromWindow(window,0),ref monitor) ||
           point.X<monitor.Bounds.Left || point.Y<monitor.Bounds.Top ||
           point.X+rect.Right>monitor.Bounds.Right || point.Y+rect.Bottom>monitor.Bounds.Bottom)
            throw new OperationCanceledException("CAPTURE_CLIPPED");
        if(Width!=0 && (point.X!=origin.X || point.Y!=origin.Y))
            throw new OperationCanceledException("CAPTURE_WINDOW_MOVED");
        origin=point;
        return rect;
    }

    public ClientCapture(IntPtr hwnd, Action guard)
    {
        // A specific foreground game window is required even for a clipped blit.
        if(hwnd == IntPtr.Zero) throw new ArgumentException("CAPTURE_WINDOW_REQUIRED");
        if(guard == null) throw new ArgumentNullException("guard");
        window = hwnd;
        this.guard = guard;
        Rect rect = CheckWindow();
        Width = rect.Right;
        Height = rect.Bottom;
        pixels = new byte[checked(Width * Height * 4)];
        var info = new BitmapHeader {
            Size = (uint)Marshal.SizeOf(typeof(BitmapHeader)), Width = Width,
            Height = -Height, Planes = 1, Bits = 32
        };
        IntPtr source = GetDC(window);
        if(source == IntPtr.Zero) throw new InvalidOperationException("CAPTURE_NO_CLIENT_DC");
        try {
            memory = CreateCompatibleDC(source);
            if(memory == IntPtr.Zero) throw new InvalidOperationException("CAPTURE_MEMORY_DC");
            bitmap = CreateDIBSection(source, ref info, 0, out bits, IntPtr.Zero, 0);
            if(bitmap == IntPtr.Zero || bits == IntPtr.Zero)
                throw new InvalidOperationException("CAPTURE_BITMAP");
            previous = SelectObject(memory, bitmap);
            if(previous == IntPtr.Zero || previous == new IntPtr(-1))
                throw new InvalidOperationException("CAPTURE_SELECTION");
        } catch {
            Dispose();
            throw;
        } finally {
            ReleaseDC(window, source);
        }
    }

    public byte[] Grab()
    {
        if(memory == IntPtr.Zero) throw new ObjectDisposedException("ClientCapture");
        CheckWindow();
        // A DirectX window DC may return an old frame after a scene change.
        // Read only the visible, verified client rectangle from the display.
        IntPtr source = GetDC(IntPtr.Zero);
        if(source == IntPtr.Zero) throw new InvalidOperationException("CAPTURE_NO_DISPLAY_DC");
        try {
            guard();
            if(!BitBlt(memory, 0, 0, Width, Height, source, origin.X, origin.Y, SrcCopy) || !GdiFlush())
                throw new InvalidOperationException("CAPTURE_BLIT");
        } finally {
            ReleaseDC(IntPtr.Zero, source);
        }
        CheckWindow();
        Marshal.Copy(bits, pixels, 0, pixels.Length);
        guard();
        return pixels;
    }

    public void Dispose()
    {
        if(memory != IntPtr.Zero) {
            if(previous != IntPtr.Zero && previous != new IntPtr(-1)) SelectObject(memory, previous);
            DeleteDC(memory);
            memory = IntPtr.Zero;
        }
        if(bitmap != IntPtr.Zero) {
            DeleteObject(bitmap);
            bitmap = bits = IntPtr.Zero;
        }
        Array.Clear(pixels, 0, pixels.Length);
    }
}
