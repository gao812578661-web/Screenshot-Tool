using System;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace RefScrn.Services
{
    public class AppSettings
    {
        public bool AutoStart { get; set; } = false;
        public string Hotkey { get; set; } = "Alt+A";
        public string FullScreenHotkey { get; set; } = "Shift+Alt+A";
        public string DefaultSavePath { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        public string ThemeMode { get; set; } = "System";
    }

    public class SettingsService
    {
        private const string ConfigFileName = "settings.json";
        private readonly string _configPath;
        public AppSettings CurrentSettings { get; private set; } = new AppSettings();

        public SettingsService()
        {
            var appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "RefScrn");
            Directory.CreateDirectory(appDataDir);
            _configPath = Path.Combine(appDataDir, ConfigFileName);

            var legacyPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ConfigFileName);
            if (!File.Exists(_configPath) && File.Exists(legacyPath))
            {
                try { File.Copy(legacyPath, _configPath, overwrite: false); } catch { }
            }

            Load();
        }

        public void Load()
        {
            try
            {
                if (File.Exists(_configPath))
                {
                    var json = File.ReadAllText(_configPath);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json);
                    CurrentSettings = settings ?? new AppSettings();
                    if (string.IsNullOrWhiteSpace(CurrentSettings.ThemeMode))
                        CurrentSettings.ThemeMode = "System";
                }
                else
                {
                    CurrentSettings = new AppSettings();
                }
            }
            catch (Exception ex)
            {
                LogService.Error("Load settings failed", ex);
                CurrentSettings = new AppSettings();
            }
        }

        public void Save()
        {
            try
            {
                var json = JsonSerializer.Serialize(CurrentSettings, new JsonSerializerOptions { WriteIndented = true });
                var tmpPath = _configPath + ".tmp";
                File.WriteAllText(tmpPath, json);
                File.Move(tmpPath, _configPath, overwrite: true);
                SetAutoStart(CurrentSettings.AutoStart);
            }
            catch (Exception ex)
            {
                LogService.Error("Save settings failed", ex);
            }
        }

        private void SetAutoStart(bool enable)
        {
            try
            {
                string keyName = "RefScrn";
                var process = System.Diagnostics.Process.GetCurrentProcess();
                var mainModule = process.MainModule;
                if (mainModule == null) return;

                string assemblyLocation = mainModule.FileName;
                if (string.IsNullOrEmpty(assemblyLocation)) return;

                using RegistryKey key = Registry.CurrentUser.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", true);
                if (key != null)
                {
                    if (enable)
                        key.SetValue(keyName, assemblyLocation);
                    else
                        key.DeleteValue(keyName, false);
                }
            }
            catch (Exception ex)
            {
                LogService.Error("SetAutoStart failed", ex);
            }
        }
    }
}
