using Camera2.Compat;
using Camera2.Managers;
using HarmonyLib;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Camera2.HarmonyPatches {
	// Only applied when SiraUtil is installed (See GamePatches)
	[HarmonyPatch]
	static class HookFPFCToggle {
		public static Transform fpfcTransform { get; private set; } = null;
		public static bool isInFPFC => toggledIntoFPFC && fpfcTransform && fpfcTransform.gameObject && fpfcTransform.gameObject.activeInHierarchy;
		static bool toggledIntoFPFC = false;

		public static bool foundSiraToggle => GamePatches.IsApplied(nameof(HookFPFCToggle));

		// SiraUtil moves the camera locally, below the room offset
		public static readonly bool isSiraSettingLocalPostionYes = Mods.IsInstalled("SiraUtil");

		public static void SetFPFCActive(Transform transform, bool isActive = true) {
			fpfcTransform = transform;
			toggledIntoFPFC = isActive;

			ScenesManager.ActiveSceneChanged();
		}

		[HarmonyWrapSafe]
		static void Postfix(MonoBehaviour __instance, MethodBase __originalMethod) {
			var allowInput = __originalMethod.Name == "Activate";

			if(__instance.transform == fpfcTransform && allowInput == toggledIntoFPFC)
				return;

			// Every scene has its own controller, and the one of the scene being left turns off after the new one turned on
			if(!allowInput && toggledIntoFPFC && fpfcTransform && __instance.transform != fpfcTransform)
				return;

#if DEBUG
			Plugin.Log.Info(string.Format("HookSiraFPFCToggle: CameraController.{0}", __originalMethod.Name));
#endif
			SetFPFCActive(__instance.transform, allowInput);
		}

		static IEnumerable<MethodBase> TargetMethods() {
			// SiraUtil toggles FPFC through its CameraController since the URP update
			var x = Mods.GetType("SiraUtil", "SiraUtil.Tools.FPFC.CameraController");

			var activate = x?.GetMethod("Activate", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
			var deactivate = x?.GetMethod("Deactivate", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);

			// Only one of them would leave us stuck in / out of FPFC
			if(activate == null || deactivate == null)
				yield break;

			yield return activate;
			yield return deactivate;
		}
	}

	[HarmonyPatch(typeof(FirstPersonFlyingController), nameof(FirstPersonFlyingController.OnEnable))]
	static class HookBasegameFPFC {
		[HarmonyWrapSafe]
		static void Postfix(MonoBehaviour __instance) {
			if(HookFPFCToggle.foundSiraToggle)
				return;

			var camera = GameInternals.fpfcCamera.Get(__instance);

			if(camera != null)
				HookFPFCToggle.SetFPFCActive(camera.transform);
		}
	}

//	[HarmonyPatch]
//	static class HookFPFCToggle {
//		public static FirstPersonFlyingController instance { get; private set; }
//		public static Transform fpfcTransform { get; private set; }
//		public static bool isInFPFC => instance != null;

//		public const bool foundSiraToggle = true;
//		public static void SetFPFCActive(Transform t, bool x) { }

//		static void Postfix(FirstPersonFlyingController __instance, Camera ____camera) {
//#if DEBUG
//			Plugin.Log.Info("FPFC was activated, disabling its camera");
//#endif
//			instance = __instance;
//			fpfcTransform = ____camera.transform;

//			/*
//			 * If I straight up disable the Camera, and theres only the FPFC camera, Camera.main
//			 * becomes null (Since Cam2 cameras are also disabled) and this will cause all sorts
//			 * of funny issues with some other plugins, so I'll just make it so the cam has to
//			 * pretty much render nothing
//			 */
//			if(CamManager.baseCullingMask == 0)
//				CamManager.baseCullingMask = ____camera.cullingMask;

//			____camera.cullingMask = 0;

//			ScenesManager.ActiveSceneChanged();
//		}

//		[HarmonyTargetMethods]
//		static IEnumerable<MethodBase> TargetMethods() {
//			yield return AccessTools.Method(typeof(FirstPersonFlyingController), "Start");
//			yield return AccessTools.Method(typeof(FirstPersonFlyingController), "OnEnable");
//		}

//		[HarmonyPatch(typeof(FirstPersonFlyingController), "OnDisable")]
//		class HookFPFCOff {
//			static void Postfix(FirstPersonFlyingController __instance, Camera ____camera) {
//#if DEBUG
//				Plugin.Log.Info("FirstPersonFlyingController.OnDisable()");
//#endif
//				instance = null;
//				// Not null-ing this as its probably still a valid handle and can be useful in places
//				//cameraInstance = null;

//				ScenesManager.ActiveSceneChanged();
//			}
//		}
//	}
}