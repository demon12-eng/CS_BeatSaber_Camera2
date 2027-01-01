# Handoff

Start here when continuing this project in a new session or on another computer.

## Goal

A fork of [Camera2](https://github.com/kinsi55/CS_BeatSaber_Camera2) that behaves like the original, runs on Beat Saber 1.47, and is cheap to update for later game versions. The owner also wants as many of their 1.40.8 mods as possible on 1.47. Camera2, SongCore, ScoreSaber and JDFixer are required. Chroma, NoodleExtensions, CustomSabersLite and BeatLeader are wanted. Song filters and playlists are optional. The main aim is that a game update only needs small adjustments, not a rewrite.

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
- Source builds of the missing mods exist in `dist\source-mods` (git-ignored, with `REPORT.md`). Installed from there on 2026-12-25, not launched yet: CustomJSONData, Heck, Chroma, NoodleExtensions, JDFixer, BetterSongList, PlaylistManager, BeatLeader (with Reactive 2.0.0 and Yoga), Tweaks55 (no debris or particles, settings from 1.40.8). The others are not installed.
- BSIPA, the official mods and our Camera2 are installed in the 1.47.0 game folder. First working session on 2026-12-25: menu and songs run, ScoreSaber uploaded scores, all 16 of our hooks loaded, 2 cameras were created and our mod logged no errors. The owner confirmed that the camera works and uses their existing settings, which were already in the 1.47.0 folder. The detailed tests below have not been done.
- Published on 2026-12-25 as a public fork: https://github.com/demon12-eng/CS_BeatSaber_Camera2 (`main`, remote `origin`). Push only `main`: old local `worktree-agent-*` branches contain a private address. Commit with the no-reply address that is set in this clone (`git config user.email`), never with a private one.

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
- `.github/workflows/build.yml` runs the build and the check on GitHub. It passed for both versions on 2026-12-25 and keeps the built mod as an artifact.

## Where game updates are handled

- `Compat/GamePatches.cs` lists every Harmony patch. **A new patch class must be added there, or it is not applied.** Each patch is applied on its own, so a game update only costs the feature whose hook broke.
- `Compat/GameInternals.cs` holds the private game fields we read. If a field is renamed, add the new name next to the old one.
- `Compat/Mods.cs` is the only way to reach other mods. SongCore, ScoreSaber and SiraUtil are optional and must not be referenced directly.
- `Compat/CameraStartup.cs` creates the cameras, with a fallback if the startup hook does not fire.
- On startup the log lists game, Unity and mod versions, and which hooks are OK, failed or skipped. Start there when something is broken.
- `HarmonyPatches/GlobalFPSCap` could not be tested outside the game, so check the frame rate in the menu and in a song.

## Mods from the 1.40.8 setup

- **Installed on 1.47.0:** BSIPA, SongCore, ScoreSaber 3.5.7 (from its GitHub releases), SiraUtil, SiraLocalizer, BSML, BS Utils, Counters+, HitScoreVisualizer, CustomSabersLite, PracticePlugin, IntroSkip, BeatSaverUpdater, BeatSaviorUI, HitsoundTweaks, Particle Overdrive, LeaderboardCore, SongRankedBadge, WhyIsThereNoLeaderboard, KeepMyOverridesPls, CameraUtils, AssetBundleLoadingTools and shared libraries.
- **Built from source** (`modpack` branches of the BeatSaber-Latest-Modpack organisation): BeatLeader, BetterSongList, BetterSort, BetterSongList-PlayCount, BetterSongSearch, PlaylistManager, BeatSaverDownloader, BeatSaverVoting, MappingExtensions, JDFixer, BetterPause, SongChartVisualizer, Tweaks55, AccSaber. Also built: Reactive 2.0.0 (needed by BeatLeader, use it instead of the BeatMods version), Heck, Chroma, NoodleExtensions, SongPlayHistory (our port), AutoPauseStealth (our build), TimeSyncStutterFix (optional). CustomJSONData is the official 1.46.0 build. BeatLeader also needs Yoga 3.2.1 from BeatMods, and whether its server accepts scores from this build is unknown. AccSaber exists in two variants, install at most one; the difference is explained in the report.
- **Vivify (experimental, since 2027-01-01):** built from StevenTheDemon/Vivify e808fab0, which has a new rendering part for URP, plus `patches/Vivify.patch`. Our changes: the desktop cameras of Camera2 do not use the texture arrays of the headset, their extra cameras do not draw to the headset, textures are freed after a song (idea from kinsi55/Vivify), and the mirror hook is off because the game no longer has that code. Vortex85190/Vivify-bs147 is a smaller port without its own render passes. Maps come with files for Unity 2021, which are used after a warning. Not run in the game yet.
- BetterSongSearch and Vivify are only in the separate SaberDock copy of 1.47.0, not in Steam.

## Version 0.7.1, tested and released on 2026-12-28

The Steam folder keeps 0.7.0, which works. 0.7.1 is only in the separate SaberDock instance, see `TODO.md`. 0.7.1 only makes the camera cheaper:

- The finished image goes straight to its own texture (`Cam2.displayTexture`) instead of being copied back into the one the camera renders to. That saves one full-screen copy per camera and frame, and resolving the AA a second time.
- `GameObject.Find` goes through the entire scene. It ran twice per frame and camera for a whole song on modded maps without a player track, and once per frame for an attached camera without its target. Now at most 10 times a second (`Utils/SceneSearch.cs`).

Check: the picture looks the same as before, also with AA, transparent walls, a custom shader, the outline while a camera is selected in the settings, and the preview of a positionable camera. On Noodle maps that move the player, the camera still moves along. How much time it saves was not measured.

## Pitfalls

- **Check the libraries too, not only the mods.** BeatMods lists BeatSaberPlaylistsLib 1.7.2 for 1.47.0, but it is broken there: opening the custom songs froze the menu (`MissingMethodException: BeatmapLevelPack..ctor`). Fixed with 1.7.3+modpack.1, built from the `modpack` branch of BeatSaber-Latest-Modpack/BeatSaberPlaylistsLib. Run CompatCheck on every DLL in `Libs` and `Plugins` before a launch.
- **CompatCheck does not see native DLLs.** BeatMods also has an older `yoga.dll` under the same version 3.2.1. It lacks 21 functions that Reactive 2.0.0 needs, which broke the BeatLeader settings (`EntryPointNotFoundException`). Use the `yoga.dll` from the official BeatLeader 0.10.666 zip.
- `IPA.exe -n` first restores the newest backup in `IPA\Backups`, even one from an older game version. On 2026-12-25 that put an old `UnityEngine.CoreModule.dll` into 1.47.0 and the game crashed in `mono-2.0-bdwgc.dll` before any mod loaded. After a game update, move old backups away first, or pass `--no-revert`. If it happens anyway, restore the file through "Verify integrity of game files" in Steam.
- Sign of mismatched game files: `Player.log` starts with many "Unable to find type [UnityEngine.CoreModule.dll]" lines.
- BSIPA compares `BeatSaberVersion.txt` with the game version. If they differ, it moves all of `Plugins` to `Old <version> Plugins` on launch. The 1.47.0 folder had a stale file, which was corrected.
- BSIPA refuses to load mods if the game folder contains `.url` files or unexpected `.ini` files.
- URP never calls `OnRenderImage` and ignores `depthTextureMode`. An exception in a render callback aborts the whole frame, headset included.
- The game writes VR Resolution and Anti Aliasing to the shared URP asset, so they affect every camera. `DesktopRenderScale` undoes that for ours.
- `CompatCheck` confuses nested classes with the same name in different namespaces, such as the `ObstacleConverter` classes. This gave three false alarms for CustomJSONData. Our own mod is not affected.
- Known harmless log messages on 1.47.0: LeaderboardCore cannot patch `PanelView_SetIsLoaded`, because ScoreSaber 3.5.7 changed that part. Counters+ warns about a missing Heck, which is optional.
- CustomSabersLite (through SabersCore) only reads `.saber2` files since 1.44.2, because the shaders in `.saber` files do not support the new rendering. Our SabersCore 1.1.2+own.1 (`patches\SabersCore.patch`) turns `.saber` back on and swaps the shaders for those in `UserData\AssetBundleLoadingTools\ShaderBundles`, which AssetBundleLoadingTools downloaded on older versions. Those files are needed, so keep them. It logs a draw test per shader. Installed on 2026-12-25; the owner confirmed that the Mechanica and Ninja sabers work.
- Files in `IPA\Pending` are installed at the next start, so updates can be queued while the game runs.
- ParticleOverdrive logs `Do not create your own module instances` in every song when Tweaks55 turns off cut particles. Harmless.
- Chroma maps lack parts of their environment while `Disable Environment Enhancements` is on in the Chroma settings. The owner had it on in 1.40.8.
- Chroma 2.9.23 has three faults in its light registration for 1.46 and later (`LightWithIdRegisterer.cs`): lights with a group and element id were never linked to their group, `hasColor` was never set so lights that register late stay dark, and the index of added lights was off by one. Fixed in `patches\Heck.patch`. It only matters when a map activates Chroma's colorizer or environment module.
- Colors reported missing on beatsaver map 4a8ff (EDM stage, v4 lightshow, no Chroma or Noodle): cause still unknown. Same in 1.40.8 and 1.47: light ids, light groups and the color set of the stage, and the rules that pick the colors. Chroma's light code does not load for this map, according to its source. SongCore's custom colors were on when the owner played it and have been off since 20:01 on 2026-12-25. Next: compare a picture of the same moment in both versions.
- Wrong blue and red glow on maps that suggest graphics settings (seen on beatsaver map 2f522, Lagtrain, with bloom off in the game settings): Heck 1.8.4 only stores the suggested settings on 1.40.8 and later, and the game applies them while the gameplay scenes load. If bloom is switched on after the lights woke up, their glow sprites stay visible in the color of the prefab for the whole song (`TubeBloomPrePassLight`). Our build applies the settings right when Play is pressed (`SettingsSetterViewController.ApplyMainSettings`). Installed on 2026-12-25 and confirmed by the owner. The old DLL is in `BeatSaber-1.47-backup\before-heck-bloom-fix`.
- JDFixer, Chroma and Heck settings and all playlists were copied from the 1.40.8 instance. 1.47.0 has about 780 fewer custom songs, so some playlist entries may be missing.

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

## Our own mod manager

Started on 2026-12-25, after the owner was happy with 1.47.

- Our own version of BS Manager, based on https://github.com/Zagrios/bs-manager (GPL-3.0, TypeScript). A rewrite in Rust or another language is fine if it is worth it.
- It should install only our own builds of the mods. Mods are rewritten or reused where their licence allows it, so that a game update does not depend on other people.
- It is in the sibling folder `..\bs-manager`, branch `main-own`, public at https://github.com/demon12-eng/bs-manager, working name SaberDock. It installs our own mod builds from `dist\source-mods` and `bin`, packed by its `pnpm run catalogue`. Start with its `docs\HANDOFF.md`.
- It kept the Electron and TypeScript code of the original. The reasons are in its `docs\OWN-PLAN.md`.
- Installed on the main PC on 2026-12-25 with a separate, full copy of the 1.47.0 game (41 GB, no links to Steam). It finds that copy. Starting the game from it is not tested yet.

## Next steps

Open work and the rules for testing are in [TODO.md](TODO.md).

1. Run the tests above in the SaberDock instance, not in the Steam folder.
2. The song menu freeze is fixed, and custom levels, Chroma and the camera work (confirmed by the owner on 2026-12-25). The old sabers Mechanica and Ninja work too. Chroma with the light fix is queued in `IPA\Pending` and not tested yet; the previous DLL is in `before-chroma-light-fix`. Chroma and NoodleExtensions were replaced with corrected builds before the first launch. The owner approved our own BeatLeader build, because the latest official one (0.10.666) is for 1.45. It is unknown whether the server accepts its scores. Replace it once an official 1.47 build exists; to remove it, delete `Plugins\BeatLeader.dll`.
3. Consider contacting Kinsi, who is rewriting Camera2 without URP support so far.

Paths and access details for the owner's computers are in `LOCAL.md` in the repository root, which git ignores.
