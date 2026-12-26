using System;
using UnityEngine;

namespace Camera2.Compat {
	/// <summary>
	/// Non-public things of the game that the patches need. If a game update renames one of them, add the new name here.
	/// Fields in here should not be of a type of the game: If that type goes away nothing in this class would work anymore.
	/// </summary>
	static class GameInternals {
		public static readonly GameField<Transform> obstacleCore = new GameField<Transform>("StretchableObstacle", "_obstacleCore");
		public static readonly GameField<Behaviour> obstacleFakeGlow = new GameField<Behaviour>("StretchableObstacle", "_obstacleFakeGlow");
		public static readonly GameField<Component[]> obstacleMaterialControllers = new GameField<Component[]>("StretchableObstacle", "_materialPropertyBlockControllers");

		public static readonly GameField<Camera> fpfcCamera = new GameField<Camera>("FirstPersonFlyingController", "_camera");

		public static readonly GameField<object> roomSettingsManager = new GameField<object>("VRCenterAdjust", "_settingsManager");

		public static void GetRoomOffset(object settingsManager, out Vector3 position, out Vector3 eulerAngles) {
			var settings = (SettingsManager)settingsManager;

			position = settings.settings.room.center;
			eulerAngles = new Vector3(0, settings.settings.room.rotation, 0);
		}

		/// <summary>
		/// Same as Camera.main, but falls back to whatever is tagged as such, null if there is none
		/// </summary>
		public static Camera FindMainCamera() {
			var camera = Camera.main;

			if(camera != null)
				return camera;

			var tagged = GameObject.FindGameObjectWithTag("MainCamera");

			return tagged == null ? null : tagged.GetComponent<Camera>();
		}

		/// <summary>
		/// Tells the game that an external camera replaces its Smooth camera. Exists since 1.46, before that
		/// (And until this is called) the DisableSmoothCamera patch keeps it off
		/// </summary>
		public static void DisableSmoothCamera(object smoothCameraController) {
			try {
				smoothCameraController.GetType().GetMethod("SetOverrideWithExternalCamera", new[] { typeof(bool) })?
					.Invoke(smoothCameraController, new object[] { true });
			} catch(Exception ex) {
				Plugin.Log.Warn($"Could not switch off the Smooth camera of the game: {ex.GetBaseException().Message}");
			}
		}
	}
}
