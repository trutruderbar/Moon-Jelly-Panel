using System;
using System.Collections.Generic;
using System.IO;

namespace JellyPanel
{
    static partial class NativeTests
    {
        static void Throws<T>(Action action, string message) where T : Exception
        {
            bool rejected = false;
            try { action(); } catch (Exception ex) { if (!(ex is T)) throw; rejected = true; }
            Check(rejected, message);
        }
        static void AmbientSettingsChecks()
        {
            string root = Path.Combine(Log.DataDir, "ambient-tests"); Directory.CreateDirectory(root);
            string file = Path.Combine(root, "settings.json");
            const string input = "{\"blur\":38,\"enabled\":true,\"headerFillOpacity\":-100,\"videoScale.THEATER\":112,\"videoShadowOpacity\":0.1}";
            File.WriteAllText(file, input);
            var settings = AmbientSettings.Read(file);
            Check(settings.Expected.Count == 5 && Json.Num(settings.Expected, "setting-blur2") == 38 && !settings.Expected.ContainsKey("setting-blur"), "Ambient export blur must map to its actual storage key");
            Check(Json.Num(settings.Expected, "setting-headerFillOpacity") == -100 && Json.Num(settings.Expected, "setting-videoScale.THEATER") == 112 && Json.Num(settings.Expected, "setting-videoShadowOpacity") == .1, "Ambient values and dotted view keys must remain exact");
            Check(File.ReadAllText(file) == input && AmbientSettings.Read(file).Hash == settings.Hash, "reading Ambient settings must be deterministic and preserve the source file");
            settings.Verify(new Dictionary<string, object>(settings.Expected));
            var mismatch = new Dictionary<string, object>(settings.Expected); mismatch["setting-enabled"] = 1;
            Throws<InvalidDataException>(() => settings.Verify(mismatch), "boolean Ambient settings cannot silently turn into numbers");
            mismatch = new Dictionary<string, object>(settings.Expected); mismatch["setting-blur2"] = 39;
            Throws<InvalidDataException>(() => settings.Verify(mismatch), "clamped or changed Ambient values must fail verification");
            mismatch = new Dictionary<string, object>(settings.Expected); mismatch["setting-blur2"] = "38";
            Throws<InvalidDataException>(() => settings.Verify(mismatch), "numeric Ambient preferences must not silently become strings");
            Throws<InvalidDataException>(() => settings.Verify(new Dictionary<string, object>()), "missing imported values must fail verification");
            foreach (string invalid in new[] { "{}", "[]", "{\"enabled\":\"true\"}", "{\"enabled\":null}", "{\"__proto__\":1}", "{\"blur\":1,\"blur2\":2}" })
            {
                File.WriteAllText(file, invalid);
                Throws<InvalidDataException>(() => AmbientSettings.Read(file), "invalid Ambient export must not be imported");
            }
            File.WriteAllText(file, new string(' ', 131073));
            Throws<InvalidDataException>(() => AmbientSettings.Read(file), "oversized Ambient exports must be rejected");
            Check(AmbientSettings.FindPackage(Path.Combine(root, "missing")) == null, "Ambient must remain optional when no package is prepared");
            foreach (string version in new[] { "2.9.0", "2.10.0", "invalid" })
            {
                var package = Path.Combine(root, version); Directory.CreateDirectory(package);
                File.WriteAllText(Path.Combine(package, "manifest.json"), "{\"key\":\"AQID\"}");
            }
            Check(Path.GetFileName(AmbientSettings.FindPackage(root)) == "2.10.0", "Ambient package selection must compare numeric versions");
            Throws<InvalidDataException>(() => AmbientSettings.VerifyPackage(Path.Combine(root, "2.10.0")), "an unrelated extension must be rejected before installation");
            var bundle = Path.Combine(root, "bundle"); var bundledPackage = Path.Combine(bundle, "2.38.17");
            Directory.CreateDirectory(Path.Combine(bundledPackage, "scripts"));
            File.Copy(Path.Combine(Log.DataDir, "ambient-manifest.json"), Path.Combine(bundledPackage, "manifest.json"));
            File.WriteAllText(Path.Combine(bundledPackage, "scripts", "fixture.js"), "bundled code");
            File.WriteAllText(Path.Combine(bundledPackage, "Cookies"), "must not copy");
            File.WriteAllText(Path.Combine(bundle, "brave-settings.json"), "{\"enabled\":true,\"blur\":38}");
            File.WriteAllText(Path.Combine(bundle, "LICENSE.txt"), "license fixture");
            var seeded = Path.Combine(root, "new-user");
            Check(AmbientSettings.SeedBundled(bundle, seeded), "a portable Ambient bundle must seed a fresh user without Brave");
            Check(File.Exists(Path.Combine(seeded, "2.38.17", "scripts", "fixture.js")) && !File.Exists(Path.Combine(seeded, "2.38.17", "Cookies")), "portable seeding must copy extension assets rather than profile data");
            Check(AmbientSettings.Read(Path.Combine(seeded, "brave-settings.json")).Expected.Count == 2 && File.Exists(Path.Combine(seeded, "LICENSE.txt")), "portable seeding must preserve its explicit preset and license");
            File.WriteAllText(Path.Combine(seeded, "brave-settings.json"), "{\"brightness\":73}");
            File.WriteAllText(Path.Combine(seeded, "2.38.17", "scripts", "fixture.js"), "installed code");
            AmbientSettings.SeedBundled(bundle, seeded);
            Check(File.ReadAllText(Path.Combine(seeded, "brave-settings.json")).Contains("73") && File.ReadAllText(Path.Combine(seeded, "2.38.17", "scripts", "fixture.js")) == "installed code", "relaunching a portable package must not overwrite existing user settings or installed extension contents");
            Check(!AmbientSettings.SeedBundled(Path.Combine(root, "no-bundle"), Path.Combine(root, "unused")) && !Directory.Exists(Path.Combine(root, "unused")), "an absent optional bundle must not create user data");
        }
    }
}
