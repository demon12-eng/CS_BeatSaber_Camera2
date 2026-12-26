# Research: BSIPA, the game engine and Camera2 upstream (2026-12-25)

Method: read from source, commits and official posts. Nothing here was run in the game.
"Inference" marks a conclusion of ours; "not found" means we looked and got nothing.

## Answers

1. **BSIPA: use 4.3.8 as is. Do not rewrite or fork it.** It works on 1.47.0, and staying on v4 is what keeps old mods loadable.
2. **BSIPA v5 will break every v4 mod.** It is active but unreleased. Plan for a small port of our mod, not a loader project.
3. **The PC game is still Mono in 1.47.** Mod DLLs load as before.
4. **The game did not change engine.** It was always Unity. It changed *renderer* (to URP) in 1.44.2 and moved to a newer Unity in 1.45.1. Beat Games never said this was for mods; for Camera2 it broke more, not less.
5. **A camera mod for 1.47 already exists:** CameraPlus 8.1.1. Several Camera2 forks also run on URP versions of the game.
6. **The Camera2 author is rewriting it right now** (last commit today), but that branch still uses the old renderer. Ask him before investing in a pull request.
7. **Next big risk: "Spring 2027"**, announced as the biggest update ever, with a new menu system.

## 1. BSIPA

### State of v4

