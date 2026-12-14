using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RefScrn.Services
{
    public static class ImageHelper
    {
        public static BitmapSource PreprocessForOcr(BitmapSource source)
        {
            if (source == null) return null;

            int width = source.PixelWidth;
            int height = source.PixelHeight;

            // Ensure we are working with a known format (Bgra32)
            FormatConvertedBitmap fcb = new FormatConvertedBitmap();
            fcb.BeginInit();
            fcb.Source = source;
            fcb.DestinationFormat = PixelFormats.Bgra32;
            fcb.EndInit();

            int stride = (width * 32 + 7) / 8;
            byte[] pixels = new byte[height * stride];
            fcb.CopyPixels(pixels, stride, 0);

            // Calculate average luminance to detect dark background
            long totalLum = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                byte b = pixels[i];
                byte g = pixels[i + 1];
                byte r = pixels[i + 2];
                int lum = (r * 299 + g * 587 + b * 114) / 1000;
                totalLum += lum;
            }
            
            bool isDarkMode = (totalLum / (width * height)) < 128;

            byte[] newPixels = new byte[pixels.Length];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                byte b = pixels[i];
                byte g = pixels[i + 1];
                byte r = pixels[i + 2];
                
                // Convert to grayscale
                byte lum = (byte)((r * 299 + g * 587 + b * 114) / 1000);
                
                // Invert if dark mode (so text becomes black, background white)
                if (isDarkMode)
                {
                    lum = (byte)(255 - lum);
                }
                
                // Contrast enhancement (Thresholding to binarize)
                // Use a standard threshold of 128
                lum = (byte)(lum > 128 ? 255 : 0);

                newPixels[i] = lum;       // B
                newPixels[i + 1] = lum;   // G
                newPixels[i + 2] = lum;   // R
                newPixels[i + 3] = 255;   // A
            }

            var writeableBitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            writeableBitmap.WritePixels(new System.Windows.Int32Rect(0, 0, width, height), newPixels, stride, 0);

            return writeableBitmap;
        }
    }
}
