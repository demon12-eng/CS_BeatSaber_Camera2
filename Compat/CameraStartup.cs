using Camera2.HarmonyPatches;
using Camera2.Managers;
using System;
using System.Collections;
using UnityEngine;

namespace Camera2.Compat {
	/// <summary>
	/// Creates our cameras as soon as the game has a main camera that we can clone
	/// </summary>
	static class CameraStartup {
		static bool isDone = false;
		static bool isWaiting = false;

		public static void Run(string trigger) {
			if(isDone) {
				foreach(var cam in CamManager.cams.Values)
					cam.UpdateDepthTextureActive();
				return;
			}

			var mainCamera = GameInternals.FindMainCamera();

			if(mainCamera == null) {
				Plugin.Log.Warn($"Cannot initialize yet, there is no main camera ({trigger})");
				return;
			}

			// Set first on purpose, half initialized cameras are not something that could be retried
			isDone = true;

			if(CamManager.baseCullingMask == 0)
				CamManager.baseCullingMask = mainCamera.cullingMask;

			Plugin.Log.Notice($"Game is ready, Initializing... ({trigger}, {CompatReport.DescribeRendering()}, main camera '{mainCamera.name}' with culling mask 0x{mainCamera.cullingMask:X8})");

			try {
				CamManager.Init();
				Plugin.Log.Info($"{CamManager.cams.Count} camera(s) loaded");
			} catch(Exception ex) {
				Plugin.Log.Critical("Failed to initialize, there will be no or only broken cameras:");
				Plugin.Log.Critical(ex);
			}
		}

		/// <summary>
		/// To be called when the menu loads, makes sure that we get cameras even if the hook which usually does this
		/// could not be applied or is not called anymore
		/// </summary>
		public static void RunIfHookDoesnt() {
			if(isDone || isWaiting)
				return;

			isWaiting = true;
			SharedCoroutineStarter.instance.StartCoroutine(WaitForHook());
		}

		static IEnumerator WaitForHook() {
			var giveUpAt = Time.realtimeSinceStartup + (GamePatches.IsApplied(nameof(InitOnMainAvailable)) ? 10f : 1f);

			while(!isDone && (Time.realtimeSinceStartup < giveUpAt || GameInternals.FindMainCamera() == null))
				yield return new WaitForSecondsRealtime(0.5f);

			isWaiting = false;

			if(isDone)
				yield break;

			Plugin.Log.Warn("The game did not trigger the startup hook, using the fallback");
			Run("fallback");
		}
	}
}
