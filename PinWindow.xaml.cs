using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RefScrn.Services;

namespace RefScrn
{
    public partial class PinWindow : Window
    {
        private BitmapSource _image;
        private readonly SettingsService _settingsService;
        private readonly double _baseWidth;
        private readonly double _baseHeight;
        private double _zoom = 1.0;
        private readonly DispatcherTimer _hudTimer;

        public PinWindow(BitmapSource image, double logicLeft, double logicTop, double logicWidth, double logicHeight, SettingsService settingsService = null)
        {
            InitializeComponent();
            _image = image;
            _settingsService = settingsService;
            _baseWidth = Math.Max(40, logicWidth);
            _baseHeight = Math.Max(30, logicHeight);

            PinImage.Source = image;
            this.Left = logicLeft - 10;
            this.Top = logicTop - 10;
            this.Width = _baseWidth + 20;
            this.Height = _baseHeight + 20;

            _hudTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            _hudTimer.Tick += (s, e) =>
            {
                _hudTimer.Stop();
                HudBadge.Visibility = Visibility.Collapsed;
            };

            BuildContextMenu();
        }

        private void BuildContextMenu()
        {
            var menu = new ContextMenu();

            var copyItem = new MenuItem { Header = "复制图片 (Ctrl+C)" };
            copyItem.Click += (s, e) => CopyImage();

            var saveItem = new MenuItem { Header = "另存为..." };
            saveItem.Click += (s, e) => SaveImage();

            var ocrItem = new MenuItem { Header = "提取文字 (OCR)" };
            ocrItem.Click += async (s, e) => await RunOcrAsync();

            var resetItem = new MenuItem { Header = "恢复原始大小 (100%)" };
            resetItem.Click += (s, e) => SetZoom(1.0);

            var closeItem = new MenuItem { Header = "关闭贴图 (Esc)" };
            closeItem.Click += (s, e) => this.Close();

            menu.Items.Add(copyItem);
            menu.Items.Add(saveItem);
            menu.Items.Add(ocrItem);
            menu.Items.Add(new Separator());
            menu.Items.Add(resetItem);
            menu.Items.Add(closeItem);

            this.ContextMenu = menu;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (e.ClickCount == 2)
            {
                this.Close();
                return;
            }
            try
            {
                this.DragMove();
            }
            catch
            {
            }
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                double nextOpacity = Math.Clamp(this.Opacity + (e.Delta > 0 ? 0.1 : -0.1), 0.3, 1.0);
                this.Opacity = nextOpacity;
                ShowHud($"透明度 {(int)Math.Round(nextOpacity * 100)}%");
            }
            else
            {
                double factor = e.Delta > 0 ? 1.1 : 0.9;
                SetZoom(Math.Clamp(_zoom * factor, 0.2, 4.0));
            }
            e.Handled = true;
        }

        protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Escape)
            {
                this.Close();
            }
            else if (e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                CopyImage();
            }
        }

        private void SetZoom(double newZoom)
        {
            double oldW = this.Width;
            double oldH = this.Height;
            _zoom = newZoom;
            double newW = Math.Max(60, _baseWidth * _zoom + 20);
            double newH = Math.Max(50, _baseHeight * _zoom + 20);

            this.Left += (oldW - newW) / 2.0;
            this.Top += (oldH - newH) / 2.0;
            this.Width = newW;
            this.Height = newH;

            ShowHud($"{(int)Math.Round(_zoom * 100)}%");
        }

        private void ShowHud(string text)
        {
            HudText.Text = text;
            HudBadge.Visibility = Visibility.Visible;
            _hudTimer.Stop();
            _hudTimer.Start();
        }

        private void CopyImage()
        {
            if (_image == null) return;
            System.Windows.Clipboard.SetImage(_image);
            ShowHud("已复制到剪贴板");
        }

        private void SaveImage()
        {
            if (_image == null) return;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                FileName = $"RefScrn_Pin_{DateTime.Now:yyyyMMdd_HHmmss}",
                DefaultExt = ".png",
                Filter = "PNG Image (*.png)|*.png|JPEG Image (*.jpg)|*.jpg|Bitmap Image (*.bmp)|*.bmp",
                InitialDirectory = _settingsService?.CurrentSettings?.DefaultSavePath
            };
            if (dlg.ShowDialog() == true)
            {
                if (_settingsService != null)
                {
                    var dir = Path.GetDirectoryName(dlg.FileName);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        _settingsService.CurrentSettings.DefaultSavePath = dir;
                        _settingsService.Save();
                    }
                }
                BitmapEncoder encoder = new PngBitmapEncoder();
                if (dlg.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                    dlg.FileName.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                    encoder = new JpegBitmapEncoder();
                else if (dlg.FileName.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase))
                    encoder = new BmpBitmapEncoder();

                encoder.Frames.Add(BitmapFrame.Create(_image));
                using var fs = new FileStream(dlg.FileName, FileMode.Create);
                encoder.Save(fs);
                ShowHud("已保存");
            }
        }

        private async System.Threading.Tasks.Task RunOcrAsync()
        {
            if (_image == null) return;
            ShowHud("正在识别文字...");
            var ocr = new OcrService();
            var res = await ocr.RecognizeTextAsync(_image);
            if (res.Success)
            {
                var fullText = res.Lines.Count > 0
                    ? string.Join(Environment.NewLine, res.Lines.ConvertAll(l => l.Text))
                    : string.Empty;
                var win = new TextRecognitionWindow(_image, fullText, _settingsService);
                win.Show();
                HudBadge.Visibility = Visibility.Collapsed;
            }
            else
            {
                ShowHud(res.ErrorMessage ?? "识别失败");
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            _hudTimer?.Stop();
            PinImage.Source = null;
            _image = null;
            MemoryTrimmer.ScheduleTrim(600);
        }
    }
}
