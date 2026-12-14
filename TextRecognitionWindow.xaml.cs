using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RefScrn.Services;

namespace RefScrn
{
    public partial class TextRecognitionWindow : Window
    {
        private BitmapSource _originalImage;
        private readonly SettingsService _settingsService;
        private readonly TranslationService _translationService = new TranslationService();
        private readonly DispatcherTimer _toastTimer;
        private bool _isTranslating = false;

        public TextRecognitionWindow(BitmapSource image, string recognizedText, SettingsService settingsService = null)
        {
            InitializeComponent();
            _originalImage = image;
            _settingsService = settingsService;
            PreviewImage.Source = image;
            ResultTextBox.Text = string.IsNullOrWhiteSpace(recognizedText) ? "未检测到文本" : recognizedText;

            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
            _toastTimer.Tick += (s, e) =>
            {
                _toastTimer.Stop();
                ToastBadge.Visibility = Visibility.Collapsed;
            };

            this.SourceInitialized += (s, e) => ThemeManager.ApplyWin11WindowStyle(this, ThemeManager.IsDarkActive);

            if (!string.IsNullOrWhiteSpace(recognizedText))
            {
                _ = TranslateTextAsync();
            }
            else
            {
                TranslationPlaceholder.Text = "暂无可翻译文本";
            }
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => this.Close();
        private void MinimizeBtn_Click(object sender, RoutedEventArgs e) => this.WindowState = WindowState.Minimized;
        private void MaximizeBtn_Click(object sender, RoutedEventArgs e)
        {
            this.WindowState = this.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void ShowToast(string message)
        {
            ToastText.Text = message;
            ToastBadge.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        private void CopyTextBtn_Click(object sender, RoutedEventArgs e)
        {
            bool isTranslationTab = ResultTabControl.SelectedIndex == 1;
            string targetText = isTranslationTab ? TranslationTextBox.Text : ResultTextBox.Text;
            if (string.IsNullOrWhiteSpace(targetText))
            {
                ShowToast(isTranslationTab ? "当前译文为空" : "当前原文为空");
                return;
            }

            System.Windows.Clipboard.SetText(targetText);
            ShowToast(isTranslationTab ? "已复制译文到剪贴板" : "已复制原文到剪贴板");
        }

        private void TranslateBtn_Click(object sender, RoutedEventArgs e)
        {
            TranslationTab.IsSelected = true;
            _ = TranslateTextAsync();
        }

        private void SaveImageBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_originalImage == null) return;

            var saveFileDialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "PNG Image (*.png)|*.png|JPEG Image (*.jpg)|*.jpg|Bitmap Image (*.bmp)|*.bmp",
                Title = "保存截图",
                FileName = $"RefScrn_Extract_{DateTime.Now:yyyyMMdd_HHmmss}",
                InitialDirectory = _settingsService?.CurrentSettings?.DefaultSavePath
            };

            if (saveFileDialog.ShowDialog() == true)
            {
                if (_settingsService != null)
                {
                    var dir = Path.GetDirectoryName(saveFileDialog.FileName);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        _settingsService.CurrentSettings.DefaultSavePath = dir;
                        _settingsService.Save();
                    }
                }

                string ext = Path.GetExtension(saveFileDialog.FileName).ToLowerInvariant();
                BitmapEncoder encoder = ext switch
                {
                    ".jpg" or ".jpeg" => new JpegBitmapEncoder(),
                    ".bmp" => new BmpBitmapEncoder(),
                    _ => new PngBitmapEncoder()
                };

                encoder.Frames.Add(BitmapFrame.Create(_originalImage));
                using var fileStream = new FileStream(saveFileDialog.FileName, FileMode.Create);
                encoder.Save(fileStream);
                ShowToast("截图已保存");
            }
        }

        private async Task TranslateTextAsync()
        {
            var text = ResultTextBox.Text;
            if (string.IsNullOrWhiteSpace(text) || text == "未检测到文本" || _isTranslating) return;

            _isTranslating = true;
            TranslationPlaceholder.Text = "正在翻译中...";
            TranslationPlaceholder.Visibility = Visibility.Visible;

            try
            {
                string translated = await _translationService.TranslateTextOnlyAsync(text);
                TranslationTextBox.Text = translated;
                TranslationPlaceholder.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                TranslationTextBox.Text = $"翻译出错: {ex.Message}";
                TranslationPlaceholder.Visibility = Visibility.Collapsed;
            }
            finally
            {
                _isTranslating = false;
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            _toastTimer?.Stop();
            PreviewImage.Source = null;
            _originalImage = null;
            MemoryTrimmer.ScheduleTrim(600);
        }
    }
}
