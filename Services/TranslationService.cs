using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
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
        private const string BrowserUserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        private readonly OcrService _ocrService = new OcrService();

        private static readonly HttpClient _http = CreateHttpClient(cookies: null);
        private static readonly CookieContainer _bingCookies = new CookieContainer();
        private static readonly HttpClient _bingHttp = CreateHttpClient(_bingCookies);

        private static readonly SemaphoreSlim _bingTokenLock = new SemaphoreSlim(1, 1);
        private static string _bingIg;
        private static string _bingIid;
        private static string _bingKey;
        private static string _bingToken;
        private static DateTime _bingTokenFetchedAtUtc = DateTime.MinValue;
        private static readonly TimeSpan BingTokenTtl = TimeSpan.FromMinutes(12);

        private static HttpClient CreateHttpClient(CookieContainer cookies)
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            if (cookies != null)
            {
                handler.UseCookies = true;
                handler.CookieContainer = cookies;
            }

            var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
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
                foreach (var line in ocrResult.Lines)
                {
                    string cleanLine = (line.Text ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(cleanLine)) continue;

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

                string detectedText = string.Join("\n", linesInfo.Select(l => l.Text));
                if (string.IsNullOrWhiteSpace(detectedText))
                {
                    return new TranslationResult { Success = false, ErrorMessage = "未检测到有效文本。" };
                }

                var translateRes = await TranslateCoreAsync(detectedText);
                if (!translateRes.Success)
                {
                    return new TranslationResult
                    {
                        Success = false,
                        OriginalText = detectedText,
                        ErrorMessage = translateRes.ErrorMessage
                    };
                }

                string translatedText = translateRes.TranslatedText;
                var translatedLines = translatedText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

                if (linesInfo.Count > 0)
                {
                    if (translatedLines.Length == linesInfo.Count)
                    {
                        for (int i = 0; i < linesInfo.Count; i++)
                            linesInfo[i].Text = translatedLines[i].Trim();
                    }
                    else if (translatedLines.Length < linesInfo.Count)
                    {
                        for (int i = 0; i < linesInfo.Count; i++)
                        {
                            // Keep a single space on leftover lines so OverlayWindow still paints the background mask over raw OCR text.
                            linesInfo[i].Text = i < translatedLines.Length ? translatedLines[i].Trim() : " ";
                        }
                    }
                    else
                    {
                        for (int i = 0; i < linesInfo.Count - 1; i++)
                            linesInfo[i].Text = translatedLines[i].Trim();

                        linesInfo[linesInfo.Count - 1].Text = string.Join(" ", translatedLines.Skip(linesInfo.Count - 1).Select(s => s.Trim()));
                    }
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
            var res = await TranslateCoreAsync(text, sourceLang, targetLang);
            return res.Success ? res.TranslatedText : res.ErrorMessage;
        }

        private static async Task<(bool Success, string TranslatedText, string ErrorMessage)> TranslateCoreAsync(
            string text, string sourceLang = "auto", string targetLang = null)
        {
            if (string.IsNullOrWhiteSpace(text))
                return (true, string.Empty, null);

            if (!NetworkInterface.GetIsNetworkAvailable())
            {
                return (false, string.Empty, "当前无网络连接，无法在线翻译（OCR 文字识别仍可离线使用）。");
            }

            if (string.IsNullOrEmpty(targetLang) || sourceLang == "auto")
            {
                int chineseChars = text.Count(c => c >= 0x4E00 && c <= 0x9FFF);
                bool isChinese = chineseChars > 0 && (double)chineseChars / text.Length > 0.15;
                sourceLang = isChinese ? "zh-CN" : "auto";
                targetLang = isChinese ? "en" : "zh-CN";
            }

            var engines = new (string Name, Func<string, string, string, Task<string>> Call)[]
            {
                ("Bing", TryBingTranslateAsync),
                ("GoogleClients5", TryGoogleClients5Async),
                ("GoogleGtx", TryGoogleGtxAsync),
                ("MyMemory", TryMyMemoryTranslateAsync)
            };

            foreach (var engine in engines)
            {
                try
                {
                    string translated = await engine.Call(text, sourceLang, targetLang);
                    if (!string.IsNullOrWhiteSpace(translated))
                        return (true, translated, null);
                }
                catch (Exception ex)
                {
                    LogService.Error($"{engine.Name} translate failed", ex);
                }
            }

            return (false, string.Empty, "翻译服务暂时不可用（在线通道均不可达，请检查网络或代理状态）。");
        }

        private static async Task<string> TryBingTranslateAsync(string text, string sl, string tl)
        {
            string bingFrom = sl.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-Hans" : "auto-detect";
            string bingTo = tl.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-Hans" : "en";

            for (int attempt = 0; attempt < 2; attempt++)
            {
                var session = await GetBingSessionAsync(forceRefresh: attempt > 0);
                string url = $"https://cn.bing.com/ttranslatev3?isVertical=1&IG={Uri.EscapeDataString(session.ig)}&IID={Uri.EscapeDataString(session.iid)}.1";

                using var req = new HttpRequestMessage(HttpMethod.Post, url);
                req.Headers.TryAddWithoutValidation("Referer", "https://cn.bing.com/translator");
                req.Headers.TryAddWithoutValidation("Origin", "https://cn.bing.com");
                req.Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["fromLang"] = bingFrom,
                    ["text"] = text,
                    ["to"] = bingTo,
                    ["token"] = session.token,
                    ["key"] = session.key,
                    ["tryFetchingGenderDebiasedTranslations"] = "true"
                });

                using var resp = await _bingHttp.SendAsync(req);
                if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
                    continue;

                resp.EnsureSuccessStatusCode();
                string json = await resp.Content.ReadAsStringAsync();

                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                {
                    // Bing returns an object with errorMessage/statusCode when the cached token expires.
                    continue;
                }

                var first = doc.RootElement[0];
                if (first.TryGetProperty("translations", out var translations)
                    && translations.ValueKind == JsonValueKind.Array
                    && translations.GetArrayLength() > 0
                    && translations[0].TryGetProperty("text", out var textProp)
                    && textProp.ValueKind == JsonValueKind.String)
                {
                    return textProp.GetString()?.Trim() ?? string.Empty;
                }
            }

            return string.Empty;
        }

        private static async Task<(string ig, string iid, string key, string token)> GetBingSessionAsync(bool forceRefresh)
        {
            if (!forceRefresh
                && !string.IsNullOrEmpty(_bingToken)
                && (DateTime.UtcNow - _bingTokenFetchedAtUtc) < BingTokenTtl)
            {
                return (_bingIg, _bingIid, _bingKey, _bingToken);
            }

            await _bingTokenLock.WaitAsync();
            try
            {
                if (!forceRefresh
                    && !string.IsNullOrEmpty(_bingToken)
                    && (DateTime.UtcNow - _bingTokenFetchedAtUtc) < BingTokenTtl)
                {
                    return (_bingIg, _bingIid, _bingKey, _bingToken);
                }

                string html = await _bingHttp.GetStringAsync("https://cn.bing.com/translator");
                string ig = Regex.Match(html, @"IG:""([^""]+)""").Groups[1].Value;
                string iid = Regex.Match(html, @"data-iid=""([^""]+)""").Groups[1].Value;
                if (string.IsNullOrEmpty(iid)) iid = "translator.5023";

                var abuseMatch = Regex.Match(html, @"params_AbusePreventionHelper\s*=\s*\[(\d+)\s*,\s*""([^""]+)""");
                if (string.IsNullOrEmpty(ig) || !abuseMatch.Success)
                {
                    throw new InvalidOperationException("Failed to extract Bing translator session token.");
                }

                _bingIg = ig;
                _bingIid = iid;
                _bingKey = abuseMatch.Groups[1].Value;
                _bingToken = abuseMatch.Groups[2].Value;
                _bingTokenFetchedAtUtc = DateTime.UtcNow;

                return (_bingIg, _bingIid, _bingKey, _bingToken);
            }
            finally
            {
                _bingTokenLock.Release();
            }
        }

        private static async Task<string> TryGoogleClients5Async(string text, string sl, string tl)
        {
            const string url = "https://clients5.google.com/translate_a/t?client=dict-chrome-ex";
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["sl"] = sl,
                ["tl"] = tl,
                ["q"] = text
            });

            using var resp = await _http.PostAsync(url, content);
            resp.EnsureSuccessStatusCode();
            string json = await resp.Content.ReadAsStringAsync();

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                return string.Empty;

            var first = doc.RootElement[0];
            if (first.ValueKind == JsonValueKind.String)
                return first.GetString()?.Trim() ?? string.Empty;

            // When sl=auto, clients5 can return [["translated", "detected_lang"]].
            if (first.ValueKind == JsonValueKind.Array && first.GetArrayLength() > 0 && first[0].ValueKind == JsonValueKind.String)
                return first[0].GetString()?.Trim() ?? string.Empty;

            return string.Empty;
        }

        private static async Task<string> TryGoogleGtxAsync(string text, string sl, string tl)
        {
            const string url = "https://translate.googleapis.com/translate_a/single?client=gtx&dt=t";
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["sl"] = sl,
                ["tl"] = tl,
                ["q"] = text
            });

            using var resp = await _http.PostAsync(url, content);
            resp.EnsureSuccessStatusCode();
            string json = await resp.Content.ReadAsStringAsync();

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
            if (text.Length > 500)
                return string.Empty;

            string sCode = sl.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-CN" : "en";
            string tCode = tl.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-CN" : "en";
            string url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={sCode}|{tCode}";
            string json = await _http.GetStringAsync(url);

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("responseStatus", out var statusProp)
                && statusProp.ValueKind == JsonValueKind.Number
                && statusProp.GetInt32() == 429)
            {
                return string.Empty;
            }

            if (doc.RootElement.TryGetProperty("responseData", out var respData)
                && respData.TryGetProperty("translatedText", out var transProp)
                && transProp.ValueKind == JsonValueKind.String)
            {
                string result = transProp.GetString()?.Trim() ?? string.Empty;
                if (result.Contains("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase))
                    return string.Empty;
                return result;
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
