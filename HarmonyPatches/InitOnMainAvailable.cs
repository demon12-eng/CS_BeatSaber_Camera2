using Camera2.Compat;
using HarmonyLib;
using UnityEngine;

namespace Camera2.HarmonyPatches {
	[HarmonyPatch(typeof(SmoothCameraController), nameof(SmoothCameraController.Start))]
	static class InitOnMainAvailable {
		[HarmonyWrapSafe]
		static void Postfix(MonoBehaviour __instance) {
			// Before the init, as the game restores its own XR mirror mode when the Smooth camera turns off
			GameInternals.DisableSmoothCamera(__instance);

			CameraStartup.Run("SmoothCameraController started");
		}
	}
}
