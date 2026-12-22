# POSSystem (SnackPOS)

A simple, offline point-of-sale app with inventory tracking for a small snack shop, built for Windows.

Features: tap-to-sell screen with sizes and Senior/PWD discounts, Cash and GCash payments, menu items with recipes
that deduct stock automatically, stock tracking with restocks and counts, sales history with cancel, reports,
end-of-day cash count, printing (A4 or receipt printer), automatic backups, PIN-protected admin screens,
switchable colour themes, and in-app updates.

## For developers
Requires the .NET 10 SDK:

```powershell
winget install Microsoft.DotNet.SDK.10
```

```powershell
dotnet test SnackPOS.sln                       # run tests
dotnet run --project src/SnackPOS.App          # run the app
powershell -ExecutionPolicy Bypass -File build\build-installer.ps1   # make dist\releases\SnackPOS-win-Setup.exe
```

The installer is made with [Velopack](https://velopack.io) (`vpk`, pinned in `dotnet-tools.json`; the build script
restores it). It installs per-user to `%LOCALAPPDATA%\SnackPOS` with no admin prompt and adds a desktop shortcut.
The shop's data lives separately in `%LOCALAPPDATA%\SnackPOS-Data` (database, `Backups`, `Logs`), so updates and
uninstalling never touch it.

## Releasing an update
The installed app checks this repo's GitHub Releases for updates (the repo must be public for that to work).

1. Bump `<Version>` in `Directory.Build.props`.
2. Build: `powershell -ExecutionPolicy Bypass -File build\build-installer.ps1 -DownloadPrevious`
   (`-DownloadPrevious` fetches the last release so Velopack can make a small delta update).
3. Upload `dist\releases` to a new GitHub Release, either with
   `dotnet vpk upload github --repoUrl https://github.com/Kairukai/POSSystem --token <personal access token> --publish --tag v<version> -o dist\releases`
   or by hand: create release `v<version>` on GitHub and attach all the files from `dist\releases`.
4. Open apps see "A new version is ready" the next time they start with internet.

Unsigned installers show Windows SmartScreen on first install ("More info" → "Run anyway"); updates don't.

## Testing updates locally
Updates can be tested without GitHub or touching a real install: build two versions under a separate package id
into one folder, install the older one, and point the app at that folder.

```powershell
dotnet publish src\SnackPOS.App\SnackPOS.App.csproj -c Release -o pub1 -p:Version=9.0.1
dotnet vpk pack --packId SnackPOSUpdateTest --packVersion 9.0.1 --packDir pub1 --mainExe SnackPOS.exe --runtime win-x64 --packTitle "SnackPOS Update Test" --shortcuts StartMenuRoot -o feed
# copy feed\SnackPOSUpdateTest-win-Setup.exe aside, then repeat publish + pack with 9.0.2 into the same feed
$env:SNACKPOS_DATA_DIR = "C:\temp\snackpos-test-data"   # never test on real data
$env:SNACKPOS_UPDATE_SOURCE = "$PWD\feed"               # update from this folder instead of GitHub
.\SnackPOSUpdateTest-9.0.1-Setup.exe --silent
& "$env:LOCALAPPDATA\SnackPOSUpdateTest\SnackPOS Update Test.exe"   # banner → Install → restarts on 9.0.2
& "$env:LOCALAPPDATA\SnackPOSUpdateTest\Update.exe" --uninstall --silent
```
