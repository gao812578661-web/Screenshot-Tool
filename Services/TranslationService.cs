using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RefScrn.Services
{
    public class TranslationResult
    {
        public bool Success { get; set; }
        public string OriginalText { get; set; }
        public string TranslatedText { get; set; }
        public string ErrorMessage { get; set; }
        public List<TranslatedLine> Lines { get; set; } = new List<TranslatedLine>();
    }

    public class TranslatedLine
    {
        public string Text { get; set; }
        public System.Windows.Rect BoundingRect { get; set; }
        public string BackgroundColor { get; set; } = "#FFFFFF";
        public string TextColor { get; set; } = "#000000";
    }

    public class TranslationService
    {
        private readonly OcrService _ocrService = new OcrService();

        private static readonly HttpClient _http = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) RefScrn/1.1");
            return client;
        }

        public async Task<TranslationResult> AnalyzeAndTranslateAsync(BitmapSource bitmapSource)
        {
            try
            {
                byte[] pixels = GetBgra32Pixels(bitmapSource);

                var ocrResult = await _ocrService.RecognizeTextAsync(bitmapSource);
                if (!ocrResult.Success || ocrResult.Lines.Count == 0)
                {
                    return new TranslationResult
                    {
                        Success = false,
                        ErrorMessage = string.IsNullOrWhiteSpace(ocrResult.ErrorMessage)
                            ? "未检测到文本。"
                            : ocrResult.ErrorMessage
                    };
                }

                var linesInfo = new List<TranslatedLine>();
                var textBuilder = new StringBuilder();

                foreach (var line in ocrResult.Lines)
                {
                    string cleanLine = (line.Text ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(cleanLine)) continue;

                    textBuilder.AppendLine(cleanLine);
                    var rect = line.BoundingRect;
                    var colors = SampleColors(pixels, bitmapSource.PixelWidth, bitmapSource.PixelHeight, rect);

                    linesInfo.Add(new TranslatedLine
                    {
                        Text = cleanLine,
                        BoundingRect = rect,
                        BackgroundColor = colors.bg,
                        TextColor = colors.fg
                    });
                }

                string detectedText = textBuilder.ToString().Trim();
                if (string.IsNullOrEmpty(detectedText))
                {
                    return new TranslationResult { Success = false, ErrorMessage = "未检测到有效文本。" };
                }

                string translatedText = await TranslateTextOnlyAsync(detectedText);

                var translatedLinesArray = translatedText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                if (translatedLinesArray.Length == linesInfo.Count)
                {
                    for (int i = 0; i < linesInfo.Count; i++)
                        linesInfo[i].Text = translatedLinesArray[i];
                }
                else if (linesInfo.Count > 0)
                {
                    linesInfo[0].Text = translatedText;
                }

                return new TranslationResult
                {
                    Success = true,
                    OriginalText = detectedText,
                    TranslatedText = translatedText,
                    Lines = linesInfo
                };
            }
            catch (Exception ex)
            {
                LogService.Error("AnalyzeAndTranslateAsync failed", ex);
                return new TranslationResult { Success = false, ErrorMessage = ex.Message };
            }
        }

        public async Task<string> TranslateTextOnlyAsync(string text, string sourceLang = "auto", string targetLang = null)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            if (string.IsNullOrEmpty(targetLang) || sourceLang == "auto")
            {
                int chineseChars = text.Count(c => c >= 0x4E00 && c <= 0x9FFF);
                bool isChinese = chineseChars > 0 && (double)chineseChars / text.Length > 0.15;
                sourceLang = isChinese ? "zh-CN" : "en";
                targetLang = isChinese ? "en" : "zh-CN";
            }

            try
            {
                string googleRes = await TryGoogleTranslateAsync(text, sourceLang, targetLang);
                if (!string.IsNullOrWhiteSpace(googleRes))
                    return googleRes;
            }
            catch (Exception ex)
            {
                LogService.Error("Google translate failed, trying fallback", ex);
            }

            try
            {
                string fallbackRes = await TryMyMemoryTranslateAsync(text, sourceLang, targetLang);
                if (!string.IsNullOrWhiteSpace(fallbackRes))
                    return fallbackRes;
            }
            catch (Exception ex)
            {
                LogService.Error("MyMemory translate fallback failed", ex);
            }

            return "翻译服务暂时不可用（请检查网络连接或代理状态）。";
        }

        private static async Task<string> TryGoogleTranslateAsync(string text, string sl, string tl)
        {
            string url = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl={Uri.EscapeDataString(sl)}&tl={Uri.EscapeDataString(tl)}&dt=t&q={Uri.EscapeDataString(text)}";
            string json = await _http.GetStringAsync(url);

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                return string.Empty;

            var segments = doc.RootElement[0];
            if (segments.ValueKind != JsonValueKind.Array)
                return string.Empty;

            var sb = new StringBuilder();
            foreach (var seg in segments.EnumerateArray())
            {
                if (seg.ValueKind == JsonValueKind.Array && seg.GetArrayLength() > 0 && seg[0].ValueKind == JsonValueKind.String)
                {
                    sb.Append(seg[0].GetString());
                }
            }
            return sb.ToString().Trim();
        }

        private static async Task<string> TryMyMemoryTranslateAsync(string text, string sl, string tl)
        {
            string sCode = sl.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-CN" : "en";
            string tCode = tl.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-CN" : "en";
            string url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={sCode}|{tCode}";
            string json = await _http.GetStringAsync(url);

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("responseData", out var respData)
                && respData.TryGetProperty("translatedText", out var transProp)
                && transProp.ValueKind == JsonValueKind.String)
            {
                return transProp.GetString()?.Trim() ?? string.Empty;
            }
            return string.Empty;
        }

        private static byte[] GetBgra32Pixels(BitmapSource source)
        {
            BitmapSource bgra = source;
            if (source.Format != PixelFormats.Bgra32 && source.Format != PixelFormats.Pbgra32)
            {
                var fcb = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                fcb.Freeze();
                bgra = fcb;
            }
            int stride = bgra.PixelWidth * 4;
            byte[] pixels = new byte[bgra.PixelHeight * stride];
            bgra.CopyPixels(pixels, stride, 0);
            return pixels;
        }

        private static (string bg, string fg) SampleColors(byte[] pixels, int width, int height, System.Windows.Rect rect)
        {
            int startX = (int)Math.Max(0, rect.X);
            int startY = (int)Math.Max(0, rect.Y);
            int endX = (int)Math.Min(width - 1, rect.X + rect.Width);
            int endY = (int)Math.Min(height - 1, rect.Y + rect.Height);

            var colorCounts = new Dictionary<uint, int>();

            for (int y = startY; y <= endY; y += 2)
            {
                for (int x = startX; x <= endX; x += 2)
                {
                    int index = (y * width + x) * 4;
                    if (index + 3 >= pixels.Length) continue;

                    byte b = pixels[index];
                    byte g = pixels[index + 1];
                    byte r = pixels[index + 2];
                    uint color = ((uint)r << 16) | ((uint)g << 8) | b;

                    if (colorCounts.ContainsKey(color)) colorCounts[color]++;
                    else colorCounts[color] = 1;
                }
            }

            if (colorCounts.Count == 0) return ("#FFFFFF", "#000000");

            var sortedColors = colorCounts.OrderByDescending(kv => kv.Value).ToList();
            uint bgColorVal = sortedColors[0].Key;
            string bgHex = $"#{bgColorVal:X6}";

            uint fgColorVal = bgColorVal;
            foreach (var kv in sortedColors.Skip(1))
            {
                if (GetColorDistance(bgColorVal, kv.Key) > 100)
                {
                    fgColorVal = kv.Key;
                    break;
                }
            }

            if (fgColorVal == bgColorVal)
            {
                double luminance = (0.299 * ((bgColorVal >> 16) & 0xFF) + 0.587 * ((bgColorVal >> 8) & 0xFF) + 0.114 * (bgColorVal & 0xFF)) / 255.0;
                fgColorVal = luminance > 0.5 ? 0x000000u : 0xFFFFFFu;
            }

            return (bgHex, $"#{fgColorVal:X6}");
        }

        private static double GetColorDistance(uint c1, uint c2)
        {
            int r1 = (int)((c1 >> 16) & 0xFF);
            int g1 = (int)((c1 >> 8) & 0xFF);
            int b1 = (int)(c1 & 0xFF);

            int r2 = (int)((c2 >> 16) & 0xFF);
            int g2 = (int)((c2 >> 8) & 0xFF);
            int b2 = (int)(c2 & 0xFF);

            return Math.Sqrt(Math.Pow(r1 - r2, 2) + Math.Pow(g1 - g2, 2) + Math.Pow(b1 - b2, 2));
        }
    }
}
