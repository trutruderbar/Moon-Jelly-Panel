using System;

namespace JellyPanel
{
    static class BrowserStoragePolicy
    {
        public static bool Youtube(string address)
        {
            Uri uri;
            return Uri.TryCreate(address, UriKind.Absolute, out uri) && (uri.Scheme == "https" || uri.Scheme == "http") &&
                (uri.Host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase));
        }
        public static bool OfflineWorker(string address)
        {
            Uri uri;
            return Youtube(address) && Uri.TryCreate(address, UriKind.Absolute, out uri) && uri.AbsolutePath == "/sw.js";
        }
    }
}
