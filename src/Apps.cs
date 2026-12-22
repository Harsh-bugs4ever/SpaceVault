using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SpaceVault
{
    sealed class AppInfo
    {
        public string Id, Name, Publisher, Version, Folder, Uninstall, Kind = "app", SizeFrom = "unknown", Evidence;
        public long Size; public DateTime? LastUsed, Installed; public bool Store, Running, Service, PartOfWindows;
        public string Family, UsageFolder, SharedWith;
    }

    /// <summary>Finds installed software and the traces Windows keeps of when each one was last opened. Read-only.</summary>
    static class Apps
    {
        sealed class Trace { public string Path, Aumid, Title, Source; public DateTime When; }
        sealed class StartItem { public string Name, Aumid, Target; }

        public static DateTime? HistoryStart;
        public static List<AppInfo> Cache;

        const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        const string PackagesKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

        public static List<AppInfo> Collect(Func<string, long> measure)
        {
            var start = StartMenu();
            var apps = Desktop(start);
            apps.AddRange(StoreApps(start));
            SharedFolders(apps);
            var traces = UserAssist(start);
            // First-ever trace bounds how far back "no record" can be trusted.
            HistoryStart = traces.Count > 0 ? traces.Min(t => t.When) : (DateTime?)null;
            traces.AddRange(Bam());
            foreach (var a in apps) Match(a, traces, start);
            Prefetch(apps);
            RunningAndServices(apps);
            foreach (var a in apps)
            {
                Classify(a);
                if (a.Folder != null && Directory.Exists(a.Folder))
                {
                    long s = measure(a.Folder);
                    if (a.Store && a.Family != null)
                    {
                        string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", a.Family);
                        if (Directory.Exists(data)) s += measure(data);
                    }
                    if (s > 0) { a.Size = s; a.SizeFrom = "measured"; }
                }
            }
            Cache = apps.OrderByDescending(a => a.Size).ToList();
            return Cache;
        }

        // ---------- what is installed ----------

        static List<AppInfo> Desktop(List<StartItem> start)
        {
            var list = new List<AppInfo>();
            var views = new[] {
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM64"),
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM32"),
                Tuple.Create(RegistryHive.CurrentUser, RegistryView.Registry64, "HKCU") };
            foreach (var v in views)
                using (var hive = RegistryKey.OpenBaseKey(v.Item1, v.Item2))
                using (var root = hive.OpenSubKey(UninstallKey))
                {
                    if (root == null) continue;
                    foreach (var sub in root.GetSubKeyNames())
                        using (var k = root.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            string name = Str(k, "DisplayName");
                            if (name == "" || Str(k, "SystemComponent") == "1" || Str(k, "ParentKeyName") != "" || Str(k, "ReleaseType").Contains("Update")) continue;
                            var a = new AppInfo { Id = v.Item3 + "|" + sub, Name = name.Trim(), Publisher = Str(k, "Publisher"), Version = Str(k, "DisplayVersion") };
                            a.Uninstall = Str(k, "UninstallString");
                            if (a.Uninstall == "" && sub.StartsWith("{") && Str(k, "WindowsInstaller") == "1") a.Uninstall = "MsiExec.exe /X" + sub;
                            long kb; if (long.TryParse(Str(k, "EstimatedSize"), out kb) && kb > 0) { a.Size = kb * 1024; a.SizeFrom = "installer"; }
                            DateTime d;
                            if (DateTime.TryParseExact(Str(k, "InstallDate"), "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out d)) a.Installed = d;
                            a.Folder = FindFolder(Str(k, "InstallLocation"), Str(k, "DisplayIcon"), a.Uninstall, a.Name, start);
                            if (a.Installed == null && a.Folder != null) try { a.Installed = Directory.GetCreationTime(a.Folder); } catch (Exception) { }
                            if (!list.Any(x => x.Name == a.Name && x.Version == a.Version)) list.Add(a);
                        }
                }
            return list;
        }

        static string FindFolder(string location, string icon, string uninstall, string name, List<StartItem> start)
        {
            if ((uninstall ?? "").Contains("--uninstall-app")) return null; // a website installed from a browser has no program folder
            string f = Usable(Clean(location)); if (f != null) return f;
            foreach (var raw in new[] { icon, uninstall })
            {
                string exe = ExeOf(raw); if (exe == null) continue;
                string dir; try { dir = Path.GetDirectoryName(exe); } catch (Exception) { continue; }
                while (dir != null && Regex.IsMatch(Path.GetFileName(dir), @"^(bin|app|uninst.*|install|icons?|mingw64|share|resources|[\d.]+)$", RegexOptions.IgnoreCase)) dir = Path.GetDirectoryName(dir);
                f = Usable(dir); if (f != null) return f;
            }
            var s = start.FirstOrDefault(x => x.Target != null && SameApp(x.Name, name));
            if (s != null) { f = Usable(Path.GetDirectoryName(s.Target)); if (f != null) return f; }
            foreach (var b in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            {
                string p = Path.Combine(Environment.GetFolderPath(b), Regex.Replace(name, @"[\\/:*?""<>|]", ""));
                if (Directory.Exists(p)) return p;
            }
            return null;
        }

        /// <summary>Rejects folders that hold much more than one app, so sizes and usage are never credited to the wrong one.</summary>
        static string Usable(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            try { dir = Path.GetFullPath(dir).TrimEnd('\\'); } catch (Exception) { return null; }
            if (dir.Length <= 3 || !Directory.Exists(dir)) return null;
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (Under(dir, win) || dir.IndexOf(@"\Package Cache", StringComparison.OrdinalIgnoreCase) >= 0 || dir.IndexOf(@"\Common Files", StringComparison.OrdinalIgnoreCase) >= 0 || dir.IndexOf(@"\InstallShield Installation", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), roam = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var tooWide = new[] {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                local, roam, Path.Combine(local, "Programs"), Path.Combine(local, "Microsoft"), Path.Combine(local, "Temp") };
            return tooWide.Any(t => t.Equals(dir, StringComparison.OrdinalIgnoreCase)) ? null : dir;
        }

        static void SharedFolders(List<AppInfo> apps)
        {
            var bad = apps.Where(a => a.Folder != null && apps.Any(b => b != a && b.Folder != null && Under(b.Folder, a.Folder) && !b.Folder.Equals(a.Folder, StringComparison.OrdinalIgnoreCase))).ToList();
            foreach (var a in bad) a.Folder = null;
            foreach (var a in apps) a.UsageFolder = a.Folder;
            // Several entries for one folder: count its size once, under the app the folder is named after.
            foreach (var g in apps.Where(a => a.Folder != null).GroupBy(a => a.Folder, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList())
            {
                var main = g.OrderByDescending(a => Regex.Matches(a.Name, @"[A-Za-z]{3,}").Cast<Match>().Where(m => g.Key.IndexOf(m.Value, StringComparison.OrdinalIgnoreCase) >= 0).Sum(m => m.Length)).First();
                foreach (var a in g.Where(x => x != main)) { a.Folder = null; a.Size = 0; a.SizeFrom = "shared"; a.SharedWith = main.Name; }
            }
        }

        static RegistryKey PackageRoot() { return Registry.CurrentUser.OpenSubKey(PackagesKey); }

        public static List<string> StorePackageFolders()
        {
            var r = new List<string>();
            try
            {
                using (var root = PackageRoot())
                    if (root != null) foreach (var n in root.GetSubKeyNames())
                        using (var k = root.OpenSubKey(n)) { string f = k == null ? "" : Str(k, "PackageRootFolder"); if (f != "" && !r.Contains(f, StringComparer.OrdinalIgnoreCase)) r.Add(f); }
            }
            catch (Exception) { }
            return r;
        }

        static List<AppInfo> StoreApps(List<StartItem> start)
        {
            var list = new List<AppInfo>();
            using (var root = PackageRoot())
            {
                if (root == null) return list;
                foreach (var full in root.GetSubKeyNames())
                    using (var k = root.OpenSubKey(full))
                    {
                        string folder = k == null ? "" : Str(k, "PackageRootFolder");
                        var parts = full.Split('_'); // Name_Version_Arch_Resource_Publisher
                        if (folder == "" || parts.Length < 5 || folder.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        string family = parts[0] + "_" + parts[parts.Length - 1];
                        var item = start.FirstOrDefault(s => s.Aumid.StartsWith(family + "!", StringComparison.OrdinalIgnoreCase));
                        if (item == null || list.Any(x => x.Family == family)) continue; // frameworks and hidden parts have no Start entry
                        var a = new AppInfo { Id = "STORE|" + family, Name = item.Name, Publisher = parts[0].Contains(".") ? parts[0].Split('.')[0] : "", Version = parts[1], Folder = folder, Family = family, Store = true };
                        // The program folder is replaced on every update; the data folder dates from the first install.
                        string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", family);
                        try { if (Directory.Exists(data)) a.Installed = Directory.GetCreationTime(data); } catch (Exception) { }
                        list.Add(a);
                    }
            }
            return list;
        }

        static List<StartItem> StartMenu()
        {
            var r = new List<StartItem>();
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                foreach (dynamic i in shell.NameSpace("shell:AppsFolder").Items())
                {
                    string target = null;
                    try { target = i.ExtendedProperty("System.Link.TargetParsingPath") as string; } catch (Exception) { }
                    r.Add(new StartItem { Name = (string)i.Name, Aumid = (string)i.Path, Target = Expand(target) });
                }
            }
            catch (Exception) { }
            return r;
        }

        // ---------- when it was last used ----------

        static List<Trace> UserAssist(List<StartItem> start)
        {
            var r = new List<Trace>();
            const string b = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\";
            foreach (var guid in new[] { "{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}", "{F4E57C4B-2036-45F0-A9AB-443BCFE33D9F}" })
                using (var k = Registry.CurrentUser.OpenSubKey(b + guid + @"\Count"))
                {
                    if (k == null) continue;
                    foreach (var raw in k.GetValueNames())
                    {
                        var data = k.GetValue(raw) as byte[]; if (data == null || data.Length < 68) continue;
                        var when = FileTime(BitConverter.ToInt64(data, 60)); if (when == null) continue;
                        string name = Expand(Rot13(raw));
                        var t = new Trace { When = when.Value, Source = "Windows' record of apps you open" };
                        if (name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) t.Title = Path.GetFileNameWithoutExtension(name);
                        else if (name.Length > 2 && name[1] == ':') t.Path = name;
                        else
                        {
                            t.Aumid = name;
                            var s = start.FirstOrDefault(x => x.Aumid.Equals(name, StringComparison.OrdinalIgnoreCase));
                            if (s != null) { t.Path = s.Target; t.Title = s.Name; }
                        }
                        r.Add(t);
                    }
                }
            return r;
        }

        static List<Trace> Bam()
        {
            var r = new List<Trace>();
            try
            {
                string sid = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\bam\State\UserSettings\" + sid))
                {
                    if (k == null) return r;
                    var drives = new Dictionary<string, string>();
                    foreach (var d in DriveInfo.GetDrives()) { var sb = new StringBuilder(300); if (Native.QueryDosDeviceW(d.Name.Substring(0, 2), sb, 300) != 0) drives[sb.ToString()] = d.Name.Substring(0, 2); }
                    foreach (var n in k.GetValueNames())
                    {
                        var data = k.GetValue(n) as byte[]; if (data == null || data.Length < 8) continue;
                        var when = FileTime(BitConverter.ToInt64(data, 0)); if (when == null) continue;
                        var t = new Trace { When = when.Value, Source = "Windows' background activity log", Aumid = n };
                        foreach (var d in drives) if (n.StartsWith(d.Key + "\\", StringComparison.OrdinalIgnoreCase)) { t.Path = d.Value + n.Substring(d.Key.Length); t.Aumid = null; }
                        r.Add(t);
                    }
                }
            }
            catch (Exception) { } // needs administrator
            return r;
        }

        static void Match(AppInfo a, List<Trace> traces, List<StartItem> start)
        {
            string n = Norm(a.Name);
            foreach (var t in traces)
            {
                bool hit = a.Store
                    ? (t.Aumid != null && (t.Aumid.StartsWith(a.Family + "!", StringComparison.OrdinalIgnoreCase) || t.Aumid.Equals(a.Family, StringComparison.OrdinalIgnoreCase)))
                      || (t.Path != null && t.Path.IndexOf(@"\WindowsApps\" + a.Family.Split('_')[0] + "_", StringComparison.OrdinalIgnoreCase) >= 0)
                    : (a.UsageFolder != null && t.Path != null && Under(t.Path, a.UsageFolder) && !Regex.IsMatch(Path.GetFileName(t.Path), "^(unins|uninst|setup|install)", RegexOptions.IgnoreCase))
                      || (t.Title != null && n.Length > 2 && SameApp(t.Title, a.Name));
                if (hit) Seen(a, t.When, t.Source);
            }
        }

        static void Seen(AppInfo a, DateTime when, string source)
        {
            if (when > DateTime.Now.AddDays(1) || (a.LastUsed != null && a.LastUsed >= when)) return;
            a.LastUsed = when; a.Evidence = source;
        }

        static void Prefetch(List<AppInfo> apps)
        {
            Dictionary<string, DateTime> pf;
            try
            {
                pf = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Prefetch")).GetFiles("*.pf"))
                {
                    int i = f.Name.LastIndexOf('-'); if (i < 0) continue;
                    string exe = f.Name.Substring(0, i); DateTime old;
                    if (!pf.TryGetValue(exe, out old) || f.LastWriteTime > old) pf[exe] = f.LastWriteTime;
                }
            }
            catch (Exception) { return; } // needs administrator
            foreach (var a in apps.Where(x => x.Folder != null))
                foreach (var exe in Exes(a.Folder, 3))
                {
                    // Prefetch cuts names at 29 characters; generic names would match some other app's file.
                    string key = exe.Length > 29 ? exe.Substring(0, 29) : exe; DateTime when;
                    if (Regex.IsMatch(exe, "^(unins|setup|install|update|crash|helper|elevate|node|python|java)", RegexOptions.IgnoreCase) && !Norm(a.Name).StartsWith(Norm(Path.GetFileNameWithoutExtension(exe)))) continue;
                    if (pf.TryGetValue(key, out when)) Seen(a, when, "Windows' app-launch cache");
                }
        }

        static IEnumerable<string> Exes(string dir, int depth)
        {
            var r = new List<string>(); var list = Dir.List(dir); if (list == null) return r;
            foreach (var e in list)
                if (!e.IsDir) { if (e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) r.Add(e.Name); }
                else if (depth > 1 && !e.IsLink) r.AddRange(Exes(Path.Combine(dir, e.Name), depth - 1));
            return r;
        }

        static void RunningAndServices(List<AppInfo> apps)
        {
            var live = new List<string>();
            foreach (var p in Process.GetProcesses()) { try { live.Add(p.MainModule.FileName); } catch (Exception) { } finally { p.Dispose(); } }
            var services = new List<string>();
            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                foreach (var n in k.GetSubKeyNames())
                    try { using (var s = k.OpenSubKey(n)) { string p = ExeOf(Str(s, "ImagePath")); if (p != null) services.Add(p); } } catch (Exception) { }
            foreach (var a in apps.Where(x => x.UsageFolder != null))
            {
                a.Running = live.Any(p => Under(p, a.UsageFolder));
                a.Service = services.Any(p => Under(p, a.UsageFolder));
            }
        }

        // ---------- judgement ----------

        public static void Classify(AppInfo a)
        {
            string s = a.Name + " | " + a.Publisher;
            if (Is(s, @"redistributable|\bruntime\b|shared framework|webview2|update health|windows sdk|compatibility (fix|database)|tools for applications|visual studio installer|meeting add-in|WPTx64|python launcher|desktop app installer|microsoft store|directx|package manager|genuine service|identity manager")) a.Kind = "runtime";
            else if (Is(s, @"mcafee|norton|kaspersky|avast|\bavg\b|bitdefender|malwarebytes|windows security|defender")) a.Kind = "security";
            else if (Is(s, @"driver|chipset|realtek|synaptics|\bintel\b|nvidia|advanced micro devices|dolby|\bHP (one agent|software framework)|software framework")) a.Kind = "driver";
            else if (Is(a.Name, @"^(git|node\.?js|nvm|ffmpeg|github cli|copilot cli|ghostscript|mongodb|mysql server|mysql installer|postgresql|redis|python|java|openjdk|eclipse temurin|go programming|rust|cmake|perl|ruby|php|strawberry|winget|curl|7-zip|gnu|make)\b|ezwinports|\bJDK\b|\bJRE\b|\bSDK\b|\bCLI\b|\bshell\b|build tools")) a.Kind = "tool";
            a.PartOfWindows = Is(a.Name, @"^microsoft edge( webview.*)?$") || (a.Store && Is(a.Family, @"^Microsoft\.(WindowsStore|DesktopAppInstaller|SecHealthUI|WindowsTerminal|StorePurchaseApp|Windows\.Photos|WindowsNotepad|WindowsCalculator|Paint|ScreenSketch)_|^MicrosoftWindows\."));
        }
        static bool Is(string s, string pattern) { return Regex.IsMatch(s, pattern, RegexOptions.IgnoreCase); }

        // ---------- helpers ----------

        static string Str(RegistryKey k, string name) { var v = k.GetValue(name); return v == null ? "" : v.ToString(); }
        static DateTime? FileTime(long t) { try { if (t <= 0) return null; var d = DateTime.FromFileTime(t); return d.Year < 2010 || d > DateTime.Now.AddDays(1) ? (DateTime?)null : d; } catch (Exception) { return null; } }
        static string Clean(string s) { return (s ?? "").Trim().Trim('"').Replace('/', '\\').Trim(); }

        public static bool Under(string path, string dir)
        {
            if (path == null || dir == null) return false;
            path = path.TrimEnd('\\'); dir = dir.TrimEnd('\\');
            return path.Equals(dir, StringComparison.OrdinalIgnoreCase) || path.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase);
        }

        public static string Norm(string name)
        {
            string s = (name ?? "").ToLowerInvariant();
            s = Regex.Replace(s, @"\(.*?\)", " ");
            s = Regex.Replace(s, @"\b(version|ver)\b|\bv?\d+(\.\d+)+\S*", " ");
            return Regex.Replace(s, @"[^\p{L}\p{N}]+", "");
        }

        /// <summary>Same name, and not two different versions installed side by side (Python 3.13 and 3.14).</summary>
        public static bool SameApp(string a, string b)
        {
            if (Norm(a) != Norm(b)) return false;
            var x = Regex.Match(a, @"\d+\.\d+"); var y = Regex.Match(b, @"\d+\.\d+");
            return !x.Success || !y.Success || x.Value == y.Value;
        }

        public static string Rot13(string s)
        {
            var c = s.ToCharArray();
            for (int i = 0; i < c.Length; i++)
                if (c[i] >= 'a' && c[i] <= 'z') c[i] = (char)((c[i] - 'a' + 13) % 26 + 'a');
                else if (c[i] >= 'A' && c[i] <= 'Z') c[i] = (char)((c[i] - 'A' + 13) % 26 + 'A');
            return new string(c);
        }

        static string Expand(string s)
        {
            if (string.IsNullOrEmpty(s) || s[0] != '{') return s;
            int e = s.IndexOf('}'); if (e < 0) return s;
            string f = Native.KnownFolder(s.Substring(0, e + 1));
            return f == null ? s : f + s.Substring(e + 1);
        }

        static string ExeOf(string raw)
        {
            string exe, args; if (!SplitCommand(raw, out exe, out args)) return null;
            exe = exe.Replace(@"\??\", "").Replace('/', '\\');
            return exe.Length > 3 && exe[1] == ':' ? exe : null;
        }

        /// <summary>Splits an uninstall command, including the common broken kind: an unquoted path with spaces.</summary>
        public static bool SplitCommand(string raw, out string exe, out string args)
        {
            exe = args = ""; raw = Environment.ExpandEnvironmentVariables((raw ?? "").Trim());
            if (raw == "") return false;
            if (raw[0] == '"') { int q = raw.IndexOf('"', 1); if (q < 0) return false; exe = raw.Substring(1, q - 1); args = raw.Substring(q + 1).Trim(); return true; }
            var m = Regex.Match(raw, @"^(.*?\.(exe|cmd|bat|ico|sys))(?=[\s,]|$)", RegexOptions.IgnoreCase);
            if (m.Success) { exe = m.Groups[1].Value; args = raw.Substring(m.Length).Trim(); return true; }
            int sp = raw.IndexOf(' '); exe = sp < 0 ? raw : raw.Substring(0, sp); args = sp < 0 ? "" : raw.Substring(sp + 1).Trim(); return true;
        }

        public static void StartUninstall(AppInfo a)
        {
            if (a.Store) { Process.Start("ms-settings:appsfeatures"); return; }
            string exe, args;
            if (!SplitCommand(a.Uninstall, out exe, out args)) { Process.Start("ms-settings:appsfeatures"); return; }
            if (exe.EndsWith("msiexec.exe", StringComparison.OrdinalIgnoreCase) || exe.Equals("msiexec", StringComparison.OrdinalIgnoreCase)) args = Regex.Replace(args, @"/I\s*\{", "/X{", RegexOptions.IgnoreCase);
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
        }
    }
}
