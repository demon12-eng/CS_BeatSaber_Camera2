using Camera2.Compat;
using HarmonyLib;
using System;
using System.Reflection;
using UnityEngine;

namespace Camera2.HarmonyPatches {
	[HarmonyPatch]
	static class HookRoomAdjust {
		public static Vector3 position { get; private set; }
		public static Quaternion rotation { get; private set; }
		public static Vector3 eulerAngles { get; private set; }

		// ResetRoom doesnt need one, everything it does ends up in SetRoomTransformOffset
		[HarmonyWrapSafe]
		[HarmonyPatch(typeof(VRCenterAdjust), nameof(VRCenterAdjust.OnEnable))]
		[HarmonyPatch(typeof(VRCenterAdjust), nameof(VRCenterAdjust.Start))]
		[HarmonyPatch(typeof(VRCenterAdjust), nameof(VRCenterAdjust.SetRoomTransformOffset))]
		static void Postfix(MonoBehaviour __instance, MethodBase __originalMethod) {
			// Not reading this from its transform because the FPFC of the game moves that one around
			var settingsManager = GameInternals.roomSettingsManager.Get(__instance);

			if(settingsManager != null) {
				GameInternals.GetRoomOffset(settingsManager, out var roomPosition, out var roomEulerAngles);
				position = roomPosition;
				eulerAngles = roomEulerAngles;
			} else {
				position = Vector3.zero;
				eulerAngles = Vector3.zero;
			}

			rotation = Quaternion.Euler(eulerAngles);

#if DEBUG
			Plugin.Log.Warn("HookRoomAdjust.Postfix! " + __originalMethod.Name);
			Console.WriteLine("pos {0}, rot {1}", position, rotation);
#endif
		}

		public static void ApplyCustom(Vector3 position, Quaternion rotation) {
			HookRoomAdjust.position = position;
			HookRoomAdjust.rotation = rotation;
			HookRoomAdjust.eulerAngles = rotation.eulerAngles;

#if DEBUG
			Plugin.Log.Warn("HookRoomAdjust.ApplyCustom!");
			Console.WriteLine("pos {0}, rot {1}", position, rotation);
#endif
		}
	}
}
