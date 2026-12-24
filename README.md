# Kitty Taskbar

A soft taskbar and search for Windows 11, looked after by Mirabelle, a small apricot kitten with a plum blossom at her ear.
It takes the place of the Windows taskbar and of the Windows search while it runs. The Windows taskbar always comes back.

![The bar](docs/bar.jpg)

## Install in 3 steps

1. Download **KittyTaskbarSetup.exe** and double-click it.
2. A blue box says "Windows protected your PC"? The program is not signed by a company, so Windows does not know it yet.
   Click **More info**, then **Run anyway**.
3. Click **Install**. That is all: no admin rights, no account, about 1 MB. Your pinned apps come along, in the same order.

If the box has no "Run anyway" and speaks of **Smart App Control**, Windows blocks every program without a company signature.
You find that switch under Windows Security > App & browser control > Smart App Control settings. While it is on, this
program cannot run. Whether you want to switch it off is your own decision: it protects against all unknown programs, and
on some versions of Windows 11 it cannot be switched on again without a new installation.
Windows 11 in **S mode** only runs programs from the Microsoft Store, so not this one.

## The way back, and back again

| What you want | How |
| --- | --- |
| The normal Windows taskbar, right now | **Ctrl + Alt + Shift + T** |
| The same, with a friendly question | right-click the bar > Back to the Windows taskbar |
| Kitty again | the icon on the desktop, or **Ctrl + Alt + Shift + K** |
| Never again | Windows Settings > Apps > Installed apps > Kitty Taskbar > Uninstall. Nothing stays behind. |

If the program ever crashes, a small guard brings the Windows taskbar back by itself.

## What it can do

![Start, search, quick settings, update, menus, settings and the five colour sets](docs/all.jpg)

- **Start button and search**: the Windows key or a click on Mirabelle. Finds apps, files, settings, web pages and sums.
- **Your apps**: pinned and open ones, small pictures of open windows, middle click for a new window, right click for more.
- **Quick settings**: Wi-Fi, sound, Bluetooth, brightness, music. The signs beside the clock show how strong the Wi-Fi is, whether
  the sound is on and, on a laptop, the battery. Small and sharp screens are no problem: every window fits itself into them.
- **Make it yours** (right-click the bar > Settings): five colour sets, three sizes, bottom or top, all screens or one,
  your own picture on the start button and behind the search.
- **Window helper**: drag a window onto a place. Off until you want it.

## Updates

The program never goes online by itself. Only a click on **Update** in the search asks this page for a newer version. A new
version is used only if its signature fits the key inside the program. If a new version does not start, the old one comes back.
Settings, pins and pictures stay.

The program never asks where you are. Windows shares the list of Wi-Fi networks around you only while Location is switched on; if the
list stays empty, "More Wi-Fi settings" below it always shows all of them.

## Where things are

Program: `%LOCALAPPDATA%\Programs\KittyTaskbar`. Settings, your pictures and the notes (`taskbar.log`): `%APPDATA%\KittyTaskbar`.
If the setup did not work, its notes are in `%TEMP%\KittyTaskbarSetup.log`.

## For the curious

C# and WPF on the .NET Framework 4.8 that is part of Windows 11, with the ManagedShell library. To build it you need the .NET SDK
(9 or newer) and PowerShell 7: `dotnet build KittyTaskbar.csproj -c Release`.

`tools/check.ps1` runs the checks. They use the Debug build, which is a test build: it never shows a real bar and never touches the
real registry, start menu or desktop. `KittyTaskbar.exe --preview <folder>` of that build draws every window into pictures.
`tools/release.ps1` builds program, signed package and setup.

Mirabelle and all pictures are drawn for this program. It is free to use, see LICENSE. The libraries are in NOTICE.
