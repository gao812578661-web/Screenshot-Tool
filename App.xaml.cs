using System;
using System.IO;
using System.Threading;
using System.Windows;
using RefScrn.Services;

namespace RefScrn;

public partial class App : System.Windows.Application
{
    private GlobalHotkeyService _hotkeyService;
    private SystemTrayService _trayService;
    private SettingsService _settingsService;
    private SettingsWindow _settingsWindow;
    private OverlayWindow _currentOverlay;
    private Mutex _mutex;
    private System.Diagnostics.Stopwatch _startupTimer;

    public App()
    {
        _startupTimer = System.Diagnostics.Stopwatch.StartNew();

        this.DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        LogService.Info("=== App Instance Starting ===");
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        const string appName = "RefScrn_SingleInstance_Mutex";
        bool createdNew;
        try
        {
            _mutex = new Mutex(true, appName, out createdNew);
            if (!createdNew)
            {
                LogService.Info("Another instance is already running.");
                System.Windows.MessageBox.Show("程序已在运行中。\n请检查系统托盘中的 RefScrn 图标。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }
        }
        catch (Exception ex)
        {
            LogService.Error("Mutex creation failed", ex);
        }

        try
        {
            _settingsService = new SettingsService();
            ThemeManager.ApplyTheme(_settingsService.CurrentSettings.ThemeMode);

            _hotkeyService = new GlobalHotkeyService();
            _trayService = new SystemTrayService(ShutdownApp, ShowSettings, OnFullScreenCaptureRequested, OnHotkeyTriggered);
            _trayService.ShowMessage("RefScrn", $"已在后台运行。按 {_settingsService.CurrentSettings.Hotkey} 开始截图。");
        }
        catch (Exception ex)
        {
            LogService.Error("Critical service initialization failed", ex);
            System.Windows.MessageBox.Show($"启动失败: {ex.Message}\n详情请见日志: {LogService.GetLogPath()}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        _startupTimer.Stop();
        LogService.Info($"[Performance] Startup took: {_startupTimer.ElapsedMilliseconds} ms");

        try
        {
            var mainWindow = new MainWindow
            {
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                Width = 0,
                Height = 0,
                Opacity = 0
            };
            mainWindow.Show();
            mainWindow.Hide();
            this.MainWindow = mainWindow;
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to create hidden main window", ex);
        }

        RegisterCurrentHotkey();
        MemoryTrimmer.ScheduleTrim(2000);
    }

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        LogService.Error("UI Thread Unhandled Exception", e.Exception);
        System.Windows.MessageBox.Show($"发生程序错误 (UI): {e.Exception.Message}\n日志已保存至: {LogService.GetLogPath()}", "程序异常", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception;
        LogService.Error("AppDomain Unhandled Exception", ex);
        System.Windows.MessageBox.Show($"发生严重错误: {ex?.Message}\n程序即将退出。", "严重错误", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private void OnUnobservedTaskException(object sender, System.Threading.Tasks.UnobservedTaskExceptionEventArgs e)
    {
        LogService.Error("Unobserved Task Exception", e.Exception);
        e.SetObserved();
    }

    public void RegisterCurrentHotkey()
    {
        if (MainWindow == null) return;

        _hotkeyService.UnregisterAll();

        var hotkeyStr = _settingsService.CurrentSettings.Hotkey;
        if (string.IsNullOrEmpty(hotkeyStr)) hotkeyStr = "Alt+A";

        try
        {
            var (modifiers, key) = ParseHotkey(hotkeyStr);
            _hotkeyService.Register(MainWindow, modifiers, key, OnHotkeyTriggered);
        }
        catch (Exception ex)
        {
            LogService.Error($"Failed to register hotkey '{hotkeyStr}'", ex);
            _trayService.ShowMessage("错误", $"快捷键 '{hotkeyStr}' 注册失败\n{ex.Message}");
        }

        var fsHotkeyStr = _settingsService.CurrentSettings.FullScreenHotkey;
        if (string.IsNullOrEmpty(fsHotkeyStr)) fsHotkeyStr = "Shift+Alt+A";

        try
        {
            var (fsModifiers, fsKey) = ParseHotkey(fsHotkeyStr);
            _hotkeyService.Register(MainWindow, fsModifiers, fsKey, OnFullScreenCaptureRequested);
        }
        catch (Exception ex)
        {
            LogService.Error($"Failed to register full screen hotkey '{fsHotkeyStr}'", ex);
            _trayService.ShowMessage("错误", $"全屏截图快捷键 '{fsHotkeyStr}' 注册失败\n{ex.Message}");
        }
    }

    private static (System.Windows.Input.ModifierKeys, System.Windows.Input.Key) ParseHotkey(string hotkey)
    {
        var mods = System.Windows.Input.ModifierKeys.None;
        if (hotkey.Contains("Ctrl", StringComparison.OrdinalIgnoreCase)) mods |= System.Windows.Input.ModifierKeys.Control;
        if (hotkey.Contains("Alt", StringComparison.OrdinalIgnoreCase)) mods |= System.Windows.Input.ModifierKeys.Alt;
        if (hotkey.Contains("Shift", StringComparison.OrdinalIgnoreCase)) mods |= System.Windows.Input.ModifierKeys.Shift;
        if (hotkey.Contains("Win", StringComparison.OrdinalIgnoreCase)) mods |= System.Windows.Input.ModifierKeys.Windows;

        string keyStr = hotkey.Split('+').Last();
        try
        {
            var converter = new System.Windows.Input.KeyConverter();
            if (converter.ConvertFromString(keyStr) is System.Windows.Input.Key k)
                return (mods, k);
        }
        catch
        {
            if (Enum.TryParse(keyStr, out System.Windows.Input.Key kEnum))
                return (mods, kEnum);
        }

        return (System.Windows.Input.ModifierKeys.Alt, System.Windows.Input.Key.A);
    }

    private void OnHotkeyTriggered()
    {
        if (_currentOverlay != null && _currentOverlay.IsLoaded)
        {
            _currentOverlay.Close();
            _currentOverlay = null;
            return;
        }

        try
        {
            var (screenshot, bounds) = ScreenCaptureService.CaptureScreenUnderMouse();
            var detectedWindows = ScreenCaptureService.GetVisibleWindowBoundsOnMonitor(bounds);
            _currentOverlay = new OverlayWindow(screenshot, bounds.Left, bounds.Top, _settingsService.CurrentSettings, _settingsService, detectedWindows);
            _currentOverlay.Closed += (s, e) => _currentOverlay = null;
            _currentOverlay.Show();
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to trigger screenshot overlay", ex);
            System.Windows.MessageBox.Show($"截图失败: {ex.Message}");
        }
    }

    private void OnFullScreenCaptureRequested()
    {
        try
        {
            var (screenshot, _) = ScreenCaptureService.CaptureScreenUnderMouse();
            System.Windows.Clipboard.SetImage(screenshot);

            string saveDir = _settingsService.CurrentSettings.DefaultSavePath;
            if (string.IsNullOrEmpty(saveDir) || !Directory.Exists(saveDir))
            {
                saveDir = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            }

            string filename = $"Screenshot_{DateTime.Now:yyyyMMdd_HHmmss}.png";
            string filepath = Path.Combine(saveDir, filename);

            using (var fileStream = new FileStream(filepath, FileMode.Create))
            {
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(screenshot));
                encoder.Save(fileStream);
            }

            LogService.Info($"Full screen captured and saved to: {filepath}");
            _trayService.ShowMessage("截图成功", $"全屏截图已复制到剪贴板并保存至:\n{filepath}");
        }
        catch (Exception ex)
        {
            LogService.Error("Failed to capture full screen", ex);
            _trayService.ShowMessage("截图失败", $"保存全屏截图时发生错误:\n{ex.Message}");
        }
        finally
        {
            MemoryTrimmer.ScheduleTrim(600);
        }
    }

    private void ShutdownApp() => Current.Shutdown();

    private void ShowSettings()
    {
        if (_settingsWindow == null || !_settingsWindow.IsLoaded)
        {
            _settingsWindow = new SettingsWindow(_settingsService);
            _settingsWindow.Closed += (s, e) =>
            {
                _settingsWindow = null;
                RegisterCurrentHotkey();
                MemoryTrimmer.ScheduleTrim(600);
            };
            _settingsWindow.Show();
        }
        else
        {
            _settingsWindow.Activate();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        LogService.Info("App exiting...");
        ThemeManager.Dispose();
        _trayService?.Dispose();
        _hotkeyService?.Dispose();
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
