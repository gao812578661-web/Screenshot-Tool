using System;
using System.Windows;
using System.Windows.Input;
using RefScrn.Services;

namespace RefScrn
{
    public partial class SettingsWindow : Window
    {
        private readonly SettingsService _settingsService;
        private readonly string _originalThemeMode;
        private string _currentHotkey;
        private string _currentFullScreenHotkey;
        private string _selectedThemeMode;
        private bool _isRecording = false;
        private bool _isRecordingFullScreen = false;
        private bool _saved = false;

        public SettingsWindow(SettingsService settingsService)
        {
            InitializeComponent();
            _settingsService = settingsService;
            _originalThemeMode = _settingsService?.CurrentSettings?.ThemeMode ?? "System";
            _selectedThemeMode = _originalThemeMode;

            var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            if (VersionText != null && version != null)
            {
                VersionText.Text = $"V{version.Major}.{version.Minor}.{version.Build}";
            }

            this.SourceInitialized += (s, e) => ThemeManager.ApplyWin11WindowStyle(this, ThemeManager.IsDarkActive);
            this.PreviewKeyDown += OnPreviewKeyDown;
            this.Closed += (s, e) =>
            {
                if (!_saved)
                {
                    ThemeManager.ApplyTheme(_originalThemeMode);
                }
            };

            LoadUI();
        }

        private void LoadUI()
        {
            if (_settingsService?.CurrentSettings == null) return;

            AutoStartCheckBox.IsChecked = _settingsService.CurrentSettings.AutoStart;
            _currentHotkey = _settingsService.CurrentSettings.Hotkey;
            HotkeyTextBox.Text = _currentHotkey;

            _currentFullScreenHotkey = _settingsService.CurrentSettings.FullScreenHotkey;
            FullScreenHotkeyTextBox.Text = _currentFullScreenHotkey;

            SavePathTextBox.Text = _settingsService.CurrentSettings.DefaultSavePath;

            if (_selectedThemeMode.Equals("Light", StringComparison.OrdinalIgnoreCase))
                ThemeLightBtn.IsChecked = true;
            else if (_selectedThemeMode.Equals("Dark", StringComparison.OrdinalIgnoreCase))
                ThemeDarkBtn.IsChecked = true;
            else
                ThemeSystemBtn.IsChecked = true;
        }

        private void OnThemeChoiceClick(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.RadioButton rb && rb.Tag is string mode)
            {
                _selectedThemeMode = mode;
                ThemeManager.ApplyTheme(mode);
            }
        }

        private void OnBrowsePathClick(object sender, RoutedEventArgs e)
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                SelectedPath = _settingsService.CurrentSettings.DefaultSavePath
            };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                SavePathTextBox.Text = dialog.SelectedPath;
            }
        }

        private void OnSetHotkeyClick(object sender, RoutedEventArgs e)
        {
            _isRecording = true;
            _isRecordingFullScreen = false;
            SetHotkeyButton.Content = "请按键...";
            SetFullScreenHotkeyButton.Content = "录制";
            HotkeyTextBox.Focus();
        }

        private void OnSetFullScreenHotkeyClick(object sender, RoutedEventArgs e)
        {
            _isRecordingFullScreen = true;
            _isRecording = false;
            SetFullScreenHotkeyButton.Content = "请按键...";
            SetHotkeyButton.Content = "录制";
            FullScreenHotkeyTextBox.Focus();
        }

        private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (!_isRecording && !_isRecordingFullScreen) return;
            e.Handled = true;

            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape)
            {
                _isRecording = false;
                _isRecordingFullScreen = false;
                SetHotkeyButton.Content = "录制";
                SetFullScreenHotkeyButton.Content = "录制";
                return;
            }

            if (key == Key.LeftCtrl || key == Key.RightCtrl ||
                key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift ||
                key == Key.LWin || key == Key.RWin)
            {
                return;
            }

            var modifiers = Keyboard.Modifiers;
            string hotkeyStr = "";
            if ((modifiers & ModifierKeys.Control) == ModifierKeys.Control) hotkeyStr += "Ctrl+";
            if ((modifiers & ModifierKeys.Alt) == ModifierKeys.Alt) hotkeyStr += "Alt+";
            if ((modifiers & ModifierKeys.Shift) == ModifierKeys.Shift) hotkeyStr += "Shift+";
            if ((modifiers & ModifierKeys.Windows) == ModifierKeys.Windows) hotkeyStr += "Win+";
            hotkeyStr += key.ToString();

            if (_isRecording)
            {
                HotkeyTextBox.Text = hotkeyStr;
                _currentHotkey = hotkeyStr;
                _isRecording = false;
                SetHotkeyButton.Content = "录制";
            }
            else if (_isRecordingFullScreen)
            {
                FullScreenHotkeyTextBox.Text = hotkeyStr;
                _currentFullScreenHotkey = hotkeyStr;
                _isRecordingFullScreen = false;
                SetFullScreenHotkeyButton.Content = "录制";
            }
        }

        private void OnSaveClick(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_currentHotkey)) _currentHotkey = "Alt+A";
            if (string.IsNullOrEmpty(_currentFullScreenHotkey)) _currentFullScreenHotkey = "Shift+Alt+A";

            _settingsService.CurrentSettings.AutoStart = AutoStartCheckBox.IsChecked ?? false;
            _settingsService.CurrentSettings.DefaultSavePath = SavePathTextBox.Text;
            _settingsService.CurrentSettings.Hotkey = _currentHotkey;
            _settingsService.CurrentSettings.FullScreenHotkey = _currentFullScreenHotkey;
            _settingsService.CurrentSettings.ThemeMode = _selectedThemeMode;

            _settingsService.Save();
            _saved = true;
            this.Close();
        }

        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}
