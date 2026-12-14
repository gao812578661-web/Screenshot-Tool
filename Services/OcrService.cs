using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using WinRtImaging = Windows.Graphics.Imaging;
using WinRtOcr = Windows.Media.Ocr;
using WinRtStreams = Windows.Storage.Streams;

namespace RefScrn.Services
{
    public class ScannedTextResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public List<ScannedTextLine> Lines { get; set; } = new List<ScannedTextLine>();
    }

    public class ScannedTextLine
    {
        public string Text { get; set; }
        public System.Windows.Rect BoundingRect { get; set; }
    }

    public class OcrService
    {
        public async Task<ScannedTextResult> RecognizeTextAsync(BitmapSource bitmapSource)
        {
            var result = new ScannedTextResult();
            if (bitmapSource == null)
            {
                result.ErrorMessage = "图像为空，无法识别。";
                return result;
            }

            try
            {
                double scale = 1.0;
                BitmapSource inputBitmap = bitmapSource;
                if (bitmapSource.PixelWidth < 200 || bitmapSource.PixelHeight < 200)
                {
                    scale = 2.0;
                    var tb = new TransformedBitmap(bitmapSource, new ScaleTransform(scale, scale));
                    tb.Freeze();
                    inputBitmap = tb;
                }

                byte[] pngBytes;
                using (var ms = new MemoryStream())
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(inputBitmap));
                    encoder.Save(ms);
                    pngBytes = ms.ToArray();
                }

                using var ras = new WinRtStreams.InMemoryRandomAccessStream();
                using (var writer = new WinRtStreams.DataWriter(ras.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(pngBytes);
                    await writer.StoreAsync();
                    await writer.FlushAsync();
                }
                ras.Seek(0);

                var decoder = await WinRtImaging.BitmapDecoder.CreateAsync(ras);
                using var softwareBitmap = await decoder.GetSoftwareBitmapAsync(
                    WinRtImaging.BitmapPixelFormat.Bgra8,
                    WinRtImaging.BitmapAlphaMode.Premultiplied);

                var engine = CreateBestEngine();
                if (engine == null)
                {
                    result.ErrorMessage = "当前系统未安装可用的 Windows OCR 语言包（请检查系统语言设置）。";
                    return result;
                }

                var ocrResult = await engine.RecognizeAsync(softwareBitmap);

                // 若默认中文引擎未识别出内容，尝试用英文/其他可用语言再识别一次
                if ((ocrResult == null || ocrResult.Lines.Count == 0))
                {
                    var fallbackEngine = WinRtOcr.OcrEngine.TryCreateFromLanguage(new Language("en-US"))
                        ?? WinRtOcr.OcrEngine.AvailableRecognizerLanguages.Select(WinRtOcr.OcrEngine.TryCreateFromLanguage).FirstOrDefault(e => e != null);
                    if (fallbackEngine != null && fallbackEngine.RecognizerLanguage.LanguageTag != engine.RecognizerLanguage.LanguageTag)
                    {
                        ocrResult = await fallbackEngine.RecognizeAsync(softwareBitmap);
                    }
                }

                if (ocrResult == null || ocrResult.Lines.Count == 0)
                {
                    result.Success = true;
                    return result;
                }

                foreach (var line in ocrResult.Lines)
                {
                    if (line.Words.Count == 0) continue;

                    double minX = double.MaxValue, minY = double.MaxValue;
                    double maxX = double.MinValue, maxY = double.MinValue;
                    foreach (var word in line.Words)
                    {
                        var r = word.BoundingRect;
                        if (r.X < minX) minX = r.X;
                        if (r.Y < minY) minY = r.Y;
                        if (r.X + r.Width > maxX) maxX = r.X + r.Width;
                        if (r.Y + r.Height > maxY) maxY = r.Y + r.Height;
                    }

                    string text = JoinWordsSmartly(line.Words);
                    if (string.IsNullOrWhiteSpace(text)) continue;

                    result.Lines.Add(new ScannedTextLine
                    {
                        Text = text,
                        BoundingRect = new System.Windows.Rect(
                            minX / scale,
                            minY / scale,
                            Math.Max(1, (maxX - minX) / scale),
                            Math.Max(1, (maxY - minY) / scale))
                    });
                }

                result.Success = true;
            }
            catch (Exception ex)
            {
                LogService.Error("WinRT OCR failed", ex);
                result.Success = false;
                result.ErrorMessage = $"OCR 识别异常: {ex.Message}";
            }

            return result;
        }

        private static WinRtOcr.OcrEngine CreateBestEngine()
        {
            var zhLang = new Language("zh-Hans-CN");
            if (WinRtOcr.OcrEngine.IsLanguageSupported(zhLang))
            {
                var zh = WinRtOcr.OcrEngine.TryCreateFromLanguage(zhLang);
                if (zh != null) return zh;
            }

            var userEngine = WinRtOcr.OcrEngine.TryCreateFromUserProfileLanguages();
            if (userEngine != null) return userEngine;

            foreach (var lang in WinRtOcr.OcrEngine.AvailableRecognizerLanguages)
            {
                var e = WinRtOcr.OcrEngine.TryCreateFromLanguage(lang);
                if (e != null) return e;
            }

            return null;
        }

        private static string JoinWordsSmartly(IReadOnlyList<WinRtOcr.OcrWord> words)
        {
            if (words.Count == 0) return string.Empty;
            if (words.Count == 1) return words[0].Text;

            var sb = new StringBuilder();
            for (int i = 0; i < words.Count; i++)
            {
                string cur = words[i].Text ?? string.Empty;
                if (i > 0 && cur.Length > 0 && sb.Length > 0)
                {
                    char prevLast = sb[sb.Length - 1];
                    char curFirst = cur[0];
                    if (!IsCjk(prevLast) || !IsCjk(curFirst))
                    {
                        if (IsAsciiWordChar(prevLast) && IsAsciiWordChar(curFirst))
                            sb.Append(' ');
                        else if ((IsCjk(prevLast) && IsAsciiWordChar(curFirst)) || (IsAsciiWordChar(prevLast) && IsCjk(curFirst)))
                            sb.Append(' ');
                    }
                }
                sb.Append(cur);
            }
            return sb.ToString().Trim();
        }

        private static bool IsCjk(char c) => c >= 0x4E00 && c <= 0x9FFF;

        private static bool IsAsciiWordChar(char c) =>
            (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
    }
}
