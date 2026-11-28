using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

namespace QibaiDesktop
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct PointI
        {
            public int X, Y;
            public PointI(int x, int y) { X = x; Y = y; }
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct SizeI { public int Width, Height; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        internal struct Blend { public byte Operation, Flags, Opacity, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct BitmapHeader
        {
            public uint Size;
            public int Width, Height;
            public ushort Planes, BitsPerPixel;
            public uint Compression, ImageSize;
            public int XPelsPerMeter, YPelsPerMeter;
            public uint ColorsUsed, ColorsImportant;
        }
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr screen, ref PointI position,
            ref SizeI size, IntPtr source, ref PointI origin, uint key, ref Blend blend, uint flags);
        [DllImport("gdi32.dll", SetLastError = true)] internal static extern IntPtr CreateCompatibleDC(IntPtr source);
        [DllImport("gdi32.dll", SetLastError = true)] internal static extern IntPtr CreateDIBSection(IntPtr dc,
            ref BitmapHeader info, uint usage, out IntPtr pixels, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] internal static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] internal static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int awareness);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        public static bool EscapeDown() { return GetAsyncKeyState(0x1B) < 0; }
        public static bool PrimaryButtonDown()
        {
            return GetAsyncKeyState(System.Windows.Forms.SystemInformation.MouseButtonsSwapped ? 2 : 1) < 0;
        }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(PointI p, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int mode, out uint x, out uint y);

        public static void EnableDpi()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; }
            catch (EntryPointNotFoundException) { }
            try { if (SetProcessDpiAwareness(2) == 0) return; }
            catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
            SetProcessDPIAware();
        }
        public static int DpiAt(Point point)
        {
            try
            {
                uint x, y;
                if (GetDpiForMonitor(MonitorFromPoint(new PointI(point.X, point.Y), 2), 0, out x, out y) == 0)
                    return Math.Max(72, Math.Min(480, (int)y));
            }
            catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
            return 96;
        }
    }

    sealed class Layer : IDisposable
    {
        IntPtr dc, dib, original, pixels;
        Size size;

        public void Present(IntPtr hwnd, Point at, Pixels frame)
        {
            var wanted = new Size(frame.Width, frame.Height);
            if (size != wanted)
            {
                Dispose();
                dc = Native.CreateCompatibleDC(IntPtr.Zero);
                if (dc == IntPtr.Zero) throw new Win32Exception();
                var header = new Native.BitmapHeader { Size = (uint)Marshal.SizeOf(typeof(Native.BitmapHeader)),
                    Width = wanted.Width, Height = -wanted.Height, Planes = 1, BitsPerPixel = 32 };
                dib = Native.CreateDIBSection(dc, ref header, 0, out pixels, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero) throw new Win32Exception();
                original = Native.SelectObject(dc, dib);
                size = wanted;
            }
            Marshal.Copy(frame.Bgra, 0, pixels, frame.Bgra.Length);
            var coord = new Native.PointI(at.X, at.Y);
            var origin = new Native.PointI(0, 0);
            var extent = new Native.SizeI { Width = size.Width, Height = size.Height };
            var blend = new Native.Blend { Opacity = 255, AlphaFormat = 1 };
            if (!Native.UpdateLayeredWindow(hwnd, IntPtr.Zero, ref coord, ref extent, dc, ref origin, 0, ref blend, 2))
                throw new Win32Exception();
        }
        public void Dispose()
        {
            if (original != IntPtr.Zero) { Native.SelectObject(dc, original); original = IntPtr.Zero; }
            if (dib != IntPtr.Zero) { Native.DeleteObject(dib); dib = IntPtr.Zero; }
            if (dc != IntPtr.Zero) { Native.DeleteDC(dc); dc = IntPtr.Zero; }
            pixels = IntPtr.Zero;
            size = Size.Empty;
        }
    }
}
