using System;
using System.Configuration;
using System.IO;

namespace MediaManager.Models
{
    /// <summary>
    /// Settings that may differ per IIS site. Each site's app folder has its own Site.config
    /// (not in git, not published) which overrides the defaults in Web.config.
    /// </summary>
    public static class SiteSettings
    {
        public static string SiteName => Get("SiteName", "Media Manager");

        /// <summary>
        /// Hash of the owner password (see PasswordHasher; make one with deploy\New-PasswordHash.ps1), or null if
        /// Site.config doesn't set one. There is deliberately no built-in default: with none set, nobody can log in.
        /// </summary>
        public static string LoginPasswordHash => Get("LoginPasswordHash", null);

        /// <summary>Hash of the guest password (same format), or null if this site has no guest login.</summary>
        public static string GuestPasswordHash => Get("GuestPasswordHash", null);

        /// <summary>Folder (relative to the media root) where Images uploads are saved, e.g. "Guest Uploads".</summary>
        /// <summary>
        /// Guests may open every file below this folder (Filters/MediaAuthModule.cs), so a value that means the top
        /// of the library ("/", "\", ".") falls back to the default instead of opening everything to guests.
        /// </summary>
        public static string ImageUploadFolder
        {
            get
            {
                string folder = MediaPaths.NormalizeFolder(Get("ImageUploadFolder", DefaultImageUploadFolder));
                return folder.Length == 0 || folder == "." ? DefaultImageUploadFolder : folder;
            }
        }

        private const string DefaultImageUploadFolder = "Guest Uploads";

        /// <summary>Browser URL of an uploaded image.</summary>
        public static string ImageUrl(string fileName) => MediaPaths.UrlFor(ImageUploadFolder + "/" + fileName);

        /// <summary>Largest file the owner can upload (Add Media, Guest Uploads page). Site.config: MaxUploadMB, default 20 GB.</summary>
        public static long MaxUploadBytes => GetMegabytes("MaxUploadMB", 20 * 1024);

        /// <summary>Largest image a guest can upload. Site.config: GuestMaxUploadMB, default 50 MB.</summary>
        public static long GuestMaxUploadBytes => GetMegabytes("GuestMaxUploadMB", 50);

        /// <summary>
        /// How long a login lasts without being used, in minutes. Site.config: LoginHours (decimals allowed, e.g. 0.5),
        /// default 12 hours. Playing videos and loading pictures count as use.
        /// </summary>
        public static int LoginMinutes
        {
            get
            {
                double hours = double.TryParse(ConfigurationManager.AppSettings["LoginHours"], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var h) && h > 0 ? h : 12;
                return (int)Math.Max(1, Math.Min(hours * 60, 30 * 24 * 60)); // 1 minute to 30 days
            }
        }

        /// <summary>Folder containing ffmpeg.exe, ffprobe.exe and yt-dlp.exe.</summary>
        public static string ToolsFolder => Get("ToolsFolder", @"C:\Tools\");

        // Optional pages, switched per site with <add key="Feature:Name" value="true|false" /> in Site.config.
        // Off unless turned on:
        public static bool StorageRandomEnabled => IsFeatureEnabled("StorageRandom", false);

        /// <summary>Links to folders and files carry a token instead of their names (Models/HiddenNames.cs).</summary>
        public static bool HideNamesEnabled => IsFeatureEnabled("HideNames", false);

        /// <summary>Audio + Video Downloader (yt-dlp). Off by default: turn on per site in Site.config.</summary>
        public static bool DownloadersEnabled => IsFeatureEnabled("Downloaders", false);

        // On unless turned off:
        /// <summary>The Guest Uploads page (ImagesController). Key kept as "Images" so existing Site.config files still work.</summary>
        public static bool ImagesEnabled => IsFeatureEnabled("Images", true);

        public static bool IsFeatureEnabled(string feature, bool enabledByDefault)
        {
            return bool.TryParse(ConfigurationManager.AppSettings["Feature:" + feature], out var value) ? value : enabledByDefault;
        }

        // Caption suggestions (Models/CaptionWriter.cs): any OpenAI-compatible chat endpoint. Defaults to Ollama on this machine.
        public static string CaptionAiUrl => Get("CaptionAiUrl", "http://localhost:11434/v1");
        public static string CaptionAiModel => Get("CaptionAiModel", "gemma3:12b");
        public static string CaptionAiKey => Get("CaptionAiKey", null);
        /// <summary>Send the picture to the model too (needs a vision model). Default true.</summary>
        public static bool CaptionAiSendImage => !bool.TryParse(ConfigurationManager.AppSettings["CaptionAiSendImage"], out var v) || v;

        public static string FfmpegPath => Path.Combine(ToolsFolder, "ffmpeg.exe");

        public static string FfprobePath => Path.Combine(ToolsFolder, "ffprobe.exe");

        public static string YtDlpPath => Path.Combine(ToolsFolder, "yt-dlp.exe");

        /// <summary>JavaScript runtime yt-dlp needs for YouTube; used when present in ToolsFolder.</summary>
        public static string DenoPath => Path.Combine(ToolsFolder, "deno.exe");

        private static long GetMegabytes(string key, long fallbackMb)
        {
            long mb = long.TryParse(ConfigurationManager.AppSettings[key], out var v) && v > 0 ? v : fallbackMb;
            return mb * 1024 * 1024;
        }

        private static string Get(string key, string fallback)
        {
            var value = ConfigurationManager.AppSettings[key];
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        }
    }
}
