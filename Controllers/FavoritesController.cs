using MediaManager.Filters;
using MediaManager.Models;
using System;
using System.Linq;
using System.Web.Mvc;

namespace MediaManager.Controllers
{
    /// <summary>The owner's favorites (owner only: not marked [GuestAllowed]).</summary>
    [AuthFilter]
    public class FavoritesController : Controller
    {
        public class FavoriteView
        {
            public int FavoriteId { get; set; }
            public string Folder { get; set; }
            public string FileName { get; set; }
            public DateTime CreatedAt { get; set; }
            public bool Exists { get; set; }
            public string Url { get; set; }
            /// <summary>Thumbnail URL, or null to show the file itself.</summary>
            public string ThumbUrl { get; set; }
        }

        public ActionResult Index()
        {
            var items = Favorites.GetAll().Select(f =>
            {
                string path = MediaPaths.ResolveFile(f.Folder, f.FileName);
                bool exists = path != null && System.IO.File.Exists(path);
                return new FavoriteView
                {
                    FavoriteId = f.FavoriteId,
                    Folder = f.Folder,
                    FileName = f.FileName,
                    CreatedAt = f.CreatedAt,
                    Exists = exists,
                    Url = MediaPaths.UrlFor(f.Folder + "/" + f.FileName),
                    ThumbUrl = exists ? Thumbnails.UrlFor(Url, f.Folder, f.FileName) : null
                };
            }).ToList();

            ViewBag.Folders = FavoriteFolders.GetAll().Select(FolderView).ToList();
            return View(items);
        }

        public class FavoriteFolderView
        {
            public int FavoriteFolderId { get; set; }
            public string Folder { get; set; }
            public string Name { get; set; }
            public DateTime CreatedAt { get; set; }
            public bool Exists { get; set; }
            public int FileCount { get; set; }
            public int SubfolderCount { get; set; }
            /// <summary>A picture for the card (first file in name order that gets a thumbnail), or null.</summary>
            public string ThumbUrl { get; set; }
        }

        private FavoriteFolderView FolderView(FavoriteFolderItem f)
        {
            string path = MediaPaths.ResolveFolder(f.Folder);
            int slash = f.Folder.LastIndexOf('/');
            var view = new FavoriteFolderView
            {
                FavoriteFolderId = f.FavoriteFolderId,
                Folder = f.Folder,
                Name = slash < 0 ? f.Folder : f.Folder.Substring(slash + 1),
                CreatedAt = f.CreatedAt,
                Exists = path != null && System.IO.Directory.Exists(path)
            };
            if (!view.Exists)
                return view;

            try
            {
                var files = System.IO.Directory.EnumerateFiles(path).Where(MediaPaths.IsSupportedMedia)
                    .Select(System.IO.Path.GetFileName).OrderBy(n => n, NaturalStringComparer.Instance).ToList();
                view.FileCount = files.Count;
                view.SubfolderCount = System.IO.Directory.EnumerateDirectories(path)
                    .Count(d => !MediaPaths.IsExcludedFolder(System.IO.Path.GetFileName(d)));
                view.ThumbUrl = files.Take(20).Select(n => Thumbnails.UrlFor(Url, f.Folder, n)).FirstOrDefault(u => u != null);
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) { }
            return view;
        }

        /// <summary>Star / unstar a folder (the top folder can't be one).</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult SetFolder(string folder, bool favorite)
        {
            folder = MediaPaths.NormalizeFolder(folder);
            if (folder.Length == 0 || MediaPaths.ResolveFolder(folder) == null)
                return Json(new { success = false, message = "Invalid folder." });
            if (favorite && !System.IO.Directory.Exists(MediaPaths.ResolveFolder(folder)))
                return Json(new { success = false, message = "Folder not found." });

            FavoriteFolders.Set(folder, favorite);
            ActivityLog.Write(ActivityLog.Favorites, (favorite ? "Added the folder " : "Removed the folder ") + folder
                + (favorite ? " to favorites." : " from favorites."));
            return Json(new { success = true, favorite });
        }

        /// <summary>Remove a favorite folder by id (used for ones that have gone missing).</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult RemoveFolder(int id)
        {
            var gone = FavoriteFolders.Get(id);
            FavoriteFolders.RemoveById(id);
            if (gone != null)
                ActivityLog.Write(ActivityLog.Favorites, "Removed a missing folder from favorites: " + gone.Folder + ".");
            return Json(new { success = true });
        }

        /// <summary>Star / unstar a file.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult Set(string folder, string file, bool favorite)
        {
            string path = MediaPaths.ResolveFile(folder, file);
            if (path == null)
                return Json(new { success = false, message = "Invalid file." });
            if (favorite && !System.IO.File.Exists(path))
                return Json(new { success = false, message = "File not found." });

            Favorites.Set(folder, file, favorite);
            ActivityLog.Write(ActivityLog.Favorites, favorite ? "Added to favorites." : "Removed from favorites.", folder, file);
            return Json(new { success = true, favorite });
        }

        /// <summary>Remove a favorite by id (used for favorites whose file has gone missing).</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult Remove(int id)
        {
            var gone = Favorites.Get(id);
            Favorites.RemoveById(id);
            if (gone != null)
                ActivityLog.Write(ActivityLog.Favorites, "Removed a missing file from favorites: "
                    + (string.IsNullOrEmpty(gone.Folder) ? "" : gone.Folder + "/") + gone.FileName + ".");
            return Json(new { success = true });
        }
    }
}
