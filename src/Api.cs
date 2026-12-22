using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace SpaceVault
{
    using Obj = Dictionary<string, object>;

    /// <summary>What the host window provides: confirmations, pickers and progress events.</summary>
    interface IHost
    {
        bool Confirm(string title, string text);
        string PickFolder();
        string SavePdf();
        void Event(string name, object data);
        void Quit();
        IntPtr Handle { get; }
    }

    sealed class Api
    {
        readonly IHost host; readonly object gate = new object();
        Scan scan, running; List<AppInfo> apps;
        readonly Dictionary<string, Scan> scans = new Dictionary<string, Scan>(StringComparer.OrdinalIgnoreCase);
        public Api(IHost h) { host = h; }

        public static long Ms(DateTime d) { return (long)(d.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; }
        static long MsFt(long ft) { return ft <= 0 ? 0 : Ms(DateTime.FromFileTimeUtc(ft)); }
        public static bool IsAdmin { get { using (var i = System.Security.Principal.WindowsIdentity.GetCurrent()) return new System.Security.Principal.WindowsPrincipal(i).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); } }
        static string S(Obj a, string k) { object v; return a != null && a.TryGetValue(k, out v) && v != null ? v.ToString() : null; }

        public object Call(string cmd, Obj a)
        {
            switch (cmd)
            {
                case "init": return Init();
                case "scan": return StartScan(S(a, "path"));
                case "cancel": { var r = running; if (r != null) r.Cancel(); return true; }
                case "pickFolder": return host.PickFolder();
                case "elevate": return Elevate();
                case "open": return Open(S(a, "path"));
                case "settings": if (S(a, "page") == "memory") { try { Process.Start(new ProcessStartInfo("SystemPropertiesPerformance.exe") { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { } return true; } Process.Start(S(a, "page") == "storage" ? "ms-settings:storagerecommendations" : "ms-settings:appsfeatures"); return true;
                case "pdf": return host.SavePdf();
            }
            lock (gate)
                switch (cmd)
                {
                    case "use": { Scan s; if (scans.TryGetValue(S(a, "path"), out s)) scan = s; return Summary(); }
                    case "node": return NodeInfo(S(a, "path"));
                    case "rings": { Need(); var n = scan.Find(S(a, "path")); return n == null ? null : Ring(n, n.Size, 4); }
                    case "big": Need(); return scan.Big.Take(300).Select(b => (object)new Obj { { "path", b.Path }, { "name", b.Name }, { "size", b.Size }, { "last", MsFt(b.Write) }, { "kind", Kinds.Of(b.Dir.Path, b.Name) }, { "locked", Knowledge.WhyNotRecycle(b.Path) } }).ToList();
                    case "apps": return AppList(S(a, "refresh") == "True");
                    case "uninstall": return Uninstall(S(a, "id"));
                    case "cleanup": return Cleanup.Find(Measure, SystemScan()).Select(CleanRow).ToList();
                    case "clean": return Clean(S(a, "id"));
                    case "recycle": return Recycle(((System.Collections.IEnumerable)a["paths"]).Cast<object>().Select(o => o.ToString()).ToList());
                    case "history": return HistoryInfo();
                }
            throw new ApplicationException("Unknown command " + cmd);
        }

        void Need() { if (scan == null) throw new ApplicationException("Scan a drive first."); }
        Scan SystemScan() { Scan s; return scans.TryGetValue(Knowledge.Sys, out s) ? s : null; }

        long Measure(string path)
        {
            foreach (var s in scans.Values) { var n = s.Find(path); if (n != null && !n.Denied) return n.Size; }
            return Directory.Exists(path) ? Dir.Measure(path) : 0;
        }

        object Init()
        {
            var drives = new List<object>();
            foreach (var d in DriveInfo.GetDrives())
                try { if (d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable)) drives.Add(new Obj { { "root", d.Name }, { "label", d.VolumeLabel }, { "total", d.TotalSize }, { "free", d.TotalFreeSpace }, { "removable", d.DriveType == DriveType.Removable }, { "system", d.Name.Equals(Knowledge.Sys, StringComparison.OrdinalIgnoreCase) } }); }
                catch (Exception) { }
            return new Obj { { "drives", drives }, { "admin", IsAdmin }, { "kinds", Kinds.Names }, { "places", new[] { Knowledge.PF, Knowledge.PF86, Knowledge.Home, Path.Combine(Knowledge.Home, "Downloads"), Knowledge.Local, Knowledge.Roaming, Knowledge.PD, Knowledge.Windows } } };
        }

        object StartScan(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) throw new ApplicationException("That folder can't be found.");
            var s = new Scan { Admin = IsAdmin };
            if (Interlocked.CompareExchange(ref running, s, null) != null) throw new ApplicationException("A scan is already running.");
            try
            {
                using (var t = new Timer(delegate { host.Event("progress", new Obj { { "files", Interlocked.Read(ref s.FilesSeen) }, { "bytes", Interlocked.Read(ref s.BytesSeen) }, { "path", s.Current } }); }, null, 150, 150)) s.Run(path);
                if (s.Cancelled) return null;
                lock (gate)
                {
                    scans[s.RootPath] = s; scan = s;
                    try { History.Record(s); } catch (Exception) { }
                    apps = null; // sizes are refreshed from the new scan
                    return Summary();
                }
            }
            finally { running = null; }
        }

        object Summary()
        {
            Need();
            return new Obj { { "root", scan.RootPath }, { "isDrive", scan.IsDrive }, { "size", scan.Root.Size }, { "files", scan.Root.Files }, { "dirs", scan.Root.Dirs }, { "cats", scan.Root.Cat },
                { "total", scan.DriveTotal }, { "free", scan.DriveFree }, { "denied", scan.DeniedCount }, { "deniedPaths", scan.DeniedPaths.Take(20).ToList() }, { "admin", scan.Admin },
                { "seconds", scan.Seconds }, { "finished", Ms(scan.Finished) }, { "linked", scan.HardLinkSaved }, { "scans", scans.Keys.ToList() } };
        }

        object NodeInfo(string path)
        {
            Need(); var n = scan.Find(path); if (n == null) throw new ApplicationException("That folder isn't in this scan any more.");
            string full = n.Path; var rows = new List<Obj>();
            if (n.Kids != null) foreach (var k in n.Kids)
                {
                    string p = full.TrimEnd('\\') + "\\" + k.Name;
                    var d = Knowledge.Describe(p, k.Name, k.Cat, k.Size);
                    rows.Add(new Obj { { "name", k.Name }, { "path", p }, { "dir", true }, { "size", k.Size }, { "files", k.Files }, { "last", MsFt(k.Last) }, { "kind", Top(k.Cat) }, { "what", d[0] }, { "tag", d[1] }, { "denied", k.Denied } });
                }
            var list = Dir.List(full);
            if (list != null) foreach (var e in list)
                {
                    if (e.IsDir) continue;
                    int kind = Kinds.Of(full, e.Name); bool page = Kinds.PageFiles.Contains(full.TrimEnd('\\') + "\\" + e.Name);
                    rows.Add(new Obj { { "name", e.Name }, { "path", full.TrimEnd('\\') + "\\" + e.Name }, { "dir", false }, { "size", e.Alloc }, { "files", 1L }, { "last", MsFt(e.Write) }, { "kind", kind }, { "what", (e.Attr & 0x400000) != 0 ? "Stored online only. Uses almost no space here." : page && !e.Name.Equals("pagefile.sys", StringComparison.OrdinalIgnoreCase) ? "A page file (extra memory) with a damaged name. In use by Windows: don't delete it. See Clean up." : FileNote(e.Name, kind) }, { "tag", "" } });
                }
            rows.Sort((x, y) => ((long)y["size"]).CompareTo((long)x["size"]));
            int more = Math.Max(0, rows.Count - 300); long moreSize = rows.Skip(300).Sum(r => (long)r["size"]);
            rows = rows.Take(300).ToList();
            foreach (var r in rows) r["locked"] = Knowledge.WhyNotRecycle((string)r["path"]);
            var me = Knowledge.Describe(full, n.Name, n.Cat, n.Size);
            return new Obj { { "path", full }, { "name", n.Name }, { "size", n.Size }, { "files", n.Files }, { "dirs", n.Dirs }, { "last", MsFt(n.Last) }, { "cats", n.Cat }, { "what", me[0] }, { "tag", me[1] }, { "denied", n.Denied }, { "children", rows }, { "more", more }, { "moreSize", moreSize }, { "isRoot", n.Parent == null } };
        }
        static string FileNote(string name, int kind)
        {
            switch (name.ToLowerInvariant())
            {
                case "pagefile.sys": return "Extra memory for Windows. Managed automatically.";
                case "swapfile.sys": return "Extra memory for Store apps. Managed automatically.";
                case "hiberfil.sys": return "Used for hibernation and fast startup. See Clean up.";
                case "ext4.vhdx": return "A whole Linux (WSL) system in one file.";
            }
            return Kinds.Names[kind];
        }
        static int Top(long[] c) { int t = 8; for (int i = 0; i < c.Length; i++) if (c[i] > c[t]) t = i; return t; }

        static Obj Ring(Node n, long total, int depth)
        {
            var o = new Obj { { "name", n.Name }, { "path", n.Path }, { "size", n.Size } };
            if (depth > 0 && n.Kids != null)
            {
                var kids = n.Kids.Where(k => k.Size > total * 0.004).OrderByDescending(k => k.Size).Select(k => (object)Ring(k, total, depth - 1)).ToList();
                if (kids.Count > 0) o["kids"] = kids;
            }
            return o;
        }

        // ---------- apps ----------

        void LoadApps()
        {
            if (apps != null) return;
            Exception fail = null; List<AppInfo> found = null;
            var t = new Thread(delegate() { try { found = Apps.Collect(Measure); } catch (Exception e) { fail = e; } });
            t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start(); t.Join(); // the Start menu list needs an STA thread
            if (fail != null) throw new ApplicationException("Couldn't read the installed apps: " + fail.Message);
            apps = found;
        }
        object AppList(bool refresh)
        {
            if (refresh) apps = null;
            LoadApps();
            return new Obj { { "since", Apps.HistoryStart == null ? 0 : Ms(Apps.HistoryStart.Value) }, { "admin", IsAdmin },
                { "apps", apps.Select(a => new Obj { { "id", a.Id }, { "name", a.Name }, { "publisher", a.Publisher }, { "version", a.Version }, { "size", a.Size }, { "sizeFrom", a.SizeFrom }, { "folder", a.Folder }, { "kind", a.Kind }, { "store", a.Store }, { "windows", a.PartOfWindows },
                    { "last", a.LastUsed == null ? 0 : Ms(a.LastUsed.Value) }, { "evidence", a.Evidence }, { "sharedWith", a.SharedWith }, { "installed", a.Installed == null ? 0 : Ms(a.Installed.Value) }, { "running", a.Running }, { "service", a.Service } }).ToList() } };
        }
        object Uninstall(string id)
        {
            LoadApps(); var a = apps.FirstOrDefault(x => x.Id == id); if (a == null) throw new ApplicationException("That app is no longer in the list.");
            string how = a.Store || string.IsNullOrEmpty(a.Uninstall) ? "Windows Settings will open. Find the app in the list and choose Uninstall." : "This opens the app's own uninstaller.";
            if (!host.Confirm("Uninstall " + a.Name + "?", how + "\n\nBack up anything you made with it first, such as projects or databases. Some uninstallers remove that data too.")) return false;
            try { Apps.StartUninstall(a); } catch (System.ComponentModel.Win32Exception) { throw new ApplicationException("The uninstaller did not start. You can remove the app in Windows Settings > Apps."); }
            return true;
        }

        // ---------- freeing space (always after a native confirmation that defaults to Cancel) ----------

        static Obj CleanRow(CleanItem i)
        {
            return new Obj { { "id", i.Id }, { "title", i.Title }, { "why", i.Why }, { "group", i.Group }, { "action", i.Action }, { "command", i.Command }, { "size", i.Size }, { "paths", i.Paths }, { "files", i.Files } };
        }
        object Clean(string id)
        {
            var i = Cleanup.Last.FirstOrDefault(x => x.Id == id); if (i == null) throw new ApplicationException("Refresh the list and try again.");
            if (!host.Confirm(i.Action == "bin" ? "Empty the Recycle Bin?" : "Clear: " + i.Title, "About " + Size(i.Size) + " will be permanently deleted.\n\n" + i.Why + (i.Paths.Count > 0 ? "\n\n" + string.Join("\n", i.Paths.Take(6)) : ""))) return null;
            int skipped; long freed = Cleanup.Run(i, out skipped);
            return new Obj { { "freed", freed }, { "skipped", skipped } };
        }

        object Recycle(List<string> paths)
        {
            paths = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (paths.Count == 0) return null;
            var sizes = new Dictionary<string, long>(); LoadApps();
            foreach (var p in paths)
            {
                string why = Knowledge.WhyNotRecycle(p); if (why != null) throw new ApplicationException(p + "\n" + why);
                if (Directory.Exists(p)) sizes[p] = Measure(p);
                else if (File.Exists(p)) { var l = Dir.List(Path.GetDirectoryName(p)); sizes[p] = l == null ? 0 : l.Where(e => e.Name.Equals(Path.GetFileName(p), StringComparison.OrdinalIgnoreCase)).Select(e => e.Alloc).FirstOrDefault(); }
                else throw new ApplicationException(p + "\nThis no longer exists. Scan again to refresh.");
            }
            string names = string.Join("\n", paths.Take(12).Select(p => p + "   (" + Size(sizes[p]) + ")")) + (paths.Count > 12 ? "\n...and " + (paths.Count - 12) + " more" : "");
            if (!host.Confirm("Move " + (paths.Count == 1 ? "this" : paths.Count + " items") + " to the Recycle Bin?", names + "\n\nTotal: " + Size(sizes.Values.Sum()) + ". You can restore from the Recycle Bin. The space is freed once you empty it.")) return null;
            // Undo allowed, and Windows itself warns if something is too big for the bin.
            var op = new Native.SHFILEOPSTRUCT { hwnd = host.Handle, wFunc = 3, pFrom = string.Join("\0", paths) + "\0\0", fFlags = 0x40 | 0x10 | 0x4000 };
            int rc = Native.SHFileOperationW(ref op);
            long moved = 0; int count = 0;
            foreach (var p in paths) if (!Directory.Exists(p) && !File.Exists(p)) { moved += sizes[p]; count++; foreach (var s in scans.Values) s.RemoveFile(p, sizes[p]); }
            if (count == 0) { if (op.fAnyOperationsAborted) return null; throw new ApplicationException("Windows couldn't move this to the Recycle Bin. It may be open in another program (code " + rc + ")."); }
            return new Obj { { "moved", moved }, { "count", count }, { "failed", paths.Count - count } };
        }

        object HistoryInfo()
        {
            var all = History.Load(); string root = scan != null && scan.IsDrive ? scan.RootPath : Knowledge.Sys;
            var mine = all.Where(s => s.root == root).ToList(); var last = mine.LastOrDefault();
            // An administrator scan sees more folders, so only like is compared with like.
            var prev = last == null ? null : mine.LastOrDefault(s => s != last && s.admin == last.admin);
            return new Obj { { "root", root }, { "points", mine.Select(s => new Obj { { "time", s.time }, { "used", s.used }, { "total", s.total } }).ToList() },
                { "from", prev == null ? 0 : prev.time }, { "to", last == null ? 0 : last.time },
                { "changes", prev == null ? new List<Obj>() : History.Diff(prev.dirs, last.dirs).Select(d => new Obj { { "path", d.Key }, { "delta", d.Value } }).ToList() } };
        }

        object Open(string path)
        {
            if (File.Exists(path)) Process.Start("explorer.exe", "/select,\"" + path + "\"");
            else if (Directory.Exists(path)) Process.Start("explorer.exe", "\"" + path + "\"");
            else throw new ApplicationException("This no longer exists. Scan again to refresh.");
            return true;
        }
        object Elevate()
        {
            try { Process.Start(new ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath, "--scan") { UseShellExecute = true, Verb = "runas" }); }
            catch (System.ComponentModel.Win32Exception) { return false; } // the user said no
            host.Quit(); return true;
        }

        public static string Size(long b)
        {
            string[] u = { "bytes", "KB", "MB", "GB", "TB" }; double v = b; int i = 0;
            while (v >= 1024 && i < 4) { v /= 1024; i++; }
            return v.ToString(i == 0 || v >= 100 ? "0" : "0.0") + " " + u[i];
        }
    }
}
