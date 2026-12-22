using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: AssemblyTitle("SpaceVault")]
[assembly: AssemblyProduct("SpaceVault")]
[assembly: AssemblyDescription("See what fills your drive, and what you can remove")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace SpaceVault
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Everything ships inside the one .exe.
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object o, ResolveEventArgs e)
            {
                byte[] b = Resource(new AssemblyName(e.Name).Name + ".dll"); return b == null ? null : Assembly.Load(b);
            };
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Start(args);
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Start(string[] args) { if (Api.IsAdmin) Native.EnableBackupRead(); Application.Run(new MainForm(args.Contains("--scan"))); }

        public static byte[] Resource(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            { if (s == null) return null; var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }
        }
        public static string Text(string name) { return new UTF8Encoding(false).GetString(Resource(name)).TrimStart('\uFEFF'); }
    }

    sealed class MainForm : Form, IHost
    {
        readonly WebView2 web = new WebView2(); readonly Api api; readonly bool autoScan; bool loaded;
        readonly IntPtr handle;
        public MainForm(bool scanNow)
        {
            autoScan = scanNow; api = new Api(this);
            Text = "SpaceVault"; BackColor = Color.FromArgb(249, 249, 249); StartPosition = FormStartPosition.CenterScreen;
            using (var m = new MemoryStream(Program.Resource("icon.ico"))) Icon = new Icon(m);
            float k; using (var g = CreateGraphics()) k = g.DpiX / 96f;
            var area = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min((int)(1280 * k), area.Width), Math.Min((int)(840 * k), area.Height)); MinimumSize = new Size(Math.Min((int)(820 * k), area.Width), Math.Min((int)(560 * k), area.Height));
            web.Dock = DockStyle.Fill; Controls.Add(web); handle = Handle;
            Load += async delegate { await Boot(); };
        }

        async Task Boot()
        {
            string problem = null;
            try
            {
                Directory.CreateDirectory(History.DataDir);
                string loader = Path.Combine(History.DataDir, "WebView2Loader.dll"); byte[] dll = Program.Resource("WebView2Loader.dll");
                if (!File.Exists(loader) || new FileInfo(loader).Length != dll.Length) File.WriteAllBytes(loader, dll);
                CoreWebView2Environment.SetLoaderDllFolderPath(History.DataDir);
                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(History.DataDir, Api.IsAdmin ? "WebAdmin" : "Web"));
                await web.EnsureCoreWebView2Async(env);
            }
            catch (WebView2RuntimeNotFoundException) { problem = "SpaceVault needs the Microsoft Edge WebView2 Runtime. Windows 11 includes it. On Windows 10, install it from Microsoft and try again."; }
            catch (Exception e) { problem = "SpaceVault could not start its window:\n" + e.Message; }
            if (problem != null) { MessageBox.Show(this, problem, "SpaceVault"); Close(); return; }
            var c = web.CoreWebView2;
            c.Settings.AreDefaultContextMenusEnabled = false; c.Settings.IsStatusBarEnabled = false; c.Settings.AreBrowserAcceleratorKeysEnabled = false;
            // The window only ever shows its own page: no links out, no pop-ups.
            c.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e) { if (loaded) e.Cancel = true; };
            c.NavigationCompleted += delegate { loaded = true; };
            c.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; };
            c.WebMessageReceived += OnMessage;
            c.NavigateToString(Program.Text("index.html").Replace("/*CSS*/", Program.Text("app.css")).Replace("/*JS*/", "window.AUTOSCAN=" + (autoScan ? "true" : "false") + ";\n" + Program.Text("charts.js") + "\n" + Program.Text("app.js")));
        }

        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 }; }

        void OnMessage(object s, CoreWebView2WebMessageReceivedEventArgs e)
        {
            var m = Json().Deserialize<Dictionary<string, object>>(e.TryGetWebMessageAsString());
            Task.Factory.StartNew(delegate
            {
                var r = new Dictionary<string, object> { { "id", m["id"] } };
                try { object args; m.TryGetValue("args", out args); r["data"] = api.Call((string)m["cmd"], args as Dictionary<string, object>); r["ok"] = true; }
                catch (Exception x) { r["ok"] = false; r["error"] = x.Message; }
                Post(r);
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        void Post(object o)
        {
            string j = Json().Serialize(o);
            try { BeginInvoke((Action)delegate { if (web.CoreWebView2 != null) web.CoreWebView2.PostWebMessageAsString(j); }); } catch (InvalidOperationException) { } // window closed
        }

        // IHost
        IntPtr IHost.Handle { get { return handle; } }
        public void Event(string name, object data) { Post(new Dictionary<string, object> { { "ev", name }, { "data", data } }); }
        public bool Confirm(string title, string text)
        {
            return (bool)Invoke((Func<bool>)delegate { return MessageBox.Show(this, text, title, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.OK; });
        }
        public string PickFolder()
        {
            return (string)Invoke((Func<string>)delegate { using (var d = new FolderBrowserDialog { Description = "Choose a folder to scan", ShowNewFolderButton = false }) return d.ShowDialog(this) == DialogResult.OK ? d.SelectedPath : null; });
        }
        public string SavePdf()
        {
            var t = (Task<string>)Invoke((Func<Task<string>>)SavePdfAsync);
            return t.GetAwaiter().GetResult();
        }
        async Task<string> SavePdfAsync()
        {
            string path;
            using (var d = new SaveFileDialog { Filter = "PDF|*.pdf", FileName = "SpaceVault report " + DateTime.Now.ToString("yyyy-MM-dd") + ".pdf" }) { if (d.ShowDialog(this) != DialogResult.OK) return null; path = d.FileName; }
            var p = web.CoreWebView2.Environment.CreatePrintSettings(); p.ShouldPrintBackgrounds = true; p.PageWidth = 8.27; p.PageHeight = 11.69;
            if (!await web.CoreWebView2.PrintToPdfAsync(path, p)) throw new ApplicationException("The PDF could not be saved there. Is the file open?");
            return path;
        }
        public void Quit() { BeginInvoke((Action)Close); }
    }
}
