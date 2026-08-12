# ArmorSync

ArmorSync is a small Windows desktop app for syncing Fluffy Mod Manager folders between friends for Monster Hunter Wilds.

It uses Syncthing under the hood so everyone can keep the same mods, armor presets, and cosmetic files installed locally. The goal is simple: if one friend installs or changes supported mod files, the rest of the group can receive the same files in-game without manually copying them around.

## Quick Start

For most users, the only steps are:

1. Download the ZIP from the Releases page.
2. Extract it.
3. Run `ArmorSync.exe`.

After that, ArmorSync will start Syncthing for you and guide you through adding friends and choosing the folder you want to sync.

## What it does

- Starts a local Syncthing instance automatically.
- Shows your Syncthing Device ID so you can share it with friends.
- Lets you add friends by Device ID.
- Sets up a shared folder for Fluffy Mod Manager's Monster Hunter Wilds folder.
- Supports an advanced mode for syncing any other folder you want.
- Writes a restrictive `.stignore` so only the intended mod files are shared.

## Intended use

This project is mainly for:

- Fluffy Mod Manager users.
- Monster Hunter Wilds players who want friends to see the same armor and cosmetic mods.
- Small friend groups that want a consistent local mod setup on each machine.

## Requirements

- Windows
- .NET 8 runtime if you are running from source
- A Syncthing Windows binary placed in the `syncthing` folder next to the app

## First-time setup

1. Clone or download this repository.
2. Put `syncthing.exe` in the `syncthing` folder.
3. Build and run the app.
4. Open ArmorSync and let it start Syncthing.
5. Share your Device ID with friends and add theirs in the Friends section.

If `syncthing.exe` is missing, ArmorSync will show an error at startup.

## Fluffy Mod Manager sync

The main guided workflow is the Fluffy Mod Manager section.

1. Click Locate and point ArmorSync at your Fluffy `Games\MonsterHunterWilds` folder.
2. ArmorSync checks that the folder contains Fluffy-related content such as `Mods`, `installed.ini`, or `Presets`.
3. Click Enable Sync for This Folder.
4. Share your Device ID with friends so they can add you too.

ArmorSync keeps the sync focused on the useful files:

- `Mods`
- `installed.ini`
- `Presets`

It intentionally leaves out backup, logo, wallpaper, and cache-related files.

## Advanced folder sync

If you want to sync something else, use the Other Synced Folders section.

- Pick a folder.
- Give it a label.
- Optionally enable specific file/folder selection.
- Add the folder to Syncthing.

This is useful for things like other mod folders or game-specific autorun content.

## How sharing works

ArmorSync uses Syncthing devices and shared folders.

- Add each friend by their Syncthing Device ID.
- For the guided Fluffy setup, everyone following the same flow gets the same shared folder ID automatically.
- For advanced sync, the folder ID is derived from the folder label, so friends should use the same label if they want to match the same folder.

## Sync behavior

- ArmorSync talks to Syncthing locally on `127.0.0.1:8384`.
- It keeps Syncthing's config isolated under your local application data folder.
- It does not talk to the internet directly; Syncthing handles peer discovery and file transfer, which can work over the internet between friends.
- Removing a folder from ArmorSync only stops syncing it. It does not delete existing files from disk.

## Build and publish

From the project folder:

```powershell
dotnet build
```

For a self-contained publish build:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true
```

If you want a single-file publish, add the usual publish properties to the command or project as needed.

## Folder layout

- `App.xaml` and `App.xaml.cs` - WPF app bootstrap.
- `MainWindow.xaml` and `MainWindow.xaml.cs` - user interface and sync workflow.
- `SyncthingManager.cs` - starts and stops bundled Syncthing.
- `SyncthingApiClient.cs` - local Syncthing REST API wrapper.
- `AppSettings.cs` - saves the last Fluffy folder location.

## Notes

- This app is Windows-only because it uses WPF and WinForms folder dialogs.
- The app stores its settings in your local application data folder.
- If you remove or replace `syncthing.exe`, restart ArmorSync so it can relaunch the correct binary.

## Credits

ArmorSync uses [Syncthing](https://syncthing.net/) for peer-to-peer file synchronization.
Fluffy Mod Manager is credited for the mod management workflow this app is designed to support: [Nexus Mods page](https://www.nexusmods.com/site/mods/818).

