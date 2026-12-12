using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.IO;

namespace CadAssistant
{
    // Serve embedded assets on one isolated origin. No listening port or disk URL.
    internal static class LocalPage
    {
        private const string Origin = "https://assistant.invalid/";
        internal const string Url = Origin + "index.html";
        private static readonly Dictionary<string, string> Types = new Dictionary<string, string>
        {
            [".html"] = "text/html; charset=utf-8",
            [".js"] = "text/javascript; charset=utf-8",
            [".css"] = "text/css; charset=utf-8",
            [".ico"] = "image/x-icon",
            [".png"] = "image/png",
            [".svg"] = "image/svg+xml"
        };

        internal static void Configure(CoreWebView2 core, CoreWebView2Environment env)
        {
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = true;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Url;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                var url = e.Request.Uri;
                if (url.StartsWith(Origin, StringComparison.Ordinal)
                    && Types.TryGetValue(Path.GetExtension(url), out var contentType))
                {
                    var asset = typeof(LocalPage).Assembly.GetManifestResourceStream("UI/" + url.Substring(Origin.Length));
                    if (asset != null)
                    {
                        // WebView2 reads this stream asynchronously after the event returns.
                        e.Response = env.CreateWebResourceResponse(asset, 200, "OK",
                            "Content-Type: " + contentType + "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
                        return;
                    }
                }
                e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "");
            };
        }
    }
}
