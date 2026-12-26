# Handoff

Start here when continuing this project in a new session or on another computer.

## Goal

A fork of [Camera2](https://github.com/kinsi55/CS_BeatSaber_Camera2) that behaves like the original, runs on Beat Saber 1.47, and is cheap to update for later game versions. The owner also wants as many of their 1.40.8 mods as possible on 1.47. Camera2, SongCore and ScoreSaber are required.

## Decisions

| Decision | Reason |
|---|---|
| Build on the BeatSaber-Latest-Modpack port instead of rewriting | It was the strongest of the existing 1.46/1.47 ports. MIT licence, history kept |
| Do not fork or rewrite BSIPA | 4.3.8 is verified for 1.47.0 and other mods depend on it |
| Keep BSIPA calls in few places | The unreleased version 5 renames its namespaces |
| Official mod builds first, source builds second, no prebuilt DLLs from unofficial forks | Safety |
| Never commit `game/`, `refs/` or `dist/` | They contain game files or other people's binaries |

Background and sources: [RESEARCH.md](RESEARCH.md).

## Status (2026-12-25)

- Done and merged into `main`: rendering work for URP, fail-safe game hooks (`Compat/`), and a checker for new game versions (`tools/CompatCheck`).
- The checker finds nothing broken on 1.46.0 or on the real 1.47.0 game files.
- In progress: source builds of the missing mods.
- BSIPA, the official mods and our Camera2 are installed in the 1.47.0 game folder. The first launches crashed because of a wrong Unity file (see Pitfalls). That is fixed, but **no launch has reached the menu yet.**
- Nothing has been pushed. No fork exists on GitHub yet.

## Building

Needs the .NET 9 SDK and PowerShell 7. No game install is needed.

```powershell
tools\setup-refs.ps1 -GameVersion 1.47.0
tools\build.ps1 -GameVersion 1.47.0 -Configuration Release
```

The result is `bin\1.47.0\Release\Final\Plugins\Camera2.dll`. Always build with `build.ps1`: it sets options without which a restore can hang for minutes.

`tools\get-mods.ps1` downloads official BeatMods releases with their dependencies and checks their hashes.

## When a new Beat Saber version comes out

```powershell
tools\check.ps1 -GameVersion 1.48.0 -Baseline 1.47.0
```

This downloads the new reference assemblies, builds the mod and lists everything it uses that is gone or changed, without the game. If the mod does not compile, the 1.47.0 build is checked instead. References are made by the community and can take a while to appear; `CompatCheck` can also check a real game folder.

- Add `-Refresh` once BSML or another dependency has a release for the new version.
- It cannot see changed behaviour behind an unchanged signature, GameObject and scene names, shaders or menu layouts. Those need a test in the game.
- `.github/workflows/build.yml` runs the build and the check on GitHub. It has never run there yet.

## Where game updates are handled

- `Compat/GamePatches.cs` lists every Harmony patch. **A new patch class must be added there, or it is not applied.** Each patch is applied on its own, so a game update only costs the feature whose hook broke.
- `Compat/GameInternals.cs` holds the private game fields we read. If a field is renamed, add the new name next to the old one.
- `Compat/Mods.cs` is the only way to reach other mods. SongCore, ScoreSaber and SiraUtil are optional and must not be referenced directly.
- `Compat/CameraStartup.cs` creates the cameras, with a fallback if the startup hook does not fire.
- On startup the log lists game, Unity and mod versions, and which hooks are OK, failed or skipped. Start there when something is broken.
- `HarmonyPatches/GlobalFPSCap` could not be tested outside the game, so check the frame rate in the menu and in a song.

## Mods from the 1.40.8 setup

- **Installed on 1.47.0:** BSIPA, SongCore, ScoreSaber 3.5.7 (from its GitHub releases), SiraUtil, SiraLocalizer, BSML, BS Utils, Counters+, HitScoreVisualizer, CustomSabersLite, PracticePlugin, IntroSkip, BeatSaverUpdater, BeatSaviorUI, HitsoundTweaks, Particle Overdrive, LeaderboardCore, SongRankedBadge, WhyIsThereNoLeaderboard, KeepMyOverridesPls, CameraUtils, AssetBundleLoadingTools and shared libraries.
- **Need compiling** (`modpack` branches of the BeatSaber-Latest-Modpack organisation): BeatLeader, BetterSongList, BetterSort, BetterSongList-PlayCount, BetterSongSearch, PlaylistManager, BeatSaverDownloader, BeatSaverVoting, MappingExtensions, JDFixer, BetterPause, SongChartVisualizer, Tweaks55, AccSaber. Approved by the owner on 2026-12-25; ask again before installing the results. A self-built BeatLeader may not be allowed to submit scores.
- **Uncertain:** CustomJSONData (official 1.46.0 build), Heck, Chroma, NoodleExtensions, Vivify (official builds stop at 1.44.1).
- **No 1.47 version found:** SongPlayHistory, TimeSyncStutterFix, AutoPauseStealth.

## Pitfalls

- `IPA.exe -n` first restores the newest backup in `IPA\Backups`, even one from an older game version. On 2026-12-25 that put an old `UnityEngine.CoreModule.dll` into 1.47.0 and the game crashed in `mono-2.0-bdwgc.dll` before any mod loaded. After a game update, move old backups away first, or pass `--no-revert`. If it happens anyway, restore the file through "Verify integrity of game files" in Steam.
- Sign of mismatched game files: `Player.log` starts with many "Unable to find type [UnityEngine.CoreModule.dll]" lines.
- BSIPA compares `BeatSaberVersion.txt` with the game version. If they differ, it moves all of `Plugins` to `Old <version> Plugins` on launch. The 1.47.0 folder had a stale file, which was corrected.
- BSIPA refuses to load mods if the game folder contains `.url` files or unexpected `.ini` files.
- URP never calls `OnRenderImage` and ignores `depthTextureMode`. An exception in a render callback aborts the whole frame, headset included.
- The game writes VR Resolution and Anti Aliasing to the shared URP asset, so they affect every camera. `DesktopRenderScale` undoes that for ours.

## First test of Camera2

Logs are in `Logs\_latest.log` in the game folder.

1. Desktop shows the smoothed first person view. The headset looks normal in both eyes.
2. VR Resolution 0.7, then 1.5: the headset changes, the desktop does not. With in-game anti aliasing off, desktop edges stay smooth.
3. A song with walls: no flicker in the headset at the first wall. Walls are transparent on the desktop only.
4. Bloom looks alike on desktop and headset.
5. A positionable camera: preview visible from both sides, and hover, grab and resize work.
6. Transparency threshold around 30 with forced depth texture, layered over a second camera: dark objects stay solid. This is the least certain code.
7. An FPS limit of 30, switching cameras and scenes: no stale or black image.
8. Resizing and minimising the window, changing AA and render scale repeatedly: no black views, no growing video memory.
9. Deleting a camera's json and pressing Ctrl+Shift+F1 removes the camera without an error.
10. FPFC mode, and starting the headset after the game.

## Next steps

1. First launch, then read the log and run the tests above. If the game does not start properly, try again without `Plugins\Camera2.dll`.
2. Review the source builds of the missing mods and ask before installing them.
3. Create the GitHub fork (needs `gh auth login`), then consider contacting Kinsi, who is rewriting Camera2 without URP support so far.

Paths and access details for the owner's computers are in `LOCAL.md` in the repository root, which git ignores.
