using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace RefScrn.Services
{
    public static class ScreenCaptureService
    {
        public static (BitmapSource, System.Drawing.Rectangle) CaptureScreenUnderMouse()
        {
            // 1. Get current mouse position (Logic/System coordinates)
            var cursor = System.Windows.Forms.Cursor.Position;
            
            // 2. Find the monitor handle from this point
            IntPtr hMonitor = NativeMethods.MonitorFromPoint(cursor, NativeMethods.MONITOR_DEFAULTTONEAREST);
            
            // 3. Get Physical Monitor Information
            NativeMethods.MONITORINFO mi = new NativeMethods.MONITORINFO();
            mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(mi);
            
            if (NativeMethods.GetMonitorInfo(hMonitor, ref mi))
            {
                // Physical bounds of the monitor
                int width = mi.rcMonitor.Width;
                int height = mi.rcMonitor.Height;
                int left = mi.rcMonitor.Left;
                int top = mi.rcMonitor.Top;

                LogService.Info($"Capturing Screen: Physical Resolution {width}x{height} at ({left},{top})");

                using (Bitmap bmp = new Bitmap(width, height))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        // Copy pixels directly using physical coordinates
                        g.CopyFromScreen(left, top, 0, 0, bmp.Size, CopyPixelOperation.SourceCopy);
                    }

                    // For the return rectangle, we still provide the physical bounds.
                    // The OverlayWindow will handle the conversion back to WPF units using its DPI scaling logic.
                    return (BitmapToBitmapSource(bmp), new System.Drawing.Rectangle(left, top, width, height));
                }
            }

            // Fallback (older logic) if Win32 failed
            var screen = System.Windows.Forms.Screen.FromPoint(cursor);
            var bounds = screen.Bounds;
            using (Bitmap bmp = new Bitmap(bounds.Width, bounds.Height))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bmp.Size, CopyPixelOperation.SourceCopy);
                }
                return (BitmapToBitmapSource(bmp), bounds);
            }
        }

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObject);

        public static System.Collections.Generic.List<System.Drawing.Rectangle> GetVisibleWindowBoundsOnMonitor(System.Drawing.Rectangle monitorBounds)
        {
            var results = new System.Collections.Generic.List<System.Drawing.Rectangle>();
            var seen = new System.Collections.Generic.HashSet<System.Drawing.Rectangle>();
            uint currentPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            var classNameSb = new System.Text.StringBuilder(128);
            int rectSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.RECT>();

            NativeMethods.EnumWindows((hWnd, lParam) =>
            {
                if (!NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd))
                    return true;

                NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
                if (pid == currentPid)
                    return true;

                if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return true;

                classNameSb.Clear();
                int len = NativeMethods.GetClassName(hWnd, classNameSb, classNameSb.Capacity);
                string className = len > 0 ? classNameSb.ToString() : string.Empty;
                if (className == "Progman" ||
                    className == "WorkerW" ||
                    className == "EdgeUiInputTopWndClass" ||
                    className == "Shell_InputSwitchTopLevelWindow" ||
                    className == "Windows.UI.Core.CoreWindow")
                {
                    return true;
                }

                long exStyle = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GWL_EXSTYLE);
                if ((exStyle & NativeMethods.WS_EX_TRANSPARENT) != 0 && (exStyle & NativeMethods.WS_EX_LAYERED) != 0)
                    return true;

                if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0 &&
                    className != "Shell_TrayWnd" &&
                    className != "Shell_SecondaryTrayWnd")
                {
                    return true;
                }

                if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out NativeMethods.RECT rect, rectSize) != 0)
                {
                    if (!NativeMethods.GetWindowRect(hWnd, out rect))
                        return true;
                }

                var winRect = new System.Drawing.Rectangle(rect.Left, rect.Top, rect.Width, rect.Height);
                var clipped = System.Drawing.Rectangle.Intersect(winRect, monitorBounds);
                if (clipped.Width < 30 || clipped.Height < 30)
                    return true;

                if (seen.Add(clipped))
                    results.Add(clipped);

                return true;
            }, IntPtr.Zero);

            LogService.Info($"Detected {results.Count} visible windows on monitor");
            return results;
        }

        private static BitmapSource BitmapToBitmapSource(Bitmap bitmap)
        {
            IntPtr hBitmap = bitmap.GetHbitmap();
            try
            {
                var bs = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                bs.Freeze();
                return bs;
            }
            finally
            {
                DeleteObject(hBitmap);
            }
        }
    }
}
