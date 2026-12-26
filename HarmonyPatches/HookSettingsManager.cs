using HarmonyLib;
using UnityEngine;

namespace Camera2.HarmonyPatches {
	[HarmonyPatch(typeof(DepthTextureController), nameof(DepthTextureController.Init))]
	static class HookSettingsManager {
		public static bool useDepthTexture { get; private set; }

		[HarmonyWrapSafe]
		static void Postfix(MonoBehaviour __instance) {
			// The game just decided if its camera needs a depth texture (Depends on the smoke and screen displacement settings)
			useDepthTexture = __instance.GetComponent<Camera>().depthTextureMode != DepthTextureMode.None;
		}
	}
}
