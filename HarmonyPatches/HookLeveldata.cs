using Camera2.Utils;
using HarmonyLib;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Camera2.HarmonyPatches {
	// No game types as fields in here, this is used all over the place and has to work even if the hooks below do not
	static class HookLeveldata {
		public static bool is360Level = false;
		public static bool isModdedMap = false;
		public static bool isWallMap = false;

		internal static void LevelStarting(BeatmapKey beatmapKey) {
#if DEBUG
			Plugin.Log.Info("Got level data!");
#endif
			isModdedMap = ModMapUtil.IsModdedMap(beatmapKey);
			is360Level = beatmapKey.characteristic.ContainsRotationEvents();
			isWallMap = ModMapUtil.IsProbablyWallmap(beatmapKey);
		}

		internal static void Reset() {
			is360Level = isModdedMap = isWallMap = false;
		}
	}

	[HarmonyPatch]
	static class HookStandardLevel {
		static IEnumerable<MethodBase> TargetMethods() => AccessTools.GetDeclaredMethods(typeof(StandardLevelScenesTransitionSetupData))
			.Where(x => x.Name == nameof(StandardLevelScenesTransitionSetupData.Init));

		[HarmonyWrapSafe]
		static void Postfix(BeatmapKey beatmapKey) => HookLeveldata.LevelStarting(beatmapKey);
	}

	[HarmonyPatch]
	static class HookMissionLevel {
		static IEnumerable<MethodBase> TargetMethods() => AccessTools.GetDeclaredMethods(typeof(MissionLevelScenesTransitionSetupData))
			.Where(x => x.Name == nameof(MissionLevelScenesTransitionSetupData.Init));

		[HarmonyWrapSafe]
		static void Postfix(BeatmapKey beatmapKey) => HookLeveldata.LevelStarting(beatmapKey);
	}

	[HarmonyPatch]
	static class HookMultiplayerLevel {
		static IEnumerable<MethodBase> TargetMethods() => AccessTools.GetDeclaredMethods(typeof(MultiplayerLevelScenesTransitionSetupData))
			.Where(x => x.Name == nameof(MultiplayerLevelScenesTransitionSetupData.Init));

		[HarmonyWrapSafe]
		static void Postfix(BeatmapKey beatmapKey) => HookLeveldata.LevelStarting(beatmapKey);
	}
}
