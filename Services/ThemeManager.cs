using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace RefScrn.Services
{
    public static class ThemeManager
    {
        private static string _currentMode = "System";
        private static bool _subscribed = false;

        public static bool IsDarkActive { get; private set; }
        public static string CurrentMode => _currentMode;

        public static event Action<bool> ThemeChanged;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        public static void ApplyTheme(string mode)
        {
            _currentMode = string.IsNullOrWhiteSpace(mode) ? "System" : mode;
            EnsurePreferenceSubscription();

            bool dark = _currentMode.Equals("Dark", StringComparison.OrdinalIgnoreCase)
                || (_currentMode.Equals("System", StringComparison.OrdinalIgnoreCase) && IsWindowsDarkMode());

            IsDarkActive = dark;
            string uriStr = dark
                ? "pack://application:,,,/Themes/Theme.Dark.xaml"
                : "pack://application:,,,/Themes/Theme.Light.xaml";

            var app = System.Windows.Application.Current;
            if (app != null)
            {
                var dicts = app.Resources.MergedDictionaries;
                ResourceDictionary themeDict = new ResourceDictionary { Source = new Uri(uriStr, UriKind.Absolute) };

                int existingIdx = -1;
                for (int i = 0; i < dicts.Count; i++)
                {
                    var src = dicts[i].Source?.ToString() ?? "";
                    if (src.Contains("Theme.Light.xaml", StringComparison.OrdinalIgnoreCase)
                        || src.Contains("Theme.Dark.xaml", StringComparison.OrdinalIgnoreCase))
                    {
                        existingIdx = i;
                        break;
                    }
                }

                if (existingIdx >= 0)
                    dicts[existingIdx] = themeDict;
                else
                    dicts.Insert(0, themeDict);

                foreach (Window w in app.Windows)
                {
                    ApplyWin11WindowStyle(w, dark);
                }
            }

            ThemeChanged?.Invoke(dark);
        }

        public static bool IsWindowsDarkMode()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                if (key?.GetValue("AppsUseLightTheme") is int val)
                {
                    return val == 0;
                }
            }
            catch
            {
            }
            return false;
        }

        public static void ApplyWin11WindowStyle(Window window, bool isDark)
        {
            if (window == null) return;
            try
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;

                int round = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

                int darkVal = isDark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkVal, sizeof(int));
            }
            catch
            {
            }
        }

        private static void EnsurePreferenceSubscription()
        {
            if (_subscribed) return;
            _subscribed = true;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }

        private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General &&
                _currentMode.Equals("System", StringComparison.OrdinalIgnoreCase))
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => ApplyTheme("System"));
            }
        }

        public static void Dispose()
        {
            if (_subscribed)
            {
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                _subscribed = false;
            }
        }
    }
}
