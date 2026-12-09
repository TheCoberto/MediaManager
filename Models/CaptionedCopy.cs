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

        /// <summary>Fonts the caption box offers (the View page lists the same ones). Falls back to the next installed one.</summary>
        public static readonly string[] Fonts = { "Impact", "Arial Black", "Arial", "Comic Sans MS", "Georgia", "Segoe Script", "Courier New" };

        /// <summary>How the caption looks: colours, font, size and capitals.</summary>
        public class Style
        {
            public Color Fill { get; set; } = Color.White;
            public Color Outline { get; set; } = Color.Black;
            public string Font { get; set; } = "Impact";
            /// <summary>Size relative to the default, 0.5 to 2.</summary>
            public float Scale { get; set; } = 1f;
            public bool Capitals { get; set; } = true;

            /// <summary>The style from the View page's controls; anything missing or invalid keeps its default.</summary>
            public static Style From(string fill, string outline, string font, string size, bool? capitals)
            {
                var style = new Style();
                style.Fill = ParseColor(fill) ?? style.Fill;
                style.Outline = ParseColor(outline) ?? style.Outline;
                if (Fonts.Contains(font, StringComparer.OrdinalIgnoreCase))
                    style.Font = font;
                if (float.TryParse(size, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s))
                    style.Scale = Math.Max(0.5f, Math.Min(2f, s));
                style.Capitals = capitals ?? true;
                return style;
            }

            /// <summary>"#rrggbb" to a colour, or null.</summary>
            private static Color? ParseColor(string hex)
            {
                if (hex == null || hex.Length != 7 || hex[0] != '#')
                    return null;
                return int.TryParse(hex.Substring(1), System.Globalization.NumberStyles.HexNumber, null, out int rgb)
                    ? Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255)
                    : (Color?)null;
            }
        }

        public static string CopyExtension(string fileName)
        {
            return Path.GetExtension(fileName).Equals(".png", StringComparison.OrdinalIgnoreCase) ? ".png" : ".jpg";
        }

        /// <summary>Returns null when it worked, or why it didn't (nothing is left behind then).</summary>
        public static async Task<string> MakeAsync(string sourcePath, string targetPath, string top, string bottom, Style style = null)
        {
            style = style ?? new Style();
            top = Clean(top, style.Capitals);
            bottom = Clean(bottom, style.Capitals);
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
                                DrawCaption(g, canvas.Width, canvas.Height, top, atTop: true, style);
                            if (bottom.Length > 0)
                                DrawCaption(g, canvas.Width, canvas.Height, bottom, atTop: false, style);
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

        /// <summary>One line, trimmed, capped; upper case unless the style says otherwise.</summary>
        public static string Clean(string text, bool capitals = true)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "";
            text = string.Join(" ", text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            if (text.Length > MaxCaptionLength)
                text = text.Substring(0, MaxCaptionLength);
            return capitals ? text.ToUpperInvariant() : text;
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
        private static void DrawCaption(Graphics g, int width, int height, string text, bool atTop, Style style)
        {
            var family = PickFamily(style.Font);
            float margin = Math.Max(4f, width * 0.03f);
            float boxWidth = width - 2 * margin;
            float maxBoxHeight = height * 0.28f * Math.Max(1f, style.Scale);

            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = atTop ? StringAlignment.Near : StringAlignment.Far })
            {
                // Largest size whose wrapped text fits; start near a tenth of the height, times the chosen size
                float emSize = Math.Max(12f, Math.Min(height / 8f, width / 6f) * style.Scale);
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
                    using (var outline = new Pen(style.Outline, Math.Max(2f, emSize / 8f)) { LineJoin = LineJoin.Round })
                        g.DrawPath(outline, path);
                    using (var fill = new SolidBrush(style.Fill))
                        g.FillPath(fill, path);
                }
            }
        }

        /// <summary>The chosen font if it's installed, else the first installed of the list.</summary>
        private static FontFamily PickFamily(string wanted)
        {
            using (var installed = new InstalledFontCollection())
            {
                foreach (string name in new[] { wanted }.Concat(Fonts))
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
