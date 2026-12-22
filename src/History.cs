using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace SpaceVault
{
    /// <summary>Remembers folder sizes from each full-drive scan so growth can be shown. Stored only on this PC.</summary>
    static class History
    {
        public static string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpaceVault");
        static string FilePath { get { return Path.Combine(DataDir, "history.json"); } }
        const long Floor = 20L << 20;

        public sealed class Snap { public int v; public long time; public string root; public bool admin; public long used, total; public Dictionary<string, long> dirs; }

        public static List<Snap> Load()
        {
            try { return (new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Snap>>(File.ReadAllText(FilePath)) ?? new List<Snap>()).Where(x => x.v == 2).ToList(); }
            catch (Exception) { return new List<Snap>(); }
        }

        public static void Record(Scan s)
        {
            if (!s.IsDrive || s.Cancelled) return;
            var snap = new Snap { v = 2, time = Api.Ms(s.Finished), root = s.RootPath, admin = s.Admin, total = s.DriveTotal, used = s.DriveTotal - s.DriveFree, dirs = new Dictionary<string, long>() };
            Walk(s.Root, 0, snap.dirs);
            var all = Load(); all.Add(snap);
            var trimmed = all.GroupBy(x => x.root).SelectMany(g => g.OrderBy(x => x.time).Skip(Math.Max(0, g.Count() - 40))).OrderBy(x => x.time).ToList();
            Directory.CreateDirectory(DataDir);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(trimmed));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
        }
        static void Walk(Node n, int depth, Dictionary<string, long> to)
        {
            if (n.Kids == null || depth >= 6) return;
            foreach (var k in n.Kids) if (k.Size >= Floor) { to[k.Path] = k.Size; Walk(k, depth + 1, to); }
        }

        /// <summary>Changed folders, keeping the deepest one that explains a change instead of repeating every parent.</summary>
        public static List<KeyValuePair<string, long>> Diff(Dictionary<string, long> a, Dictionary<string, long> b)
        {
            var delta = new Dictionary<string, long>();
            foreach (var k in a.Keys.Union(b.Keys))
            {
                long x, y; a.TryGetValue(k, out x); b.TryGetValue(k, out y);
                if (Math.Abs(y - x) >= Floor) delta[k] = y - x;
            }
            var covered = new HashSet<string>();
            foreach (var k in delta.Keys)
            {
                string p = Path.GetDirectoryName(k); long pd;
                if (p != null && delta.TryGetValue(p, out pd) && Math.Sign(pd) == Math.Sign(delta[k]) && Math.Abs(delta[k]) >= Math.Abs(pd) * 0.7) covered.Add(p);
            }
            // Drop anything whose ancestor or descendant is already reported.
            var r = new List<KeyValuePair<string, long>>();
            foreach (var d in delta.Where(d => !covered.Contains(d.Key)).OrderByDescending(d => Math.Abs(d.Value)))
                if (!r.Any(x => Apps.Under(x.Key, d.Key) || Apps.Under(d.Key, x.Key))) r.Add(d);
            return r.Take(16).ToList();
        }
    }
}
