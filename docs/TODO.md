# To do

Agreed with the owner on 2026-12-25. Finished items move to `HANDOFF.md`.

## Rules for testing

- **The Steam folder stays as it is.** It has Camera2 0.7.0 and the current mods, works, and is what the owner plays on 1.47.0. Do not install or test anything there.
- **All tests happen in the separate 1.47.0 instance of SaberDock** (paths in `LOCAL.md`). It is a full copy that shares no files with Steam, so a game update from Steam cannot break its mods.
- The 1.40.8 instance of BS Manager is not touched either.
- Scores, settings and statistics of the game itself are in the Windows user folder, so all versions share them. BS Manager works the same way.

## 1. Separate instance, still open

First test on 2026-12-28: started from SaberDock, more than two hours, 48 levels started, and the owner says it works. No error or warning from Camera2, 16 of 16 hooks OK. ScoreSaber reported 43 uploads. Still open:

- The owner played Chroma maps with 0.7.1, but no Noodle map yet. The limit on scene searches in 0.7.1 matters most there.
- BeatLeader started 47 uploads, but its log does not say whether the server accepted them. Look at the owner's profile.
- Install or remove a harmless mod in SaberDock, start the game again, and check that the Steam folder did not change.

## 2. Stutter with many custom songs and in long maps

Reported by the owner. Leave everything as it is if no clear cause is found.

Known so far, from the logs of 2026-12-25 and the code of 1.47.0. Nothing has been measured yet:

- 3,115 custom songs. SongCore loads them in 2.3 seconds from its cache, and a level takes 1 to 2.5 seconds to load. The computer is fast, but the game is on a SATA SSD.
- The game has a component that switches the garbage collector off while it is enabled (`DisableGCWhileEnabled` in `HMLib.dll`), presumably during songs. Then memory of mods that allocate in every frame only grows until the song ends. That would fit "long maps", but is not proven.
- `boot.config` has no `gc-max-time-slice`, so incremental garbage collection is probably off. If something collects during a song, the whole heap is done in one go, and that takes longer the more songs are loaded. 1.40.8 has no such line either. Do not just add it: first find out whether anything collects during a song.
- Heck (`ReLoader`) and PracticePlugin also use the garbage collector settings. Check whether one of them switches it on in the middle of a song.

Next steps:

1. A small diagnostic mod for the separate instance. For every frame that takes much longer than the others, log the time in the song, the collections so far, the size of the heap and the number of objects on screen.
2. Play one long map and one short map, each with all songs and with only a few. Then compare with most mods off.
3. Only then change something, one thing at a time, and measure again.

Questions for the owner: which maps stutter, is it in the headset or only on the monitor, and does 1.40.8 do it too?

## 3. Camera2 releases

- 0.7.0 (commit `d08f9fb`) and 0.7.1 (commit `5186954`) are released for 1.47.0. Both DLLs were built again without folder paths. Their code is otherwise the same as the tested files (compared with ilspycmd).
- Before a release, search the DLL for the user name. `PathMap` in `Camera2.csproj` keeps paths out. Builds of the other mods in `dist\source-mods` may still contain them.
- Try it once with only BSIPA and BSML, in another copy of the game.

## 4. SaberDock

- On the owner's PC, Steam is set to always run as administrator, so the game must be started with admin rights too (same in BS Manager). SaberDock's own prompt for that failed on 2026-12-28: `ElevatedHelperPidError`, "elevation exited before reporting the helper PID (code 0)", from `steam-launcher.service.ts`. SaberDock itself is now set to run as administrator, which works. Low priority, but others with this Steam setting would hit it: find the cause before SaberDock is released.
- It also lists the Steam folder and could install mods there. Consider a lock for that entry, so it cannot be changed by accident.
- Songs downloaded in one copy do not show up in the other. Sharing the song folder would solve that, but the two would no longer be separate.

More: see `docs/HANDOFF.md` in the `bs-manager` repository.
