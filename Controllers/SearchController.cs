using MediaManager.Filters;
using MediaManager.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Mvc;

namespace MediaManager.Controllers
{
    /// <summary>
    /// Search page: finds photos, videos, audio and documents in any folder of the library by name, from the menu's
    /// search box. Works from the library index (Models/LibraryIndex.cs), so it doesn't walk the drive on every search.
    /// Every word typed must appear in the file's name or its folder path, in any order. Owner only.
    /// </summary>
    [AuthFilter]
    public class SearchController : Controller
    {
        private const int MaxShown = 300;

        public ActionResult Index(string q, bool refresh = false)
        {
            q = (q ?? "").Trim();
            ViewBag.Query = q;
            string[] words = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
                return View(new List<RecentController.Item>());

            var snap = LibraryIndex.Get(refresh);
            var found = snap.Files
                .Where(f => f.Kind != null && words.All(w =>
                    f.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0
                    || f.Folder.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                // Name matches first (every word in the name itself), then newest first
                .OrderByDescending(f => words.All(w => f.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                .ThenByDescending(f => f.Created)
                .ToList();

            ViewBag.Total = found.Count;
            ViewBag.BuiltAt = snap.BuiltAt;
            return View(found.Take(MaxShown).Select(f =>
            {
                string relative = (f.Folder.Length == 0 ? "" : f.Folder + "/") + f.Name;
                return new RecentController.Item
                {
                    Folder = f.Folder,
                    Name = f.Name,
                    Kind = f.Kind,
                    Size = f.Size,
                    Added = f.Created,
                    Url = MediaPaths.UrlFor(relative),
                    Thumb = f.Kind == MediaKind.Image || f.Kind == MediaKind.Video ? Thumbnails.UrlFor(Url, f.Folder, f.Name) : null
                };
            }).ToList());
        }
    }
}
