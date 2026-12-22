# SpaceVault

Shows what fills your drive, folder by folder, and helps you decide what to remove.

**Get it:** download the installer, or the single `SpaceVault.exe`, from [Releases](https://github.com/Harsh-bugs4ever/SpaceVault/releases). It needs Windows 11, or Windows 10 with the WebView2 Runtime.

| Page | What it does |
|---|---|
| Overview | Free space, a pie of the drive, and how much you can get back |
| Folders | Any folder as a pie, rings or blocks, what it is for, and everything in it as a tree |
| Apps | When you last opened each app, its size, and which ones you may not need |
| Clean up | Caches, old installers, packages in idle projects, and bigger steps such as Docker |
| Biggest files | The 300 largest files |
| Changes | Which folders grew or shrank since the last scan |

**Deleting.** Nothing is removed without a confirmation. Files and folders you choose go to the Recycle Bin. Caches listed as "Clear" and emptying the bin are permanent. Windows, program folders, browser profiles, and Docker or Linux disks are locked.

**App usage** comes from records Windows keeps. Command-line tools and background services leave few traces, so they are marked "Can't tell". Running as administrator adds more records.

**Your data** stays on this PC. Scan history is in `%LOCALAPPDATA%\SpaceVault`.

**Build:** `.\build.ps1`, or `.\build.ps1 -TestIn C:\some\new\folder` to run the tests too. It uses the C# compiler that is part of Windows.

**Release:** push a tag such as `v1.0.0`. GitHub builds, tests and drafts the release; you check it and publish. To make the installer yourself, run `.\installer\build-installer.ps1`.

**Licence:** MIT. The WebView2 files in `lib` are Microsoft's, under `lib\WebView2-LICENSE.txt`.
