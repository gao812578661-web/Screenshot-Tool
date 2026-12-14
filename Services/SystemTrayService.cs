using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RefScrn.Services
{
    public class SystemTrayService : IDisposable
    {
        private NotifyIcon _notifyIcon;
        private ContextMenuStrip _contextMenu;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        public SystemTrayService(Action onExit, Action onSettings, Action onFullScreenCapture = null, Action onRegionCapture = null)
        {
            _contextMenu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                ShowCheckMargin = false,
                Font = new Font("Microsoft YaHei UI", 10.5f),
                Renderer = new ClearMenuRenderer(),
                Padding = new Padding(4),
                AutoSize = true,
                Margin = new Padding(0)
            };

            if (onRegionCapture != null)
            {
                var regionItem = new ToolStripMenuItem("区域截图");
                regionItem.Click += (s, e) => onRegionCapture();
                _contextMenu.Items.Add(regionItem);
            }

            if (onFullScreenCapture != null)
            {
                var fullScreenItem = new ToolStripMenuItem("全屏截图并保存");
                fullScreenItem.Click += (s, e) => onFullScreenCapture();
                _contextMenu.Items.Add(fullScreenItem);
            }

            if (_contextMenu.Items.Count > 0)
            {
                _contextMenu.Items.Add(new ToolStripSeparator());
            }

            var settingsItem = new ToolStripMenuItem("设置");
            settingsItem.Click += (s, e) => onSettings();
            _contextMenu.Items.Add(settingsItem);

            _contextMenu.Items.Add(new ToolStripSeparator());

            var exitItem = new ToolStripMenuItem("退出程序");
            exitItem.Click += (s, e) => onExit();
            _contextMenu.Items.Add(exitItem);

            _contextMenu.HandleCreated += (s, e) =>
            {
                var handle = _contextMenu.Handle;
                int preference = DWMWCP_ROUND;
                DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
            };

            Icon trayIcon = SystemIcons.Application;
            try
            {
                var uri = new Uri("pack://application:,,,/assets/app_icon.ico", UriKind.Absolute);
                var streamInfo = System.Windows.Application.GetResourceStream(uri);
                if (streamInfo != null)
                {
                    using (streamInfo.Stream)
                    {
                        trayIcon = new Icon(streamInfo.Stream);
                    }
                }
            }
            catch (Exception ex)
            {
                LogService.Error("Failed to load tray icon", ex);
            }

            _notifyIcon = new NotifyIcon
            {
                Icon = trayIcon,
                Visible = true,
                Text = "RefScrn 截图工具",
                ContextMenuStrip = _contextMenu
            };

            if (onRegionCapture != null)
            {
                _notifyIcon.DoubleClick += (s, e) => onRegionCapture();
            }
        }

        public void ShowMessage(string title, string message)
        {
            _notifyIcon?.ShowBalloonTip(3000, title, message, ToolTipIcon.Info);
        }

        public void Dispose()
        {
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                _notifyIcon = null;
            }
            if (_contextMenu != null)
            {
                _contextMenu.Dispose();
                _contextMenu = null;
            }
        }
    }

    public class ClearMenuRenderer : ToolStripRenderer
    {
        private static bool IsDark => ThemeManager.IsDarkActive;
        private static Color BgColor => IsDark ? Color.FromArgb(34, 35, 40) : Color.White;
        private static Color BorderColor => IsDark ? Color.FromArgb(52, 54, 62) : Color.FromArgb(228, 228, 232);
        private static Color SepColor => IsDark ? Color.FromArgb(46, 48, 56) : Color.FromArgb(238, 238, 242);
        private static Color TextColor => IsDark ? Color.FromArgb(245, 245, 247) : Color.FromArgb(29, 29, 31);
        private static Color AccentColor => IsDark ? Color.FromArgb(10, 132, 255) : Color.FromArgb(0, 122, 255);

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item.Selected)
            {
                var rect = new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = GetRoundedRectPath(rect, 6);
                using var brush = new SolidBrush(AccentColor);
                e.Graphics.FillPath(brush, path);
            }
        }

        private static GraphicsPath GetRoundedRectPath(Rectangle rect, int radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
            var arc = new RectangleF(rect.Location, new SizeF(d, d));
            path.AddArc(arc, 180, 90);
            arc.X = rect.Right - d;
            path.AddArc(arc, 270, 90);
            arc.Y = rect.Bottom - d;
            path.AddArc(arc, 0, 90);
            arc.X = rect.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var rect = new Rectangle(12, 0, e.Item.Width - 24, e.Item.Height);
            Color fg = e.Item.Selected ? Color.White : TextColor;
            e.TextRectangle = rect;
            TextRenderer.DrawText(e.Graphics, e.Text, e.Item.Font, rect, fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(SepColor);
            e.Graphics.DrawLine(pen, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(BgColor);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(BorderColor);
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }
    }
}
