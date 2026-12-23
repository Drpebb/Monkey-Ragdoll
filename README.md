# MonkeyRagdoll

A BepInEx mod for Gorilla Tag (PC). Your monkey goes limp, and everyone in the room sees it. Version 0.8.0.

It also has a mannequin pose, backflips, spins, a handstand, 26 emotes, an emote recorder and a menu.
**A + X** opens the menu in the headset, **F2** opens it on the monitor.

Mods in public lobbies are against the game's rules and can get an account banned.

## Build it yourself and compare

You need Windows, Gorilla Tag on Steam with BepInEx 5 installed, and the .NET SDK. The release was built with SDK **10.0.402**;
another version can give a slightly different file.

1. Download this repository (Code, Download ZIP) and unpack it, or clone it.
2. Open a terminal in the folder and run this with the path to your own game folder:

```
dotnet build -c Release "-p:GameDir=C:\Program Files (x86)\Steam\steamapps\common\Gorilla Tag"
```

3. The mod is now at `bin\Release\netstandard2.1\MonkeyRagdoll.dll`. Compare it in PowerShell:

```
(Get-Item bin\Release\netstandard2.1\MonkeyRagdoll.dll).Length
Get-FileHash bin\Release\netstandard2.1\MonkeyRagdoll.dll
```

The 0.8.0 DLL:

| | |
| --- | --- |
| Size | 4,316,672 bytes |
| SHA-256 | `79b97383117ff008ce2d4c785ada6754457a48f406181d023c4d8e36165909e1` |

The same hash means it is the same file, byte for byte. The build was checked with the game files of December 2026.

To install, copy the DLL into `Gorilla Tag\BepInEx\plugins`.

## What it touches

- It has no code of its own for web requests, starting programs, the registry or reading passwords.
  What other players see goes through the game's own sync.
- It writes its settings to `BepInEx\config\monkeyragdoll.cfg`, and your emotes to `BepInEx\config\MonkeyRagdoll`.
- It uses Harmony to change some of the game's functions while the game runs, which is how most BepInEx mods work.
- `Tests*.cs` is a self-test. It only runs when the file `BepInEx\config\monkeyragdoll.selftest` exists.

## The files in `Assets`

These are packed into the DLL and make up most of its size.

- `previews.bin` (3.2 MB): the small moving pictures in the menu. Read by `Ui/UiClips.cs`.
- `ui.bin`: the menu's font and icons, made by `tools/ui_assets.py`. Read by `Ui/UiFont.cs`.
- `emotes.bin`: the built-in emotes. Read by `EmoteBook.cs`.

## Credits

Some of the motion comes from the Carnegie Mellon motion capture library (mocap.cs.cmu.edu). Font: Selawik (OFL). Icons: Lucide (ISC).

## License

You may read this code, and build and run it for yourself. You may not share it, reuse it in other projects or sell it. See `LICENSE`.