- 4.3.8 was released 2026-12-04 ([release](https://github.com/nike4613/BeatSaber-IPA-Reloaded/releases/tag/4.3.8)); BeatMods lists it for 1.47.0 along with 87 other mods ([API](https://beatmods.com/api/mods?gameName=BeatSaber&gameVersion=1.47.0)).
- The maintainer (Meivyn) wrote on 2026-12-24 that "4.3.8 was meant to be the last v4 release" ([PR 121](https://github.com/nike4613/BeatSaber-IPA-Reloaded/pull/121)). Do not count on v4 fixes for 1.48 and later.

| Area | Finding (v4 `master`) | Risk |
|---|---|---|
| Unity 6 | The game has been on Unity 6 since August 2025; BSIPA kept working. | Low |
| Injection | Own Doorstop fork (`winhttp.dll`) hooks `mono_jit_init_version`. Mono only. | Low now, fatal without Mono |
| Startup hook | Rewrites `UnityEngine.CoreModule.dll` on disk (static constructor of `Camera`). v5 does this in memory. | Low |
| Game version | Searches `globalgamemanagers` for the first `x.y.z` string after a marker. Handles 1.48.0 or 1.50.0; a two-part "1.48" would not be recognised. | Low |
| Patching libraries | HarmonyX 2.16.1, MonoMod.RuntimeDetour 25.3.5, Mono.Cecil 0.11.6. v5 uses almost the same versions. | Low |
| Piracy check | See below. False positives are a recurring complaint ([112](https://github.com/nike4613/BeatSaber-IPA-Reloaded/issues/112), [111](https://github.com/nike4613/BeatSaber-IPA-Reloaded/issues/111)). | Medium for testing |

Things that can bite us while testing:

- **Piracy check** (`IPA.Injector/AntiPiracy.cs`): BSIPA stops and no mods load if the game folder, or anything under `Beat Saber_Data/Plugins`, contains a `.url` file, an `.ini` file outside a short whitelist (`desktop`, `ReShade`, `ReShadePreset`, `imgui`), or a file of 350 KB or more with "steam" in its name. The log says "Invalid installation". Never ship an `.ini` in those places.
- **Game updates:** when the version changes, BSIPA moves `Plugins` to `Old <version> Plugins`. Mods "disappearing" after an update is normal.

### The v5 branch

- Active: about 30 commits since July 2026 by one person, the latest on 2026-12-02 ([branch](https://github.com/nike4613/BeatSaber-IPA-Reloaded/commits/v5)). No v5 release or tag; its own manifest still says 4.3.7. No release date found.
- **It breaks v4 mods.** Commit [1f997ec6](https://github.com/nike4613/BeatSaber-IPA-Reloaded/commit/1f997ec6) renames the assembly `IPA.Loader` to `BSIPA.Loader` and the namespaces `IPA.*` to `BSIPA.*`. We found no forwarding assembly. BSML, SiraUtil and SongCore for 1.47.0 all reference `IPA.Loader`, so they need a rebuild too. A `"BSIPA": "^4.3.5"` dependency also excludes 5.x.
- Also removed: old `IPlugin`/`IEnhancedPlugin` interfaces, `ModPrefs`, the SemVer shim, the updater, `IPA.exe`, x86. Newtonsoft.Json is replaced by System.Text.Json, so a mod that uses Newtonsoft must get it elsewhere.
- Worth having: upstream Doorstop, nothing patched on disk, faster start.
- The branch is unreleased, so all of this may change. A compatibility shim could still appear.

### Verdict

| Option | Verdict | Why |
|---|---|---|
| Use as is | **Yes** | Works on 1.47.0, maintained, every other mod depends on it. |
| Contribute upstream | If we hit a real bug | One active maintainer who answers quickly. Target v5. |
| Fork or rewrite | **No** | Users can only have one loader. Ours would have to track every mod's expectations and gains nothing for the camera. |

For our code: keep `"BSIPA": "^4.3.5"`, and keep BSIPA calls (plugin entry, logger, config) in as few files as possible so the v5 rename stays a small change.

## 2. Mono or IL2CPP

Still Mono on PC in 1.47.0. Evidence:

- The reference package has the game's managed assemblies (`Main.dll`, `HMRendering.dll` and so on). An IL2CPP build ships none of these.
- BSIPA can only start through Mono, and BeatMods has 88 verified mods for 1.47.0, several uploaded in the last week.
- Confirmed on the owner's Steam install (1.47.0_38915, Unity 6000.3.19f1): `MonoBleedingEdge` is there and `GameAssembly.dll` is not. That folder also has no `.ini` or `.url` file that would trip the piracy check.

If it moved to IL2CPP, BSIPA and every C# mod would stop working, and mods would need a different loader and a rebuild or rewrite. We found no sign that this is planned for PC.

The more realistic long-term change is **CoreCLR**. Unity says 6.7 LTS is the last release built on Mono and that Mono is gone in Unity 7.0 ([Unity forum, June 2026](https://discussions.unity.com/t/coreclr-scripting-and-serialization-update-june-2026/1723299)). BSIPA's injection would need new work then. The game is on Unity 6.3 LTS, supported until December 2027 ([Unity](https://unity.com/releases/unity-6/support)), so nothing forces this soon (inference).

## 3. What Beat Games and Meta said

| Date | Version | Official statement |
|---|---|---|
| 2025-08-21 | 1.40.9 | Moved to Unity 6000.0.40f1 ([Steam feed](https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid=620980&count=60&maxlength=0&feeds=steam_community_announcements)). |
| 2026-05-07 | 1.43.100 beta | "As Unity is deprecating its legacy Built-in Render Pipeline, we are transitioning" to URP ([Steam](https://steamcommunity.com/ogg/620980/announcements/detail/692008708393141045)). |
| 2026-07-16 | **1.44.2** | URP goes live, to "better customize and extend the rendering process". A `1.44.1_legacy` build is offered ([Steam](https://steamcommunity.com/ogg/620980/announcements/detail/684133750874833264)). |
| 2026-09-14 | **1.45.1** | Unity 6000.3.19f1, "a supported engine version" and "a better foundation for future updates" ([Steam](https://steamcommunity.com/ogg/620980/announcements/detail/707782722857206763)). |
| 2026-09-24 | Spring 2027 | "Biggest update ever": Flux mode, new Campaign, new menu system, progression, hand tracking; Steam included ([Steam](https://steamcommunity.com/ogg/620980/announcements/detail/706658093186942005)). |

So the owner's memory mixes two true things: a big rendering change, and wording about "future updates". Unity does confirm the deprecation ([Unity](https://unity.com/topics/render-pipelines-strategy-for-2026)).

- **Mods:** none of the last 60 Steam announcements (back to March 2023) mentions mods. The [official FAQ](https://beatsaber.com/faq.html) only says that problems with mods installed are not supported. The [BSMG wiki](https://bsmg.wiki/pc-modding.html), a community source, says breakage is normal and Beat Games "aren't purposefully trying to break mods".
- **Not found:** any official promise of mod support, a stable mod API, or fewer breakages; anything official after 1.47.0 (2026-12-09) other than Spring 2027. The BSMG Discord, where modding news is posted, could not be read.
- **Inference:** the new menu system will probably break UI mods and our scene and menu hooks. Keep those hooks isolated.

## 4. Camera2 on URP versions

### Upstream (kinsi55)

- Last release is 0.6.119 for 1.42.0 (2026-01-03). BeatMods lists it up to 1.44.1, the last version before URP.
- Branch [`refactor`](https://github.com/kinsi55/CS_BeatSaber_Camera2/tree/refactor): 17 commits since 2026-12-22, the latest today. A real rewrite: simpler cameras, Follower type, new transparency, better LIV behaviour.
- **That branch does not support URP.** It still relies on `OnRenderImage`, has no URP code, says `gameVersion` 1.40.0 and lacks the 1.41.1/1.42 commit on `master`.
- No issue, pull request or statement about 1.44.2 or later was found, so there is no known plan.

**Would he accept a port?** Unknown; nobody has asked publicly. For: he merged version-update pull requests for 1.35, 1.37, 1.38, 1.40 and 1.41.1 ([134](https://github.com/kinsi55/CS_BeatSaber_Camera2/pull/134)). Against: on the Spout2 pull request he preferred his own version because of the ongoing refactor ([138](https://github.com/kinsi55/CS_BeatSaber_Camera2/pull/138)). A port based on `master` would conflict heavily with `refactor`. Best step: the owner asks him in an issue. The licence is MIT, so our fork is fine either way.

### Others

| Project | Game version | Notes |
|---|---|---|
| [CameraPlus](https://github.com/Snow1226/CameraPlus/releases) 8.1.1 | **1.47.0** | URP since 8.0.0 (2026-12-16); its author called that release insufficiently debugged. MIT. |
| [BeatSaber-Latest-Modpack](https://github.com/BeatSaber-Latest-Modpack/CS_BeatSaber_Camera2/tree/modpack) | 1.46.0 | Most complete Camera2 port we read. Best reference. |
| [rus364](https://github.com/rus364/CS_BeatSaber_Camera2/tree/compat/bs-1.47.0) | 1.47.0 | Marked experimental, VR output unverified. Post-processing still uses `OnRenderImage`, so it should not run (inference). |
| [StarsWhere](https://github.com/StarsWhere/CS_BeatSaber_Camera2/tree/compat/bs-1.45.2) | 1.45.2 | Compile fixes, hooks adapted. Same `OnRenderImage` problem. |
| [StevenTheDemon](https://github.com/StevenTheDemon/CS_BeatSaber_Camera2) | 1.47.0 | Close to the modpack port (same URP approach), set to 1.47.0. Second reference. Lacks some of its later fixes. |
| [UnskilledFreak](https://github.com/UnskilledFreak/Camera2) ("Camera2.5") | up to 1.44.1 | Many features, no URP version listed. |

BeatMods has no Camera2 for 1.45.3, 1.46.0 or 1.47.0. It does have CameraUtils 1.1.1 for 1.47.0, listed as a library; we did not examine it.

## 5. Changes from 1.42 to 1.47 that affect a camera mod

From the 1.46 and 1.47 ports, with the main class names checked in our `refs`. The automated API diff is the full list.

- **`OnRenderImage` is never called under URP** ([Unity docs](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/MonoBehaviour.OnRenderImage.html)). Use `RenderPipelineManager.endCameraRendering` or a render pass. This is the main job.
- `Camera.depthTextureMode` is not enough: set `requiresDepthTexture` on the camera's `UniversalAdditionalCameraData`.
- Cloned cameras need `renderType = Base`, `allowXRRendering = false` and an empty camera stack.
- The game's renderer filters by layer. Objects moved to Camera2's own layers vanish unless those layers are added to the renderer's masks.
- With a headset active, an overlay canvas can land in one eye. The 1.46 port draws the desktop view with its own camera.
- Bloom moved to renderer features (`MainEffectRendererFeature`, `BloomPrePassRendererFeature`), so the old `NoBloomFix` patch is obsolete.
- `StandardLevelScenesTransitionSetupDataSO` and its Mission and Multiplayer versions lost the `SO` suffix.
- `beatmapKey.beatmapCharacteristic.containsRotationEvents` became `beatmapKey.characteristic` (an enum) with `ContainsRotationEvents()`.
- `FirstPersonFlyingController._camera` is now a `Camera`, not a `Transform`.
- SiraUtil: FPFC is now toggled by `CameraController.Activate/Deactivate`, not `SimpleCameraController`. Remove that component from cloned cameras before `TrackedPoseDriver`.
- The list of game assemblies barely changes from 1.45.3 to 1.46.0 and not at all to 1.47.0. Most of the breakage above comes from URP in 1.44.2 (inference; the real 1.44.0 and 1.47.0 assemblies are in the git-ignored `game/` folder for comparison).
