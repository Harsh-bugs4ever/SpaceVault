using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpaceVault
{
    struct Entry
    {
        public string Name; public uint Attr; public uint Tag;
        public long Logical, Alloc, Write, Create, Id;
        public bool IsDir { get { return (Attr & 0x10) != 0; } }
        /// <summary>Junctions and symlinks point somewhere else; following them would count things twice.</summary>
        public bool IsLink { get { return (Attr & 0x400) != 0 && (Tag & 0x20000000) != 0; } }
        /// <summary>OneDrive-style placeholder: listing it could trigger a download, so it is left alone.</summary>
        public bool IsCloudOnly { get { return (Attr & 0x440000) != 0; } }
    }

    sealed class Node
    {
        public string Name; public Node Parent; public List<Node> Kids;
        public long Size, Own, Files, OwnFiles, Dirs, Last, OwnLast;
        public long[] Cat; public bool Denied;

        public string Path
        {
            get
            {
                if (Parent == null) return Name;
                var parts = new List<string>();
                Node n = this;
                while (n.Parent != null) { parts.Add(n.Name); n = n.Parent; }
                parts.Reverse();
                return n.Name.TrimEnd('\\') + "\\" + string.Join("\\", parts);
            }
        }
        public Node Kid(string name)
        {
            if (Kids == null) return null;
            foreach (var k in Kids) if (string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase)) return k;
            return null;
        }
    }

    sealed class BigFile { public Node Dir; public string Name; public long Size, Write, Id; public string Path { get { return Dir.Path.TrimEnd('\\') + "\\" + Name; } } }

    static class Kinds
    {
        // Index = colour slot in the UI; the last one is always neutral grey.
        public static readonly string[] Names = { "Programs & system", "Videos", "Pictures & design", "Archives & installers", "Documents", "Code & developer", "Databases & virtual disks", "Music & audio", "Other" };
        public const int Count = 9;
        static readonly Dictionary<string, int> map = Build();
        static Dictionary<string, int> Build()
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string[] lists = {
                "exe dll sys drv ocx cpl mui winmd ax efi pdb lib node pyd so com scr cat inf msc msix appx",
                "mp4 mkv avi mov wmv webm flv m4v mpg mpeg 3gp vob mts",
                "jpg jpeg png gif bmp webp heic tif tiff svg ico raw cr2 nef arw dng psd ai cdr eps indd xcf dwg dxf blend fbx obj stl skp fig",
                "zip rar 7z tar gz tgz xz bz2 zst cab iso img msi msp msu dmg pkg deb rpm apk jar war whl nupkg vsix crx esd wim asar",
                "pdf doc docx xls xlsx ppt pptx odt ods odp txt rtf epub csv md one onepkg pst ost xps",
                "js mjs cjs jsx ts tsx py pyc ipynb java class c cc cpp h hpp cs go rs php rb html htm css scss json xml yml yaml sql sh ps1 bat map lock vue swift kt dart pack idx o a rlib",
                "db sqlite sqlite3 mdb accdb mdf ldf ndf ibd vhd vhdx vmdk vdi qcow2 avhdx wt bson gguf safetensors onnx pt pth parquet ibdata1 edb bin",
                "mp3 wav flac aac m4a ogg wma opus aiff mid"
            };
            for (int i = 0; i < lists.Length; i++) foreach (var e in lists[i].Split(' ')) d[e] = i;
            return d;
        }
        /// <summary>Page files Windows has open now, by full path. A damaged setting can give them any name.</summary>
        public static readonly HashSet<string> PageFiles = ReadPageFiles();
        static HashSet<string> ReadPageFiles()
        {
            var r = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management"))
                    foreach (var p in (k.GetValue("ExistingPageFiles") as string[]) ?? new string[0])
                        if (p.StartsWith(@"\??\") && p.Length > 7 && p[5] == ':' && Usable(p.Substring(4))) r.Add(p.Substring(4));
            }
            catch (Exception) { }
            return r;
        }
        /// <summary>Damaged entries can hold characters no real file name has; .NET throws on those.</summary>
        static bool Usable(string p) { return p.IndexOf(':', 2) < 0 && p.IndexOfAny(new[] { '?', '*', '"', '<', '>', '|' }) < 0 && !p.Any(c => c < 32); }
        public static int Of(string folder, string name) { return PageFiles.Contains(folder.TrimEnd('\\') + "\\" + name) ? 0 : Of(name); }
        public static string Ext(string name)
        {
            int i = name.LastIndexOf('.');
            if (i < 0 || i == name.Length - 1 || name.Length - i > 13) return "";
            return name.Substring(i + 1).ToLowerInvariant();
        }
        public static int Of(string name)
        {
            int c;
            if (name.Equals("pagefile.sys", StringComparison.OrdinalIgnoreCase) || name.Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase)) return 0;
            return map.TryGetValue(Ext(name), out c) ? c : 8;
        }
    }

    sealed class Scan
    {
        const long BigFileFloor = 10L << 20;
        public Node Root; public string RootPath; public DateTime Finished;
        public List<BigFile> Big = new List<BigFile>();
        public List<string> DeniedPaths = new List<string>();
        public int DeniedCount; public bool Admin, Cancelled, IsDrive;
        public long HardLinkSaved, DriveTotal, DriveFree;
        public double Seconds;

        // live progress
        public long FilesSeen, BytesSeen; public volatile string Current = "";
        volatile bool cancel;
        public void Cancel() { cancel = true; }

        // One file can appear in several folders (hard links). It is counted once, in a folder chosen by a fixed rule.
        struct Owner { public Node Dir; public byte Kind; }
        struct Link { public long Id, Size; public Node Dir; public string Name; }
        readonly Dictionary<long, Owner>[] seen = new Dictionary<long, Owner>[64];
        readonly List<Link> links = new List<Link>();
        bool dedupe;
        BlockingCollection<KeyValuePair<Node, string>> queue;
        int pending;

        public void Run(string root)
        {
            var started = DateTime.UtcNow;
            root = root.Length <= 3 ? root.Substring(0, 1).ToUpperInvariant() + @":\" : root.TrimEnd('\\');
            RootPath = root; IsDrive = root.Length == 3;
            Root = new Node { Name = root };
            for (int i = 0; i < 64; i++) seen[i] = new Dictionary<long, Owner>();
            try
            {
                var di = new DriveInfo(root.Substring(0, 1));
                DriveTotal = di.TotalSize; DriveFree = di.TotalFreeSpace;
                dedupe = di.DriveFormat == "NTFS";
            }
            catch (Exception) { }

            ReadAll(root);
            Cancelled = cancel;
            if (!cancel) SettleLinks();
            Aggregate();
            Big.Sort((a, b) => b.Size.CompareTo(a.Size));
            for (int i = 0; i < 64; i++) seen[i] = null;
            Finished = DateTime.Now; Seconds = (DateTime.UtcNow - started).TotalSeconds;
        }

        /// <summary>
        /// Threads meet shared files in a different order on every scan. Without a fixed owner, folders would seem to
        /// grow and shrink between scans. Rule: first by path, with Windows' spare-parts store (WinSxS) always last.
        /// </summary>
        void SettleLinks()
        {
            var paths = new Dictionary<Node, string>();
            Func<Node, string> key = delegate(Node n)
            {
                string p; if (paths.TryGetValue(n, out p)) return p;
                p = n.Path; p = (p.IndexOf(@"\WinSxS", StringComparison.OrdinalIgnoreCase) >= 0 ? "1" : "0") + p.ToUpperInvariant();
                paths[n] = p; return p;
            };
            var big = new Dictionary<long, BigFile>(); foreach (var b in Big) big[b.Id] = b;
            foreach (var g in links.GroupBy(l => l.Id))
            {
                var owner = seen[(int)((ulong)g.Key % 64)][g.Key];
                var best = g.OrderBy(l => key(l.Dir), StringComparer.Ordinal).ThenBy(l => l.Name, StringComparer.Ordinal).First();
                if (string.CompareOrdinal(key(best.Dir), key(owner.Dir)) >= 0) continue;
                owner.Dir.Own -= best.Size; owner.Dir.Cat[owner.Kind] -= best.Size;
                best.Dir.Own += best.Size; best.Dir.Cat[Kinds.Of(best.Name)] += best.Size;
                BigFile b; if (big.TryGetValue(g.Key, out b)) { b.Dir = best.Dir; b.Name = best.Name; }
            }
            links.Clear();
        }

        void ReadAll(string root)
        {
            queue = new BlockingCollection<KeyValuePair<Node, string>>(new ConcurrentStack<KeyValuePair<Node, string>>());
            pending = 1; queue.Add(new KeyValuePair<Node, string>(Root, root));
            var threads = new List<Thread>();
            int n = Math.Max(2, Math.Min(12, Environment.ProcessorCount));
            for (int i = 0; i < n; i++)
            {
                var t = new Thread(Worker) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
                threads.Add(t); t.Start();
            }
            foreach (var t in threads) t.Join();
        }

        void Worker()
        {
            var big = new List<BigFile>();
            IntPtr buf = Marshal.AllocHGlobal(Dir.BufferSize);
            try
            {
                foreach (var w in queue.GetConsumingEnumerable())
                {
                    try { if (!cancel) ReadFolder(w.Key, w.Value, buf, big); }
                    catch (Exception) { w.Key.Denied = true; }
                    if (Interlocked.Decrement(ref pending) == 0) queue.CompleteAdding();
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            lock (Big) Big.AddRange(big);
        }

        void Push(Node n, string path) { Interlocked.Increment(ref pending); queue.Add(new KeyValuePair<Node, string>(n, path)); }

        void ReadFolder(Node node, string path, IntPtr buf, List<BigFile> big)
        {
            Current = path;
            long files = 0, bytes = 0, linked = 0; var cat = new long[Kinds.Count];
            string prefix = path.EndsWith("\\") ? path : path + "\\";
            bool ok = Dir.Read(path, buf, delegate(Entry e)
            {
                if (e.IsDir)
                {
                    if (e.IsLink || (e.Attr & 0x40000) != 0) return;
                    var kid = new Node { Name = e.Name, Parent = node, OwnLast = 0 };
                    if (node.Kids == null) node.Kids = new List<Node>();
                    node.Kids.Add(kid);
                    Push(kid, prefix + e.Name);
                    return;
                }
                files++;
                if (e.Write > node.OwnLast) node.OwnLast = e.Write;
                long size = e.Alloc; int kind = Kinds.Of(path, e.Name);
                if (size > 0 && dedupe && e.Id != 0)
                {
                    var set = seen[(int)((ulong)e.Id % 64)];
                    bool first; lock (set) { first = !set.ContainsKey(e.Id); if (first) set[e.Id] = new Owner { Dir = node, Kind = (byte)kind }; }
                    if (!first) { lock (links) links.Add(new Link { Id = e.Id, Size = size, Dir = node, Name = e.Name }); linked += size; size = 0; }
                }
                bytes += size;
                cat[kind] += size;
                if (size >= BigFileFloor) big.Add(new BigFile { Dir = node, Name = e.Name, Size = size, Write = e.Write, Id = e.Id });
            });
            node.Own = bytes; node.OwnFiles = files; node.Cat = cat;
            if (!ok)
            {
                node.Denied = true; Interlocked.Increment(ref DeniedCount);
                lock (DeniedPaths) if (DeniedPaths.Count < 200) DeniedPaths.Add(path);
                // The Store-apps folder can't be listed without admin rights, but each app inside it can be.
                if (path.EndsWith(@"\Program Files\WindowsApps", StringComparison.OrdinalIgnoreCase) && node.Kids == null)
                {
                    foreach (var p in Apps.StorePackageFolders())
                        if (System.IO.Path.GetDirectoryName(p).Equals(path, StringComparison.OrdinalIgnoreCase))
                        {
                            if (node.Kids == null) node.Kids = new List<Node>();
                            var kid = new Node { Name = System.IO.Path.GetFileName(p), Parent = node };
                            node.Kids.Add(kid); Push(kid, p);
                        }
                }
            }
            Interlocked.Add(ref FilesSeen, files); Interlocked.Add(ref BytesSeen, bytes); Interlocked.Add(ref HardLinkSaved, linked);
        }

        void Aggregate()
        {
            var order = new List<Node> { Root };
            for (int i = 0; i < order.Count; i++) if (order[i].Kids != null) order.AddRange(order[i].Kids);
            for (int i = order.Count - 1; i >= 0; i--)
            {
                var n = order[i];
                if (n.Cat == null) n.Cat = new long[Kinds.Count];
                n.Size += n.Own; n.Files += n.OwnFiles; if (n.OwnLast > n.Last) n.Last = n.OwnLast;
                var p = n.Parent;
                if (p == null) continue;
                if (p.Cat == null) p.Cat = new long[Kinds.Count];
                p.Size += n.Size; p.Files += n.Files; p.Dirs += n.Dirs + 1; if (n.Last > p.Last) p.Last = n.Last;
                for (int c = 0; c < Kinds.Count; c++) p.Cat[c] += n.Cat[c];
            }
        }

        public Node Find(string path)
        {
            if (Root == null || path == null) return null;
            string r = Root.Name.TrimEnd('\\'); path = path.TrimEnd('\\');
            if (path.Equals(r, StringComparison.OrdinalIgnoreCase)) return Root;
            if (!path.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase)) return null;
            var n = Root;
            foreach (var part in path.Substring(r.Length + 1).Split('\\')) { n = n.Kid(part); if (n == null) return null; }
            return n;
        }

        /// <summary>Keeps the picture honest after something is deleted, without a full rescan.</summary>
        public void Remove(string path)
        {
            var n = Find(path);
            if (n != null && n.Parent != null)
            {
                n.Parent.Kids.Remove(n);
                for (var p = n.Parent; p != null; p = p.Parent)
                { p.Size -= n.Size; p.Files -= n.Files; p.Dirs -= n.Dirs + 1; for (int c = 0; c < Kinds.Count; c++) p.Cat[c] -= n.Cat[c]; }
                Big.RemoveAll(b => { for (var d = b.Dir; d != null; d = d.Parent) if (d == n) return true; return false; });
                return;
            }
            var dir = Find(System.IO.Path.GetDirectoryName(path)); if (dir == null) return;
            string name = System.IO.Path.GetFileName(path);
            var bf = Big.FirstOrDefault(b => b.Dir == dir && b.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            long size = bf != null ? bf.Size : lastFileSize;
            if (bf != null) Big.Remove(bf);
            dir.Own -= size; dir.OwnFiles--; int k = Kinds.Of(dir.Path, name);
            for (var p = dir; p != null; p = p.Parent) { p.Size -= size; p.Files--; p.Cat[k] -= size; }
        }
        long lastFileSize;
        public void RemoveFile(string path, long size) { lastFileSize = size; Remove(path); lastFileSize = 0; }
    }

    static unsafe class Dir
    {
        public const int BufferSize = 128 * 1024;

        /// <summary>Lists one folder straight from the file system: real size on disk, file id and link type in a single call.</summary>
        public static bool Read(string path, IntPtr buf, Action<Entry> each)
        {
            using (var h = Native.CreateFileW(Native.Long(path), 1, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero))
            {
                if (h.IsInvalid) return false;
                bool any = false;
                while (Native.GetFileInformationByHandleEx(h, 10, buf, BufferSize))
                {
                    any = true;
                    byte* p = (byte*)buf;
                    while (true)
                    {
                        int next = *(int*)p; int len = *(int*)(p + 60);
                        var e = new Entry
                        {
                            Create = *(long*)(p + 8), Write = *(long*)(p + 24), Logical = *(long*)(p + 40), Alloc = *(long*)(p + 48),
                            Attr = *(uint*)(p + 56), Tag = *(uint*)(p + 64), Id = *(long*)(p + 96),
                            Name = new string((char*)(p + 104), 0, len / 2)
                        };
                        if (e.Name != "." && e.Name != "..") each(e);
                        if (next == 0) break;
                        p += next;
                    }
                }
                int err = Marshal.GetLastWin32Error();
                return any || err == 18 || err == 2;
            }
        }

        public static List<Entry> List(string path)
        {
            var r = new List<Entry>(); IntPtr buf = Marshal.AllocHGlobal(BufferSize);
            try { return Read(path, buf, r.Add) ? r : null; } finally { Marshal.FreeHGlobal(buf); }
        }

        /// <summary>Size of one folder. With a cutoff, counts only files untouched since then.</summary>
        public static long Measure(string path, long cutoff = long.MaxValue)
        {
            long total = 0; var todo = new Stack<string>(); todo.Push(path);
            IntPtr buf = Marshal.AllocHGlobal(BufferSize);
            try
            {
                while (todo.Count > 0)
                {
                    string d = todo.Pop();
                    Read(d, buf, delegate(Entry e)
                    {
                        if (e.IsDir) { if (!e.IsLink && !e.IsCloudOnly) todo.Push(d.TrimEnd('\\') + "\\" + e.Name); }
                        else if (e.Write < cutoff && e.Create < cutoff) total += e.Alloc;
                    });
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return total;
        }

        /// <summary>Permanently deletes a folder's old contents (never the folder itself, never through links). Files in use are skipped.</summary>
        public static long DeleteContents(string path, long cutoff, ref int skipped)
        {
            long freed = 0; var items = List(path);
            if (items == null) return 0;
            foreach (var e in items)
            {
                string full = path.TrimEnd('\\') + "\\" + e.Name;
                if ((e.Attr & 0x400) != 0) continue;
                if (e.IsDir)
                {
                    freed += DeleteContents(full, cutoff, ref skipped);
                    if (e.Create < cutoff && e.Write < cutoff) Native.RemoveDirectoryW(Native.Long(full)); // only succeeds when empty
                }
                else if (e.Write < cutoff && e.Create < cutoff)
                {
                    if ((e.Attr & 1) != 0) Native.SetFileAttributesW(Native.Long(full), 0x80);
                    if (Native.DeleteFileW(Native.Long(full))) freed += e.Alloc; else skipped++;
                }
            }
            return freed;
        }
    }
}
