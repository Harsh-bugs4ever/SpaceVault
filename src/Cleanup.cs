using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace SpaceVault
{
    sealed class CleanItem
    {
        public string Id, Title, Why, Group, Action, Command, Process; public long Size;
        public List<string> Paths = new List<string>(); public int MinAgeHours;
        public List<Dictionary<string, object>> Files;
    }

    /// <summary>A fixed list of places known to be safe to empty. The interface can only ask for an item by id, never by path.</summary>
    static class Cleanup
    {
        public static List<CleanItem> Last = new List<CleanItem>();

        public static List<CleanItem> Find(Func<string, long> measure, Scan scan)
        {
            string L = Knowledge.Local, H = Knowledge.Home, S = Knowledge.Sys; var r = new List<CleanItem>();

            // --- safe: throwaway files ---
            var bin = new Native.SHQUERYRBINFO(); bin.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(bin);
            if (Native.SHQueryRecycleBinW(null, ref bin) == 0 && bin.i64Size > 0)
                r.Add(new CleanItem { Id = "bin", Group = "safe", Action = "bin", Title = "Recycle Bin", Size = bin.i64Size, Why = bin.i64NumItems.ToString("N0") + " deleted items on all drives. They use space until the bin is emptied. After that they can't be restored." });
            Add(r, "temp", "safe", "Temporary files", "Leftovers from programs and installers. Only files untouched for over 24 hours are removed; anything in use is skipped.", 24, null, Path.GetTempPath().TrimEnd('\\'), Path.Combine(Knowledge.Windows, "Temp"));
            Add(r, "crash", "safe", "Crash reports", "Saved when programs crashed. Only useful to developers of those programs.", 0, null, Path.Combine(L, "CrashDumps"), Path.Combine(L, @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(L, @"Microsoft\Windows\WER\ReportQueue"));
            Add(r, "shader", "safe", "Graphics cache", "Graphics data that games and apps rebuild automatically.", 0, null, Path.Combine(L, "D3DSCache"), Path.Combine(L, @"NVIDIA\DXCache"), Path.Combine(L, @"NVIDIA\GLCache"), Path.Combine(L, @"AMD\DxCache"));
            Browser(r, "chrome", "Chrome", Path.Combine(L, @"Google\Chrome\User Data"), "chrome");
            Browser(r, "edge", "Microsoft Edge", Path.Combine(L, @"Microsoft\Edge\User Data"), "msedge");
            Browser(r, "brave", "Brave", Path.Combine(L, @"BraveSoftware\Brave-Browser\User Data"), "brave");

            string vs = Path.Combine(Knowledge.Roaming, "Code");
            Add(r, "vscode", "safe", "VS Code cache", "Old extension downloads and cached files. Settings, extensions and projects stay. Close VS Code first.", 0, "Code", Path.Combine(vs, "CachedExtensionVSIXs"), Path.Combine(vs, "CachedData"), Path.Combine(vs, @"Cache\Cache_Data"), Path.Combine(vs, "Code Cache"), Path.Combine(vs, "GPUCache"));

            // --- rebuildable: downloads again when a tool needs it ---
            Add(r, "npm", "rebuild", "npm package cache", "Copies of JavaScript packages. Your projects keep working; npm downloads again when needed.", 0, null, Path.Combine(L, @"npm-cache\_cacache"), Path.Combine(L, @"npm-cache\_npx"));
            Add(r, "pip", "rebuild", "pip package cache", "Copies of Python packages. Installed packages are not touched.", 0, null, Path.Combine(L, @"pip\cache"));
            Add(r, "uv", "rebuild", "uv package cache", "Copies of Python packages kept by uv.", 0, null, Path.Combine(L, @"uv\cache"));
            Add(r, "yarn", "rebuild", "Yarn package cache", "Copies of JavaScript packages kept by Yarn.", 0, null, Path.Combine(L, @"Yarn\Cache"));
            Add(r, "gradle", "rebuild", "Gradle cache", "Libraries for Java and Android builds. The next build is slower while it downloads them again.", 0, null, Path.Combine(H, @".gradle\caches"));
            Add(r, "nuget", "rebuild", "NuGet packages", "Libraries for .NET projects. Restored on the next build.", 0, null, Path.Combine(H, @".nuget\packages"));
            Add(r, "gobuild", "rebuild", "Go build cache", "Compiled pieces that Go recreates.", 0, null, Path.Combine(L, "go-build"));
            Add(r, "electron", "rebuild", "Electron download cache", "Downloads used for building desktop apps.", 0, null, Path.Combine(L, @"electron\Cache"), Path.Combine(L, @"electron-builder\Cache"));
            Add(r, "playwright", "rebuild", "Playwright browsers", "Test browsers. Run 'npx playwright install' to get them back.", 0, null, Path.Combine(L, "ms-playwright"));

            // --- review: may matter to the user, so they pick; goes to the Recycle Bin ---
            Try(() => Downloads(r, Path.Combine(H, "Downloads")));
            if (scan != null) Try(() => Projects(r, scan));
            Pick(r, "hf", "Downloaded AI models", "Models from Hugging Face. Programs that use them must download them again.", Kids(Path.Combine(H, @".cache\huggingface\hub"), "models--"), measure);

            Try(() => PageFiles(r));
            string avd = Path.Combine(H, @".android\avd"); long avdSize = measure(avd);
            if (avdSize > (500L << 20)) r.Add(new CleanItem { Id = "avd", Group = "guide", Action = "show", Paths = { avd }, Size = avdSize, Title = "Android emulators", Why = "Virtual phones for testing apps. Delete the ones you don't use in Android Studio > Device Manager." });
            // --- guide: bigger steps the user should take in the right tool ---
            foreach (var v in Vhds(L)) { long z = FileSize(v); if (z > (1L << 30)) r.Add(new CleanItem { Id = "vhd:" + v, Group = "guide", Action = "show", Paths = { v }, Size = z,
                Title = v.IndexOf("docker", StringComparison.OrdinalIgnoreCase) >= 0 ? "Docker virtual disk" : "Linux (WSL) virtual disk",
                Why = v.IndexOf("docker", StringComparison.OrdinalIgnoreCase) >= 0 ? "Holds all Docker images, containers and databases. Remove what you don't use inside Docker. The file itself only shrinks after Docker Desktop's 'Clean / Purge data', which erases everything in it." : "A whole Linux system with its files. This command lists the Linux systems you have. Remove one only if you no longer need it and have copied your files out.",
                Command = v.IndexOf("docker", StringComparison.OrdinalIgnoreCase) >= 0 ? "docker system df" : "wsl --list --verbose" }); }
            long hib = FileSize(S + "hiberfil.sys");
            if (hib > (1L << 30)) r.Add(new CleanItem { Id = "hib", Group = "guide", Action = "copy", Size = hib, Title = "Hibernation file", Why = "Used for hibernation and fast startup. If you never hibernate, run this in a Terminal opened as administrator. Turn it back on with 'powercfg /h on'.", Command = "powercfg /h off" });
            long old = Directory.Exists(S + "Windows.old") ? measure(S + "Windows.old") : 0;
            if (old > 0) r.Add(new CleanItem { Id = "winold", Group = "guide", Action = "storage", Size = old, Title = "Previous Windows version", Why = "Lets you go back to the older Windows. Remove it from Windows' cleanup recommendations once you're happy with the current one." });
            long upd = measure(Path.Combine(Knowledge.Windows, @"SoftwareDistribution\Download"));
            if (upd > (200L << 20)) r.Add(new CleanItem { Id = "upd", Group = "guide", Action = "storage", Size = upd, Title = "Windows update downloads", Why = "Update files that have been downloaded. Windows removes them safely from its cleanup recommendations." });
            Last = r.OrderByDescending(i => i.Size).ToList();
            return Last;
        }

        static void Try(Action step) { try { step(); } catch (Exception) { } } // one unreadable place must not hide the others

        static void PageFiles(List<CleanItem> r)
        {
            var pages = Kinds.PageFiles.Where(p => !p.EndsWith(@"\pagefile.sys", StringComparison.OrdinalIgnoreCase)).Select(p => new { p, z = FileSize(p) }).Where(x => x.z > 0).ToList();
            if (pages.Count == 0) return;
            r.Add(new CleanItem { Id = "pagefiles", Group = "guide", Action = "memory", Title = "Damaged virtual memory setting", Size = pages.Sum(x => x.z), Paths = pages.Select(x => x.p).ToList(),
                Why = "Windows is using " + pages.Count + " page files with broken names, stored in " + pages[0].p.Substring(0, pages[0].p.LastIndexOf('\\')) + ". A page file is extra memory on disk, and a PC normally needs one. Don't delete these by hand. To fix the setting: open it, go to Advanced > Virtual memory > Change, tick 'Automatically manage paging file size for all drives', choose OK and restart. Windows then creates one page file and picks its size, so you get back most of this space, not all of it." });
        }

        static void Add(List<CleanItem> r, string id, string group, string title, string why, int hours, string process, params string[] paths)
        {
            var i = new CleanItem { Id = id, Group = group, Action = "clean", Title = title, Why = why, MinAgeHours = hours, Process = process };
            foreach (var p in paths) if (Directory.Exists(p)) { i.Paths.Add(p); i.Size += Dir.Measure(p, Cutoff(hours)); }
            if (i.Size >= (5L << 20)) r.Add(i);
        }
        static long Cutoff(int hours) { return hours == 0 ? long.MaxValue : DateTime.Now.AddHours(-hours).ToFileTime(); }

        static void Browser(List<CleanItem> r, string id, string name, string data, string process)
        {
            if (!Directory.Exists(data)) return;
            var dirs = new List<string>();
            foreach (var p in Kids(data, "").Where(p => Path.GetFileName(p) == "Default" || Path.GetFileName(p).StartsWith("Profile ")))
                foreach (var c in new[] { @"Cache\Cache_Data", "Code Cache", "GPUCache" }) dirs.Add(Path.Combine(p, c));
            Add(r, id, "safe", name + " cache", "Saved copies of websites. Passwords, bookmarks and history stay. Close " + name + " first.", 0, process, dirs.ToArray());
        }

        static IEnumerable<string> Kids(string dir, string prefix)
        {
            if (!Directory.Exists(dir)) return new string[0];
            var l = Dir.List(dir);
            return l == null ? (IEnumerable<string>)new string[0] : l.Where(e => e.IsDir && !e.IsLink && e.Name.StartsWith(prefix)).Select(e => Path.Combine(dir, e.Name)).ToList();
        }

        static void Pick(List<CleanItem> r, string id, string title, string why, IEnumerable<string> paths, Func<string, long> measure)
        {
            var i = new CleanItem { Id = id, Group = "review", Action = "pick", Title = title, Why = why, Files = new List<Dictionary<string, object>>() };
            foreach (var p in paths) { long s = measure(p); if (s > 0) { i.Files.Add(FileRow(p, s, Directory.GetLastWriteTime(p), "")); i.Size += s; } }
            Finish(r, i);
        }
        static void Finish(List<CleanItem> r, CleanItem i)
        {
            if (i.Size < (20L << 20)) return;
            i.Files = i.Files.OrderByDescending(f => (long)f["size"]).Take(200).ToList();
            r.Add(i);
        }
        static Dictionary<string, object> FileRow(string p, long s, DateTime when, string note)
        { return new Dictionary<string, object> { { "path", p }, { "size", s }, { "last", Api.Ms(when) }, { "note", note } }; }

        static void Downloads(List<CleanItem> r, string dir)
        {
            var list = Directory.Exists(dir) ? Dir.List(dir) : null; if (list == null) return;
            var i = new CleanItem { Id = "downloads", Group = "review", Action = "pick", Title = "Old installers and archives in Downloads", Why = "Setup files, disc images and zip files older than 30 days. Installers are rarely needed after installing; check the zip files.", Files = new List<Dictionary<string, object>>() };
            long cut = DateTime.Now.AddDays(-30).ToFileTime();
            foreach (var e in list)
                if (!e.IsDir && e.Alloc > 0 && e.Create < cut && ".exe .msi .msix .iso .img .zip .rar .7z .gz .cab .apk".Split(' ').Contains("." + Kinds.Ext(e.Name)))
                { i.Files.Add(FileRow(Path.Combine(dir, e.Name), e.Alloc, DateTime.FromFileTime(e.Create), "")); i.Size += e.Alloc; }
            Finish(r, i);
        }

        /// <summary>node_modules and Python environments whose project hasn't been edited for 60 days.</summary>
        static void Projects(List<CleanItem> r, Scan scan)
        {
            var i = new CleanItem { Id = "projects", Group = "review", Action = "pick", Title = "Packages in projects you haven't touched", Why = "Downloaded packages inside projects with no edits for 60 days or more. Your own code stays. Reinstall with 'npm install' or 'pip install' if you come back.", Files = new List<Dictionary<string, object>>() };
            long cut = DateTime.Now.AddDays(-60).ToFileTime(); var todo = new Stack<Node>(); todo.Push(scan.Root);
            while (todo.Count > 0)
            {
                var n = todo.Pop(); if (n.Kids == null) continue;
                foreach (var k in n.Kids)
                {
                    bool js = k.Name == "node_modules", py = k.Name == "venv" || k.Name == ".venv";
                    if (js || py)
                    {
                        long last = n.OwnLast;
                        foreach (var s in n.Kids) if (s.Name != "node_modules" && s.Name != "venv" && s.Name != ".venv" && s.Last > last) last = s.Last;
                        if (last == 0 || last >= cut || k.Size < (5L << 20)) continue;
                        string p = k.Path;
                        if (py ? !File.Exists(Path.Combine(p, "pyvenv.cfg")) : !File.Exists(Path.Combine(n.Path, "package.json"))) continue;
                        if (Knowledge.WhyNotRecycle(p) != null) continue;
                        i.Files.Add(FileRow(p, k.Size, DateTime.FromFileTime(last), js ? "JavaScript packages" : "Python environment")); i.Size += k.Size;
                    }
                    else if (!k.Name.Equals("AppData", StringComparison.OrdinalIgnoreCase) && !k.Name.StartsWith("$") && !(n.Parent == null && (k.Name.StartsWith("Program", StringComparison.OrdinalIgnoreCase) || k.Name.Equals("Windows", StringComparison.OrdinalIgnoreCase))) && !(k.Name.StartsWith(".") && n.Path.Equals(Knowledge.Home, StringComparison.OrdinalIgnoreCase))) todo.Push(k);
                }
            }
            Finish(r, i);
        }

        static IEnumerable<string> Vhds(string local)
        {
            var r = new List<string>();
            foreach (var d in new[] { Path.Combine(local, "Docker"), Path.Combine(local, "wsl") }) Collect(d, 5, r);
            foreach (var p in Kids(Path.Combine(local, "Packages"), "")) Collect(Path.Combine(p, "LocalState"), 1, r);
            return r;
        }
        static void Collect(string d, int depth, List<string> r)
        {
            var l = Directory.Exists(d) ? Dir.List(d) : null; if (l == null) return;
            foreach (var e in l) if (!e.IsDir) { if (e.Name.EndsWith(".vhdx", StringComparison.OrdinalIgnoreCase)) r.Add(Path.Combine(d, e.Name)); }
                else if (depth > 1 && !e.IsLink) Collect(Path.Combine(d, e.Name), depth - 1, r);
        }
        static long FileSize(string p)
        {
            int cut = p.LastIndexOf('\\'); var l = Dir.List(p.Substring(0, cut + 1)); if (l == null) return 0; string n = p.Substring(cut + 1);
            return l.Where(e => e.Name.Equals(n, StringComparison.OrdinalIgnoreCase)).Select(e => e.Alloc).FirstOrDefault();
        }

        public static long Run(CleanItem i, out int skipped)
        {
            skipped = 0; long freed = 0;
            if (i.Action == "bin") { int hr = Native.SHEmptyRecycleBinW(IntPtr.Zero, null, 7); if (hr != 0) throw new ApplicationException("Windows could not empty the Recycle Bin."); return i.Size; }
            if (i.Action != "clean") throw new ApplicationException("This item can't be cleaned automatically.");
            if (i.Process != null) { var ps = Process.GetProcessesByName(i.Process); foreach (var p in ps) p.Dispose(); if (ps.Length > 0) throw new ApplicationException("Close " + i.Title.Replace(" cache", "") + " completely, then try again."); }
            foreach (var p in i.Paths) freed += Dir.DeleteContents(p, Cutoff(i.MinAgeHours), ref skipped);
            return freed;
        }
    }
}
