using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace MediaManager.Models
{
    /// <summary>
    /// "Save captioned copy" on the View page: writes the picture with meme-style text on it (bold white letters
    /// with a black outline, at the top and / or bottom) next to the original, which is never changed.
    /// The picture is drawn upright the way the browser shows it. Saved as PNG if the original is a PNG (keeps
    /// transparency), otherwise as a high-quality JPEG. Pictures Windows can't read (WebP, HEIC) are first turned
    /// into a JPEG by ffmpeg.
    /// </summary>
    public static class CaptionedCopy
    {
        public const int MaxCaptionLength = 300;

        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(2);
        private const long JpegQuality = 95;

        /// <summary>Fonts tried in order; the first one installed is used.</summary>
        private static readonly string[] FontFamilies = { "Impact", "Arial Black", "Arial" };

        public static string CopyExtension(string fileName)
        {
            return Path.GetExtension(fileName).Equals(".png", StringComparison.OrdinalIgnoreCase) ? ".png" : ".jpg";
        }

        /// <summary>Returns null when it worked, or why it didn't (nothing is left behind then).</summary>
        public static async Task<string> MakeAsync(string sourcePath, string targetPath, string top, string bottom)
        {
            top = Clean(top);
            bottom = Clean(bottom);
            if (top.Length == 0 && bottom.Length == 0)
                return "Type a caption first.";

            await Gate.WaitAsync().ConfigureAwait(false);
            string tempJpeg = null;
            try
            {
                Image original;
                try
                {
                    original = Load(sourcePath);
                }
                catch (Exception ex) when (ex is OutOfMemoryException || ex is ArgumentException || ex is ExternalException)
                {
                    // Windows can't read it (WebP, HEIC...): ffmpeg makes a JPEG we can draw on
                    tempJpeg = Path.Combine(Path.GetTempPath(), "mm-caption-" + Guid.NewGuid().ToString("N") + ".jpg");
                    string error = await RotatedCopy.MakeAsync(sourcePath, tempJpeg, 0).ConfigureAwait(false);
                    if (error != null)
                        return error;
                    original = Load(tempJpeg);
                }

                using (original)
                {
                    var upright = Thumbnails.RotationFor(original);
                    if (upright != RotateFlipType.RotateNoneFlipNone)
                        original.RotateFlip(upright);

                    bool png = Path.GetExtension(targetPath).Equals(".png", StringComparison.OrdinalIgnoreCase);
                    using (var canvas = new Bitmap(original.Width, original.Height, png ? PixelFormat.Format32bppArgb : PixelFormat.Format24bppRgb))
                    {
                        using (var g = Graphics.FromImage(canvas))
                        {
                            if (!png)
                                g.Clear(Color.White); // see-through parts of a GIF would come out black in a JPEG
                            g.DrawImage(original, new Rectangle(0, 0, original.Width, original.Height));
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

                            if (top.Length > 0)
                                DrawCaption(g, canvas.Width, canvas.Height, top, atTop: true);
                            if (bottom.Length > 0)
                                DrawCaption(g, canvas.Width, canvas.Height, bottom, atTop: false);
                        }

                        if (png)
                            canvas.Save(targetPath, ImageFormat.Png);
                        else
                        {
                            var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                            using (var parameters = new EncoderParameters(1))
                            {
                                parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, JpegQuality);
                                canvas.Save(targetPath, jpeg, parameters);
                            }
                        }
                    }
                }

                File.SetLastWriteTimeUtc(targetPath, File.GetLastWriteTimeUtc(sourcePath)); // sorts with the original by date
                return null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is OutOfMemoryException
                                       || ex is ArgumentException || ex is ExternalException)
            {
                TryDelete(targetPath);
                return "Couldn't write the captioned copy: " + ex.Message;
            }
            finally
            {
                if (tempJpeg != null)
                    TryDelete(tempJpeg);
                Gate.Release();
            }
        }

        /// <summary>One line, trimmed, capped; meme captions are upper case.</summary>
        public static string Clean(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "";
            text = string.Join(" ", text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            if (text.Length > MaxCaptionLength)
                text = text.Substring(0, MaxCaptionLength);
            return text.ToUpperInvariant();
        }

        private static Image Load(string path)
        {
            // Read into memory so the file isn't held open (and RotateFlip works on a copy we own)
            byte[] bytes = File.ReadAllBytes(path);
            using (var stream = new MemoryStream(bytes))
            using (var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true))
                return new Bitmap(image).WithProperties(image);
        }

        private static Bitmap WithProperties(this Bitmap bitmap, Image from)
        {
            foreach (var item in from.PropertyItems)
            {
                try { bitmap.SetPropertyItem(item); }
                catch (ArgumentException) { }
            }
            return bitmap;
        }

        /// <summary>
        /// Wraps the text to the picture's width and shrinks it until it fits in about a quarter of the height,
        /// then draws it white with a black outline.
        /// </summary>
        private static void DrawCaption(Graphics g, int width, int height, string text, bool atTop)
        {
            var family = PickFamily();
            float margin = Math.Max(4f, width * 0.03f);
            float boxWidth = width - 2 * margin;
            float maxBoxHeight = height * 0.28f;

            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = atTop ? StringAlignment.Near : StringAlignment.Far })
            {
                // Largest size whose wrapped text fits; start near a tenth of the height
                float emSize = Math.Max(12f, Math.Min(height / 8f, width / 6f));
                SizeF measured;
                while (true)
                {
                    using (var font = new Font(family, emSize, FontStyle.Bold, GraphicsUnit.Pixel))
                        measured = g.MeasureString(text, font, new SizeF(boxWidth, float.MaxValue), format);
                    if ((measured.Height <= maxBoxHeight && measured.Width <= boxWidth) || emSize <= 10f)
                        break;
                    emSize *= 0.9f;
                }

                float y = atTop ? margin : height - margin - measured.Height;
                var box = new RectangleF(margin, y, boxWidth, measured.Height + 2);
                format.LineAlignment = StringAlignment.Near;

                using (var path = new GraphicsPath())
                {
                    path.AddString(text, family, (int)FontStyle.Bold, emSize, box, format);
                    using (var outline = new Pen(Color.Black, Math.Max(2f, emSize / 8f)) { LineJoin = LineJoin.Round })
                        g.DrawPath(outline, path);
                    g.FillPath(Brushes.White, path);
                }
            }
        }

        private static FontFamily PickFamily()
        {
            using (var installed = new InstalledFontCollection())
            {
                foreach (string name in FontFamilies)
                    if (installed.Families.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                        return new FontFamily(name);
            }
            return FontFamily.GenericSansSerif;
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
