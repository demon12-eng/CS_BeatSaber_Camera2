using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Camera2.Behaviours {
	/*
	 * The game applies its VR Resolution and Anti Aliasing settings to the URP asset, and URP then uses these for every
	 * camera, not just the HMD: With a VR Resolution of 1.5 our cameras would render 1.5 times their configured size in
	 * each direction, with 0.8 the desktop would get blurry, and with ingame Anti Aliasing off ours would do nothing.
	 *
	 * Changing the values on the asset while our cameras render is not an option, URP passes the scale on to the HMD for
	 * every camera it renders. So instead this corrects what URP came up with for our cameras, after that has happened
	 */
	static class DesktopRenderScale {
		static readonly HashSet<Camera> cameras = new HashSet<Camera>();

		static FieldInfo imageScalingMode;
		static object imageScalingModeNone;
		static bool isPatched = false;

		public static void Register(Camera camera) => cameras.Add(camera);
		public static void Unregister(Camera camera) => cameras.Remove(camera);

		public static void Init() {
			if(isPatched)
				return;

			isPatched = true;

			// This is URP internal, so if it changes we rather have cameras which follow the VR Resolution than none at all
			MethodInfo target = null;

			try {
				imageScalingMode = AccessTools.Field(typeof(UniversalCameraData), "imageScalingMode");
				imageScalingModeNone = Enum.Parse(imageScalingMode.FieldType, "None");

				target = AccessTools.Method(typeof(UniversalRenderPipeline), "CreateCameraData");

				Plugin.harmony.Patch(
					target,
					postfix: new HarmonyMethod(typeof(DesktopRenderScale), nameof(Postfix))
				);
			} catch(Exception ex) {
				Plugin.Log.Warn("Could not make cameras independent from the ingame VR Resolution / Anti Aliasing:");
				Plugin.Log.Warn(ex);

				// Harmony keeps a failed patch registered, which would make later patches of the same method fail too
				if(target != null) try {
					Plugin.harmony.Unpatch(target, HarmonyPatchType.Postfix, Plugin.harmony.Id);
				} catch { }
			}
		}

		static void Postfix(UniversalCameraData __result, Camera camera) {
			if(!cameras.Contains(camera))
				return;

			try {
				Apply(__result, camera);
			} catch(Exception ex) {
				// We are in the middle of the games rendering here, nothing may ever get out
				cameras.Clear();
				Plugin.Log.Error(ex);
			}
		}

		static void Apply(UniversalCameraData cameraData, Camera camera) {
			cameraData.renderScale = 1f;
			cameraData.scaledWidth = Math.Max(1, camera.pixelWidth);
			cameraData.scaledHeight = Math.Max(1, camera.pixelHeight);
			imageScalingMode.SetValue(cameraData, imageScalingModeNone);

			var desc = cameraData.cameraTargetDescriptor;
			desc.width = cameraData.scaledWidth;
			desc.height = cameraData.scaledHeight;

			var target = camera.targetTexture;
			if(target != null && camera.allowMSAA) {
				desc.msaaSamples = target.antiAliasing;
				desc.msaaSamples = SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc);
			}

			cameraData.cameraTargetDescriptor = desc;
		}
	}
}
