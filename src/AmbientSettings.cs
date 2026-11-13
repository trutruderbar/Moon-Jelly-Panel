using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace JellyPanel
{
    sealed class AmbientSettings
    {
        public const string ExtensionId = "paponcgjfojgemddooebbgniglhkajkj";
        public const string ImportMarker = "jellypanel-import-sha256";
        public string FilePath, Hash;
        public Dictionary<string, object> Expected;

        public static AmbientSettings Read(string file)
        {
            if (new FileInfo(file).Length > 131072) throw new InvalidDataException("Ambient 設定檔過大");
            var text = File.ReadAllText(file, Encoding.UTF8);
            var source = Json.Obj(Json.Parse(text));
            if (source == null || source.Count == 0 || source.Count > 512) throw new InvalidDataException("Ambient 設定必須是非空的 JSON 物件");
            var expected = new Dictionary<string, object>();
            foreach (var item in source)
            {
                if (!Regex.IsMatch(item.Key, "^[a-zA-Z][a-zA-Z0-9.]{0,99}$")) throw new InvalidDataException("Ambient 設定名稱無效");
                if (!(item.Value is bool))
                {
                    if (!Number(item.Value)) throw new InvalidDataException("Ambient 設定值必須是布林或數字");
                    double number = Convert.ToDouble(item.Value);
                    if (double.IsNaN(number) || double.IsInfinity(number)) throw new InvalidDataException("Ambient 設定數字無效");
                }
                var key = "setting-" + (item.Key == "blur" ? "blur2" : item.Key);
                if (expected.ContainsKey(key)) throw new InvalidDataException("Ambient 設定名稱重複");
                expected.Add(key, item.Value);
            }
            string hash;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
            return new AmbientSettings { FilePath = Path.GetFullPath(file), Expected = expected, Hash = hash };
        }

        public void Verify(Dictionary<string, object> actual)
        {
            foreach (var item in Expected)
            {
                object value;
                if (actual == null || !actual.TryGetValue(item.Key, out value) || (item.Value is bool ? !(value is bool) || !item.Value.Equals(value) : !Number(value) || Convert.ToDouble(item.Value) != Convert.ToDouble(value)))
                    throw new InvalidDataException("Ambient 匯入設定不一致：" + item.Key.Substring(8));
            }
        }
        static bool Number(object value) { return value is int || value is long || value is double || value is decimal; }

        // Portable packages contain only code/assets and an explicit visual-settings export,
        // never a browser profile. Seed once into stable per-user storage for WebView2.
        public static bool SeedBundled(string bundleRoot, string userRoot)
        {
            var source = FindPackage(bundleRoot);
            if (source == null) return false;
            VerifyPackage(source);
            string export = Path.Combine(bundleRoot, "brave-settings.json");
            if (File.Exists(export)) Read(export);
            userRoot = Path.GetFullPath(userRoot);
            Directory.CreateDirectory(userRoot);
            string package = Path.Combine(userRoot, Path.GetFileName(source));
            if (!Directory.Exists(package))
            {
                string staging = Path.Combine(userRoot, "installing-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(staging);
                foreach (string part in new[] { "manifest.json", "options.html", "images", "scripts", "styles" })
                {
                    string item = Path.Combine(source, part), target = Path.Combine(staging, part);
                    if (File.Exists(item)) File.Copy(item, target);
                    else if (Directory.Exists(item)) CopyTree(item, target);
                }
                VerifyPackage(staging);
                // Both directory-move targets are constructed children of this explicit user root.
                string prefix = userRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!Path.GetFullPath(staging).StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !Path.GetFullPath(package).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new IOException("Ambient 安裝路徑無效");
                Directory.Move(staging, package);
            }
            string destination = Path.Combine(userRoot, "brave-settings.json");
            if (File.Exists(export) && !File.Exists(destination)) File.Copy(export, destination);
            string license = Path.Combine(bundleRoot, "LICENSE.txt");
            if (File.Exists(license) && !File.Exists(Path.Combine(userRoot, "LICENSE.txt"))) File.Copy(license, Path.Combine(userRoot, "LICENSE.txt"));
            return true;
        }
        static void CopyTree(string source, string destination)
        {
            if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) throw new IOException("Ambient 套件不能包含連結目錄");
            Directory.CreateDirectory(destination);
            foreach (string file in Directory.GetFiles(source))
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new IOException("Ambient 套件不能包含連結檔案");
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
            }
            foreach (string directory in Directory.GetDirectories(source)) CopyTree(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }

        public static string FindPackage(string root)
        {
            if (!Directory.Exists(root)) return null;
            return Directory.GetDirectories(root).Select(path => new { Path = path, Version = ParseVersion(Path.GetFileName(path)) })
                .Where(item => item.Version != null && File.Exists(Path.Combine(item.Path, "manifest.json")))
                .OrderByDescending(item => item.Version).Select(item => item.Path).FirstOrDefault();
        }
        public static void VerifyPackage(string folder)
        {
            var manifest = Json.Obj(Json.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json"))));
            byte[] key;
            try { key = Convert.FromBase64String(Json.Str(manifest, "key", "")); }
            catch (FormatException) { throw new InvalidDataException("Ambient 擴充功能金鑰無效"); }
            byte[] digest;
            using (var sha = SHA256.Create()) digest = sha.ComputeHash(key);
            string id = new string(digest.Take(16).SelectMany(value => new[] { (char)('a' + (value >> 4)), (char)('a' + (value & 15)) }).ToArray());
            if (id != ExtensionId) throw new InvalidDataException("這不是 Ambient light for YouTube 的套件");
        }
        static Version ParseVersion(string value) { Version version; return Version.TryParse(value, out version) ? version : null; }
    }
}
