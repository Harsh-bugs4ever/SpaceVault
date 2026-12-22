using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SpaceVault
{
    /// <summary>Explains folders in plain words, and decides what this app will refuse to delete.</summary>
    static class Knowledge
    {
        static string F(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }
        public static readonly string Windows = F(Environment.SpecialFolder.Windows), Home = F(Environment.SpecialFolder.UserProfile),
            Local = F(Environment.SpecialFolder.LocalApplicationData), Roaming = F(Environment.SpecialFolder.ApplicationData),
            PF = F(Environment.SpecialFolder.ProgramFiles), PF86 = F(Environment.SpecialFolder.ProgramFilesX86), PD = F(Environment.SpecialFolder.CommonApplicationData),
            Sys = Path.GetPathRoot(F(Environment.SpecialFolder.Windows));

        // what it is | tag: system, app, cache, yours, dev
        static readonly Dictionary<string, string[]> byPath = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string[]> byName = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        static void P(string path, string tag, string what) { byPath[path.TrimEnd('\\')] = new[] { what, tag }; }
        static void N(string names, string tag, string what) { foreach (var n in names.Split('|')) byName[n] = new[] { what, tag }; }

        static Knowledge()
        {
            P(Windows, "system", "Windows itself. Never delete anything here by hand.");
            P(Windows + @"\WinSxS", "system", "Spare copies of Windows parts, used for updates and repair. Only Windows' own cleanup tool should shrink it.");
            P(Windows + @"\System32", "system", "The core of Windows. The PC will not start without it.");
            P(Windows + @"\SysWOW64", "system", "Windows parts that let older 32-bit programs run.");
            P(Windows + @"\Installer", "system", "Installer files Windows needs to repair or remove your programs.");
            P(Windows + @"\SoftwareDistribution", "system", "Downloaded Windows updates. Use Windows Storage settings to clear it.");
            P(Windows + @"\Temp", "cache", "Temporary files from Windows and installers.");
            P(PF, "app", "Where 64-bit programs are installed. Uninstall programs instead of deleting folders.");
            P(PF86, "app", "Where older 32-bit programs are installed. Uninstall programs instead of deleting folders.");
            P(PF + @"\WindowsApps", "app", "Apps from the Microsoft Store. Remove them in Settings > Apps.");
            P(PD, "app", "Settings and data that programs share between all users.");
            P(PD + @"\Package Cache", "app", "Installers kept so programs can be repaired or removed.");
            P(Sys + "Users", "yours", "Everyone's personal files, settings and app data.");
            P(Home, "yours", "Your personal folder: documents, downloads, desktop and app data.");
            P(Path.Combine(Home, "Downloads"), "yours", "Files you downloaded. Usually the easiest place to free space.");
            P(Path.Combine(Home, "Documents"), "yours", "Your documents.");
            P(Path.Combine(Home, "Desktop"), "yours", "Files on your desktop.");
            P(Path.Combine(Home, "Pictures"), "yours", "Your pictures and screenshots.");
            P(Path.Combine(Home, "Videos"), "yours", "Your videos and screen recordings.");
            P(Path.Combine(Home, "Music"), "yours", "Your music.");
            P(Path.Combine(Home, "OneDrive"), "yours", "Files synced with OneDrive. Deleting here also deletes them online.");
            P(Path.Combine(Home, "AppData"), "app", "Hidden folder where your programs keep settings, caches and data.");
            P(Local, "app", "App data and caches for this PC. Often a hidden space hog.");
            P(Roaming, "app", "App settings and profiles.");
            P(Path.Combine(Home, @"AppData\LocalLow"), "app", "App data for restricted programs such as browser plug-ins and games.");
            P(Path.Combine(Local, "Temp"), "cache", "Temporary files left by programs. Old ones can go: see Clean up.");
            P(Path.Combine(Local, "Packages"), "app", "Data belonging to Microsoft Store apps, including Linux (WSL) disks.");
            P(Path.Combine(Local, "Programs"), "app", "Programs installed only for you. Uninstall them instead of deleting.");
            P(Path.Combine(Local, "Docker"), "dev", "Docker images, containers and volumes, stored in one large virtual disk.");
            P(Path.Combine(Local, "npm-cache"), "cache", "Downloaded JavaScript packages. npm downloads them again when needed.");
            P(Path.Combine(Local, "pip"), "cache", "Downloaded Python packages. pip downloads them again when needed.");
            P(Path.Combine(Local, "ms-playwright"), "dev", "Browsers downloaded for automated testing.");
            P(Path.Combine(Local, "Android"), "dev", "Android developer tools and system images.");
            P(Path.Combine(Home, ".gradle"), "cache", "Downloads and build cache for Java and Android projects.");
            P(Path.Combine(Home, ".m2"), "cache", "Downloaded Java libraries (Maven).");
            P(Path.Combine(Home, ".nuget"), "cache", "Downloaded .NET packages.");
            P(Path.Combine(Home, ".cache"), "cache", "Caches from developer and AI tools. May include downloaded AI models.");
            P(Path.Combine(Home, ".ollama"), "dev", "AI models downloaded by Ollama. Remove them with 'ollama rm'.");
            P(Path.Combine(Home, ".vscode"), "dev", "VS Code extensions.");
            P(Path.Combine(Home, ".cursor"), "dev", "Cursor editor extensions and data.");
            P(Path.Combine(Home, ".android"), "dev", "Android emulator devices.");
            P(Sys + "$Recycle.Bin", "cache", "Deleted files that still use space until the Recycle Bin is emptied.");
            P(Sys + "Recovery", "system", "Windows recovery tools.");
            P(Sys + "System Volume Information", "system", "Restore points and system indexes, managed by Windows.");
            P(Sys + "Windows.old", "cache", "Your previous Windows version, kept so you can go back. Remove it in Storage settings.");
            P(Sys + "PerfLogs", "system", "Windows performance logs.");
            P(Sys + "xampp", "dev", "XAMPP local web server, including its databases and websites.");

            N("node_modules", "dev", "JavaScript packages for a project. 'npm install' brings them back.");
            N(".venv|venv", "dev", "Python packages for one project. Can be recreated from its requirements.");
            N(".git", "dev", "The project's full version history. Deleting it loses that history.");
            N("Cache|Caches|cache2|Code Cache|GPUCache|CachedData|CachedExtensionVSIXs|DawnCache|ShaderCache|_cacache|__pycache__|.cache", "cache", "Temporary copies that make an app faster. Usually recreated automatically.");
            N("CrashDumps|Crashpad|Crash Reports", "cache", "Reports saved when programs crashed.");
            N("Logs|log", "cache", "Activity logs written by a program.");
            N("dist|build|out|target|.next|obj", "dev", "Often build output that a project can generate again.");
            N("User Data", "app", "Browser profile: history, passwords, extensions and cache. Do not delete by hand.");
            N("Screenshots", "yours", "Your screenshots.");
            N("backup|backups|Backup", "yours", "Looks like backup copies. Check before removing.");
            N("extensions", "app", "Add-ons installed in a program.");
        }

        public static string[] Describe(string path, string name, long[] cat, long size)
        {
            string[] r; path = path.TrimEnd('\\');
            if (byPath.TryGetValue(path, out r)) return r;
            if (path.Length == 2) return new[] { "Everything on drive " + path, "yours" };
            if (Apps.Cache != null)
            {
                var a = Apps.Cache.FirstOrDefault(x => x.Folder != null && x.Folder.Equals(path, StringComparison.OrdinalIgnoreCase));
                if (a != null) return new[] { "The program " + a.Name + ". To remove it, uninstall it.", "app" };
            }
            if (byName.TryGetValue(name, out r) && !Apps.Under(path, Windows)) return r;
            if (Apps.Under(path, Windows)) return new[] { "Part of Windows. Leave it alone.", "system" };
            string mix = Mix(cat, size);
            if (Apps.Under(path, PF + @"\WindowsApps")) return new[] { "A Microsoft Store app.", "app" };
            if (Apps.Under(path, PF) || Apps.Under(path, PF86)) return new[] { "Installed program files.", "app" };
            if (Apps.Under(path, PD)) return new[] { "Data shared by a program." , "app" };
            if (Apps.Under(path, Path.Combine(Home, "AppData"))) return new[] { "Data saved by an app." + mix, "app" };
            if (Apps.Under(path, Home) && name.StartsWith(".")) return new[] { "Settings or data for a tool called " + name.TrimStart('.') + "." + mix, "dev" };
            return new[] { mix == "" ? "A folder you or a program created." : mix.Trim(), Apps.Under(path, Home) || !path.StartsWith(Sys, StringComparison.OrdinalIgnoreCase) ? "yours" : "unknown" };
        }

        static string Mix(long[] cat, long size)
        {
            if (cat == null || size <= 0) return "";
            int top = 0; for (int i = 1; i < cat.Length; i++) if (cat[i] > cat[top]) top = i;
            int pct = (int)(100 * cat[top] / size);
            if (top == 8 || pct < 40) return " A mix of file types.";
            return " Mostly " + Kinds.Names[top].ToLowerInvariant() + " (" + pct + "%).";
        }

        /// <summary>Returns null when the item may go to the Recycle Bin, otherwise the reason it may not.</summary>
        public static string WhyNotRecycle(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(new[] { '*', '?', '\0' }) >= 0) return "Not a valid path.";
            // Only full paths: "C:" or "folder" would silently mean something inside the current folder.
            if (!path.StartsWith(@"\\") && !(path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/'))) return "Not a full path.";
            try { path = Path.GetFullPath(path).TrimEnd('\\'); } catch (Exception) { return "Not a valid path."; }
            if (path.StartsWith(@"\\")) return "Network locations are view-only here.";
            if (path.Length <= 3) return "This is a whole drive.";
            string leaf = Path.GetFileName(path), parent = Path.GetDirectoryName(path);
            foreach (var d in new[] { Windows, PF, PF86, PD, Sys + "Recovery", Sys + "Boot", Sys + "EFI", Sys + "Windows.old" })
                if (Apps.Under(path, d)) return d == Windows ? "This is part of Windows." : d == PF || d == PF86 ? "This belongs to an installed program. Uninstall it instead." : "Windows or your programs need this.";
            string rel = path.Substring(3);
            if (rel.StartsWith("Program Files", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("WindowsApps", StringComparison.OrdinalIgnoreCase)) return "This belongs to installed programs.";
            if (rel.StartsWith("$") || rel.StartsWith("System Volume Information", StringComparison.OrdinalIgnoreCase)) return "This is managed by Windows.";
            if (parent.Length <= 3 && (leaf.EndsWith(".sys", StringComparison.OrdinalIgnoreCase) || leaf.StartsWith("bootmgr", StringComparison.OrdinalIgnoreCase) || leaf.Equals("BOOTNXT", StringComparison.OrdinalIgnoreCase))) return "Windows needs this file.";
            // Nothing that contains a folder Windows or the user depends on.
            var keep = new List<string> { Home, Local, Roaming, Path.Combine(Home, @"AppData\LocalLow"), AppDomain.CurrentDomain.BaseDirectory };
            foreach (var f in new[] { "Desktop", "Documents", "Downloads", "Pictures", "Videos", "Music", "OneDrive" }) keep.Add(Path.Combine(Home, f));
            foreach (var f in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic }) if (F(f) != "") keep.Add(F(f));
            foreach (var k in keep) if (Apps.Under(k, path)) return "This holds your main folders. Open it and choose something inside.";
            if (Apps.Under(path, Sys + "Users") && !Apps.Under(path, Home) && !Apps.Under(path, Sys + @"Users\Public")) return "This belongs to another user.";
            foreach (var b in new[] { "Microsoft", "Packages", "Programs", "Temp" }) if (path.Equals(Path.Combine(Local, b), StringComparison.OrdinalIgnoreCase) || path.Equals(Path.Combine(Roaming, b), StringComparison.OrdinalIgnoreCase)) return "Many apps share this folder.";
            if (Apps.Under(path, Path.Combine(Roaming, "Microsoft")) || Apps.Under(path, Path.Combine(Local, "Microsoft"))) return "Windows and Microsoft apps store data here.";
            if (Apps.Under(path, Path.Combine(Local, "Programs"))) return "This belongs to an installed program. Uninstall it instead.";
            if (Apps.Under(path, Path.Combine(Home, @".android\avd"))) return "Part of an Android emulator. Delete the emulator in Android Studio > Device Manager.";
            foreach (var d in new[] { "Docker", "wsl" }) if (Apps.Under(path, Path.Combine(Local, d))) return "This holds a whole Docker or Linux system. See Clean up for the safe way.";
            if (Apps.Under(path, Home) && path.IndexOf(@"\AppData\", StringComparison.OrdinalIgnoreCase) > 0 && Kinds.Ext(leaf) == "vhdx") return "This is a whole Docker or Linux system. See Clean up for the safe way.";
            foreach (var d in new[] { @"Google\Chrome", @"BraveSoftware\Brave-Browser" }) { string b = Path.Combine(Local, d); if (Apps.Under(path, b) || Apps.Under(b, path)) return "Your browser profile is in here, with passwords and bookmarks. Use Clean up to clear its cache."; }
            if (Apps.Cache != null)
                foreach (var a in Apps.Cache) if (a.Folder != null && (Apps.Under(a.Folder, path) || Apps.Under(path, a.Folder))) return "This belongs to " + a.Name + ". Uninstall it instead.";
            return null;
        }
    }
}
