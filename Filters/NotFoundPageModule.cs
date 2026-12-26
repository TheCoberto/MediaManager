using MediaManager.Models;
using System;
using System.IO;
using System.Linq;
using System.Web;

namespace MediaManager.Filters
{
    /// <summary>
    /// Shows the site's own "not found" page instead of IIS's or ASP.NET's, whichever part said 404: an unknown
    /// address, an action's HttpNotFound(), a switched-off feature or a missing file.
    ///
    /// Only for someone opening a page: pictures, videos and background requests keep their plain 404. The status
    /// stays 404 either way. Registered in Web.config without a preCondition, so it also sees the files IIS serves.
    /// </summary>
    public class NotFoundPageModule : IHttpModule
    {
        public void Init(HttpApplication application)
        {
            application.Error += (sender, e) => QuietNotFound(((HttpApplication)sender).Context);
            application.EndRequest += (sender, e) => ShowPage(((HttpApplication)sender).Context);
        }

        public void Dispose()
        {
        }

        /// <summary>
        /// An address no controller or action answers to is thrown as an error, which ASP.NET would show with its
        /// own page. Make it an ordinary 404 answer, so ShowPage handles it like the others.
        /// </summary>
        private static void QuietNotFound(HttpContext context)
        {
            if (!IsPageVisit(context.Request) || !(context.Error is HttpException error) || error.GetHttpCode() != 404)
                return;

            context.ClearError();
            context.Response.Clear();
            context.Response.StatusCode = 404;
            context.ApplicationInstance.CompleteRequest();
        }

        private static void ShowPage(HttpContext context)
        {
            var response = context.Response;
            if (response.StatusCode != 404 || response.HeadersWritten || !IsPageVisit(context.Request))
                return;

            // Same build for every site; the page follows the site's name.
            bool secret = SiteSettings.SiteName.IndexOf("secret", StringComparison.OrdinalIgnoreCase) >= 0;
            string file = context.Server.MapPath(secret ? "~/Views/Shared/NotFoundSecret.html" : "~/Views/Shared/NotFound.html");
            string html = File.ReadAllText(file)
                .Replace("{{SiteName}}", HttpUtility.HtmlEncode(SiteSettings.SiteName))
                .Replace("{{Home}}", HttpUtility.HtmlAttributeEncode(VirtualPathUtility.ToAbsolute("~/")));

            response.Clear();
            response.StatusCode = 404;
            response.TrySkipIisCustomErrors = true; // keep our page, not IIS's
            response.ContentType = "text/html";
            response.Charset = "utf-8";
            response.Cache.SetCacheability(HttpCacheability.NoCache); // the address may exist later
            response.Write(html);
        }

        /// <summary>True when a browser is opening this address as a page (not an img, video or script request).</summary>
        private static bool IsPageVisit(HttpRequest request)
        {
            return request.HttpMethod == "GET"
                && request.Headers["X-Requested-With"] != "XMLHttpRequest"
                && (request.AcceptTypes ?? new string[0]).Any(t => t.StartsWith("text/html", StringComparison.OrdinalIgnoreCase));
        }
    }
}
