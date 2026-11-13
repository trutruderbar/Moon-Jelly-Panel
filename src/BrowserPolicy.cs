using System;

namespace JellyPanel
{
    static class BrowserPolicy
    {
        public static string DesktopUrl(string address)
        {
            Uri uri;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || (uri.Scheme != "http" && uri.Scheme != "https")) return address;
            if (!string.Equals(uri.Host, "m.youtube.com", StringComparison.OrdinalIgnoreCase)) return address;
            var desktop = new UriBuilder(uri) { Host = "www.youtube.com" };
            return desktop.Uri.AbsoluteUri;
        }
    }
}
