using Camera2.HarmonyPatches;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Camera2.Compat {
	/// <summary>
	/// Every Harmony patch of this mod. Each one is applied on its own, so when a game update breaks one, only that
	/// feature is lost. A new patch class has to be added to the list below or it will not be applied.
	/// </summary>
	static class GamePatches {
		internal class Entry {
			// Only the name, touching the type itself could already throw if the game doesnt have what it uses
			public readonly string name;
			public readonly string feature;

			// Not optional: Without it the mod is mostly useless
			public bool required;
			public string fallback;
			public string needsMod;
			public IGameMember[] needs = new IGameMember[0];

			public int patchedMethods;
			public string skipped;
			public Exception error;

			public bool isApplied => patchedMethods > 0;

			public Entry(string name, string feature) {
				this.name = name;
				this.feature = feature;
			}
		}

		internal static readonly Entry[] entries = {
			new Entry(nameof(InitOnMainAvailable), "Creating the cameras when the game is ready") {
				required = true, fallback = "they are created a moment after the menu loaded"
			},
			new Entry(nameof(HookAudioTimeSyncController), "Detecting the start of a song (Movement scripts, replays, song specific settings)") {
				required = true
			},
			new Entry(nameof(HookAudioTimeSyncController2), "Updating the camera screens when pausing / resuming"),
			new Entry(nameof(HookStandardLevel), "Detecting 360 / modded maps in solo"),
			new Entry(nameof(HookMissionLevel), "Detecting 360 / modded maps in the campaign"),
			new Entry(nameof(HookMultiplayerLevel), "Detecting 360 / modded maps in multiplayer"),
			new Entry(nameof(HookLevelRotation), "Following the rotation of 360 maps"),
			new Entry(nameof(HookRoomAdjust), "Applying the room offset to cameras") {
				needs = new IGameMember[] { GameInternals.roomSettingsManager }
			},
			new Entry(nameof(HookSettingsManager), "Rendering depth when the game does (Smoke, screen displacement)") {
				fallback = "can be forced with forceDepthTexture in the camera config"
			},
			new Entry(nameof(TransparentWalls), "Hiding / transparent walls per camera") {
				needs = new IGameMember[] { GameInternals.obstacleCore, GameInternals.obstacleFakeGlow, GameInternals.obstacleMaterialControllers }
			},
			new Entry(nameof(DisableSmoothCamera), "Keeping the Smooth camera of the game off") {
				fallback = "since 1.46 the game is also told to turn it off"
			},
			new Entry(nameof(GlobalFPSCap), "Keeping the FPS cap when the game applies its graphic settings") {
				fallback = "still applied when switching scenes"
			},
			new Entry(nameof(HookFPFCToggle), "Detecting the FPFC of SiraUtil") {
				needsMod = "SiraUtil", fallback = "the FPFC of the game itself is still detected"
			},
			new Entry(nameof(HookBasegameFPFC), "Detecting the FPFC of the game") {
				needs = new IGameMember[] { GameInternals.fpfcCamera }
			},
			new Entry(nameof(HookMultiplayer), "Multiplayer lobby scene"),
			new Entry(nameof(HookMultiplayerSpectatorController), "Multiplayer spectator scene")
		};

		public static bool IsApplied(string name) => entries.Any(x => x.name == name && x.isApplied);

		public static void Apply(Harmony harmony) {
			foreach(var entry in entries) {
				try {
					Apply(harmony, entry);
				} catch(Exception ex) {
					entry.error = ex;
				}
			}
		}

		static void Apply(Harmony harmony, Entry entry) {
			if(entry.needsMod != null && !Mods.IsInstalled(entry.needsMod)) {
				entry.skipped = $"{entry.needsMod} is not installed";
				return;
			}

			var problem = entry.needs.Select(x => x.problem).FirstOrDefault(x => x != null);

			if(problem != null)
				throw new MissingFieldException(problem);

			var processor = harmony.CreateClassProcessor(Assembly.GetExecutingAssembly().GetType($"{typeof(InitOnMainAvailable).Namespace}.{entry.name}", true));

			try {
				entry.patchedMethods = processor.Patch()?.Count ?? 0;
			} catch {
				/*
				 * Harmony remembers a patch even if it could not be applied, and from then on every other
				 * patch for the same method fails because of it - Including the ones of other mods.
				 */
				try {
					processor.Unpatch();
				} catch { }

				throw;
			}

			if(entry.patchedMethods == 0)
				throw new MissingMethodException("Nothing was patched");
		}
	}
}
