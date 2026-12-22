using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
namespace SpaceVault
{
    /// <summary>Checks that never delete anything: scanning, the refusal rules, parsing, and cancelling a confirmation.</summary>
    static class Tests
    {
        static int fails;
        static void Ok(bool c, string what) { Console.WriteLine((c ? "pass  " : "FAIL  ") + what); if (!c) fails++; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool CreateHardLinkW(string a, string b, IntPtr c);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool CreateDirectoryW(string a, IntPtr b);
        static void Junction(string link, string target) { var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"") { UseShellExecute = false, CreateNoWindow = true }); p.WaitForExit(); }
        static void Make(string p, int kb) { Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllBytes(p, new byte[kb * 1024]); }

        /// <summary>A host that always answers Cancel.</summary>
        sealed class SaysNo : IHost
        {
            public string Asked; public bool Confirm(string t, string x) { Asked = t; return false; }
            public string PickFolder() { return null; } public string SavePdf() { return null; } public void Event(string n, object d) { } public void Quit() { } public IntPtr Handle { get { return IntPtr.Zero; } }
        }

        static int Main(string[] a)
        {
            string t = Path.GetFullPath(a[0]);
            if (Directory.Exists(t)) { Console.WriteLine("Give a folder that doesn't exist yet"); return 2; }

            string r = t + @"\scan", keep = t + @"\outside";
            Make(r + @"\a\movie.mp4", 12000); Make(r + @"\a\b\pic.jpg", 100); Make(r + @"\c\code.ts", 40); Make(keep + @"\other.txt", 64);
            CreateHardLinkW(r + @"\c\samefile.mp4", r + @"\a\movie.mp4", IntPtr.Zero);
            Junction(r + @"\loop", r); Junction(r + @"\out", keep);
            string deep = @"\\?\" + r + @"\deep"; CreateDirectoryW(deep, IntPtr.Zero);
            for (int i = 0; i < 8; i++) { deep += "\\" + new string((char)('a' + i), 40); CreateDirectoryW(deep, IntPtr.Zero); }
            File.WriteAllBytes(deep + @"\far.zip", new byte[8192]);
            var s = new Scan(); s.Run(r);
            Ok(s.Root.Size == (12000 + 100 + 40 + 8) * 1024L, "sizes add up; hard link counted once, junctions not followed (" + s.Root.Size + ")");
            Ok(s.Root.Files == 5, "file count"); Ok(s.HardLinkSaved == 12000 * 1024L, "hard link recognised");
            Ok(s.Root.Cat.Sum() == s.Root.Size, "file types add up to the folder total"); Ok(s.Root.Cat[5] == 40 * 1024, ".ts is code, not video");
            Ok(s.Big.Count == 1 && s.Big[0].Path.EndsWith("mp4"), "big file listed once"); Ok(Dir.Measure(r + @"\deep") == 8192, "paths over 260 characters");
            foreach (var n in new[] { s.Root, s.Find(r + @"\a") }) Ok(n.Own + (n.Kids ?? new List<Node>()).Sum(k => k.Size) == n.Size, "children sum to parent: " + n.Name);
            Make(r + @"\z\shared.dll", 11000); Directory.CreateDirectory(r + @"\WinSxS"); Directory.CreateDirectory(r + @"\m");
            CreateHardLinkW(r + @"\WinSxS\shared.dll", r + @"\z\shared.dll", IntPtr.Zero); CreateHardLinkW(r + @"\m\shared.dll", r + @"\z\shared.dll", IntPtr.Zero);
            bool same = true; for (int i = 0; i < 40; i++) { var q = new Scan(); q.Run(r); same &= q.Find(r + @"\m").Size == 11000 * 1024 && q.Find(r + @"\z").Size == 0 && q.Find(r + @"\WinSxS").Size == 0 && q.Find(r + @"\a").Size == 12100 * 1024 && q.Root.Cat.Sum() == q.Root.Size && q.Big.Any(b => b.Path == r + @"\m\shared.dll"); }
            Ok(same, "shared files go to the same folder on 40 scans out of 40");
            long before = s.Root.Size; s.Remove(r + @"\a\b"); Ok(s.Root.Size == before - 100 * 1024, "totals update when an item leaves the picture");

            string H = Knowledge.Home;
            foreach (var p in new[] { @"C:\", "C:", "C:x", "folder", @"\Users", @"C:\Windows", @"C:\Windows\System32\x.dll", @"c:\WINDOWS\..\Windows\Temp", @"C:\Program Files\Foo", @"D:\Program Files\Foo", @"C:\ProgramData\x", @"C:\Users", H, H + @"\AppData", H + @"\AppData\Local", H + @"\Documents", H + @"\Downloads\", H + @"\Documents\..", H + @"\AppData\Local\Microsoft\Edge", @"C:\Users\someoneelse\file", @"C:\pagefile.sys", @"C:\bootmgr", @"\\server\share\x", H + @"\*", "", null, @"C:\$Recycle.Bin", @"C:\System Volume Information\x", H + @"\AppData\Local\Docker\wsl\disk\docker_data.vhdx", H + @"\AppData\Local\wsl\x\ext4.vhdx", H + @"\AppData\Local\Packages\Ubuntu\LocalState\ext4.vhdx", H + @"\AppData\Local\Google", H + @"\AppData\Local\Programs\x\x.exe", H + @"\.android\avd\a.avd\ram.img", H + @"\AppData\Local\Google\Chrome\User Data\Default" })
                Ok(Knowledge.WhyNotRecycle(p) != null, "refuses " + (p ?? "(null)"));
            foreach (var p in new[] { H + @"\Downloads\setup.exe", H + @"\Videos\old.mp4", @"D:\movies\x.mkv", H + @"\code\app\node_modules" }) Ok(Knowledge.WhyNotRecycle(p) == null, "allows " + p);

            var h = new SaysNo(); var api = new Api(h);
            api.Call("recycle", new Dictionary<string, object> { { "paths", new object[] { keep + @"\other.txt" } } });
            Ok(h.Asked != null && File.Exists(keep + @"\other.txt"), "asks first, and Cancel keeps the file");
            h.Asked = null; string refused = null; try { api.Call("recycle", new Dictionary<string, object> { { "paths", new object[] { H + @"\Documents" } } }); } catch (ApplicationException e) { refused = e.Message; }
            Ok(refused != null && h.Asked == null, "a protected folder is refused before any prompt");

            string exe, args;
            Apps.SplitCommand("\"C:\\A B\\un.exe\" /x", out exe, out args); Ok(exe == @"C:\A B\un.exe" && args == "/x", "quoted uninstall command");
            Apps.SplitCommand(@"C:\Program Files\A\unins000.exe /S", out exe, out args); Ok(exe == @"C:\Program Files\A\unins000.exe" && args == "/S", "unquoted path with spaces");
            Apps.SplitCommand("MsiExec.exe /I{AB}", out exe, out args); Ok(exe == "MsiExec.exe" && args == "/I{AB}", "msi command");
            Ok(Apps.Rot13("Puebzr") == "Chrome", "usage names decode"); Ok(Apps.Norm("Microsoft Visual Studio Code (User)") == Apps.Norm("Microsoft Visual Studio Code"), "app name matching"); Ok(Apps.Norm("Recordly 1.4.0") == "recordly", "version stripped");
            Ok(!Apps.SameApp("Python 3.13 (64-bit)", "Python 3.14.7 (64-bit)") && Apps.SameApp("Python 3.14 (64-bit)", "Python 3.14.7 (64-bit)") && Apps.SameApp("Recordly", "Recordly 1.4.0"), "versions side by side stay apart");
            Cleanup.Find(p => 0, null); Ok(true, "cleanup list loads on this PC");
            Ok(!Apps.Under(@"C:\Foo Bar", @"C:\Foo"), "similar folder names are not confused");
            var kinds = new Dictionary<string, string> { { "Microsoft Visual C++ v14 Redistributable (x64)", "runtime" }, { "Git", "tool" }, { "GitHub Desktop", "app" }, { "Java(TM) SE Development Kit 24.0.2 (64-bit)", "tool" }, { "CorelDRAW Graphics Suite 2026", "app" }, { "McAfee", "security" }, { "Docker Desktop", "app" } };
            foreach (var k in kinds) { var i = new AppInfo { Name = k.Key }; Apps.Classify(i); Ok(i.Kind == k.Value, k.Key + " is " + k.Value + " (" + i.Kind + ")"); }

            long M = 1 << 20; var d1 = new Dictionary<string, long> { { @"C:\U", 1000 * M }, { @"C:\U\D", 500 * M }, { @"C:\X", 90 * M } }; var d2 = new Dictionary<string, long> { { @"C:\U", 1300 * M }, { @"C:\U\D", 800 * M } };
            var df = History.Diff(d1, d2); Ok(df.Count == 2 && df[0].Key == @"C:\U\D" && df[0].Value == 300 * M && df[1].Value == -90 * M, "growth points at the folder that caused it");
            Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED"); return fails;
        }
    }
}
