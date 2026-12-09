using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace MediaManager.Models
{
    /// <summary>
    /// "Suggest" on the View page's caption box: asks a language model for a top / bottom caption from what the
    /// user typed, and (for a vision model) the picture itself.
    ///
    /// Talks to any OpenAI-compatible chat endpoint: Ollama on this machine by default
    /// (http://localhost:11434/v1), or LM Studio, llama.cpp, or a hosted service. Set in Site.config:
    /// CaptionAiUrl, CaptionAiModel, CaptionAiKey (only hosted services need a key), CaptionAiSendImage.
    /// </summary>
    public static class CaptionWriter
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };

        /// <summary>Longest side of the picture sent to the model: plenty for it to see what's in it, and quick.</summary>
        private const int PreviewSize = 768;

        private const string SystemPrompt =
            "You write short, punchy captions to overlay on pictures, meme style. " +
            "Follow the user's request for tone and subject. Reply with JSON only, no other text: " +
            "{\"top\": \"...\", \"bottom\": \"...\"}. Each part is at most about 12 words; either may be empty.";

        public class Suggestion
        {
            public string Top { get; set; }
            public string Bottom { get; set; }
            public string Error { get; set; }
        }

        /// <param name="styleNotes">The owner's saved caption style (AppValues.CaptionStyleNotes), followed on every caption.</param>
        public static async Task<Suggestion> SuggestAsync(string picturePath, string request, string styleNotes = null)
        {
            string systemPrompt = string.IsNullOrWhiteSpace(styleNotes)
                ? SystemPrompt
                : SystemPrompt + "\n\nAlways follow this house style for captions:\n" + styleNotes.Trim();

            if (string.IsNullOrWhiteSpace(request))
                request = "Write a funny caption for this picture.";
            if (request.Length > 1000)
                request = request.Substring(0, 1000);

            object userContent = request;
            if (SiteSettings.CaptionAiSendImage)
            {
                string dataUrl = PreviewDataUrl(picturePath);
                if (dataUrl != null)
                    userContent = new object[]
                    {
                        new { type = "text", text = request },
                        new { type = "image_url", image_url = new { url = dataUrl } }
                    };
            }

            var body = new
            {
                model = SiteSettings.CaptionAiModel,
                temperature = 0.9,
                messages = new object[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userContent }
                }
            };

            string url = SiteSettings.CaptionAiUrl.TrimEnd('/') + "/chat/completions";
            using (var message = new HttpRequestMessage(HttpMethod.Post, url))
            {
                message.Content = new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json");
                if (!string.IsNullOrEmpty(SiteSettings.CaptionAiKey))
                    message.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", SiteSettings.CaptionAiKey);

                HttpResponseMessage response;
                try
                {
                    response = await Http.SendAsync(message).ConfigureAwait(false);
                }
                catch (HttpRequestException)
                {
                    return new Suggestion { Error = "Couldn't reach the caption AI at " + SiteSettings.CaptionAiUrl + ". Is Ollama running?" };
                }
                catch (TaskCanceledException)
                {
                    return new Suggestion { Error = "The caption AI took too long to answer." };
                }

                using (response)
                {
                    string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                        return new Suggestion { Error = "The caption AI said " + (int)response.StatusCode + ": " + Shorten(json) };

                    string text;
                    try
                    {
                        text = (string)JObject.Parse(json).SelectToken("choices[0].message.content");
                    }
                    catch (JsonException)
                    {
                        return new Suggestion { Error = "The caption AI sent something that isn't JSON." };
                    }
                    return Parse(text);
                }
            }
        }

        /// <summary>Reads {"top","bottom"} out of the reply, tolerating code fences or chatter around it.</summary>
        internal static Suggestion Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return new Suggestion { Error = "The caption AI didn't write anything." };

            int start = text.IndexOf('{'), end = text.LastIndexOf('}');
            if (start >= 0 && end > start)
            {
                try
                {
                    var obj = JObject.Parse(text.Substring(start, end - start + 1));
                    return new Suggestion { Top = (string)obj["top"] ?? "", Bottom = (string)obj["bottom"] ?? "" };
                }
                catch (JsonException) { }
            }
            // Not JSON: use the whole reply as the bottom caption
            return new Suggestion { Top = "", Bottom = text.Trim().Trim('"') };
        }

        /// <summary>The picture, upright and shrunk, as a JPEG data: URL; null if Windows can't read it.</summary>
        private static string PreviewDataUrl(string path)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var image = Image.FromStream(stream, false, false))
                {
                    var turn = Thumbnails.RotationFor(image);
                    double scale = Math.Min(1.0, PreviewSize / (double)Math.Max(image.Width, image.Height));
                    int w = Math.Max(1, (int)(image.Width * scale)), h = Math.Max(1, (int)(image.Height * scale));
                    using (var bitmap = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                    {
                        using (var g = Graphics.FromImage(bitmap))
                        {
                            g.Clear(Color.White);
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.DrawImage(image, 0, 0, w, h);
                        }
                        if (turn != RotateFlipType.RotateNoneFlipNone)
                            bitmap.RotateFlip(turn);

                        using (var output = new MemoryStream())
                        {
                            var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                            using (var parameters = new EncoderParameters(1))
                            {
                                parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
                                bitmap.Save(output, jpeg, parameters);
                            }
                            return "data:image/jpeg;base64," + Convert.ToBase64String(output.ToArray());
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is OutOfMemoryException || ex is ArgumentException || ex is ExternalException || ex is IOException)
            {
                return null; // the model still gets the request, just not the picture
            }
        }

        private static string Shorten(string s) => s == null ? "" : s.Length > 300 ? s.Substring(0, 300) + "..." : s;
    }
}
