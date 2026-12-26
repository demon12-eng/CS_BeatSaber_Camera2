using Camera2.Managers;
using HarmonyLib;
using UnityEngine;

namespace Camera2.HarmonyPatches {
	[HarmonyPatch]
	static class HookMultiplayer {
		// Not typed, or this class cannot be loaded if the game doesnt have that one
		private static MonoBehaviour _instance;
		public static MultiplayerModeSelectionFlowCoordinator instance => _instance is MultiplayerModeSelectionFlowCoordinator x && x._lobbyGameStateController != null ? x : null;

		// The game internals are only touched once the hook got an instance, so this is safe to use even if they are gone
		public static bool isInLobby => _instance != null && GetIsInLobby();

		static bool GetIsInLobby() {
			var state = instance?._lobbyGameStateController.state;
			return state != null && state != MultiplayerLobbyState.None;
		}

		[HarmonyWrapSafe]
		[HarmonyPatch(typeof(MultiplayerModeSelectionFlowCoordinator), nameof(MultiplayerModeSelectionFlowCoordinator.TransitionDidFinish))]
		static void Postfix(MultiplayerModeSelectionFlowCoordinator __instance) {
#if DEBUG
			Plugin.Log.Info($"Multiplayer connection state changed. Connected: {__instance._lobbyGameStateController?.state}");
#endif
			_instance = __instance;
			ScenesManager.ActiveSceneChanged();
		}
	}

	[HarmonyPatch(typeof(MultiplayerSpectatorController), nameof(MultiplayerSpectatorController.Start))]
	static class HookMultiplayerSpectatorController {
		private static MultiplayerSpectatorController _instance;
		public static MultiplayerSpectatorController instance => _instance == null || !_instance.isActiveAndEnabled ? null : _instance;

		[HarmonyWrapSafe]
		static void Postfix(MultiplayerSpectatorController __instance) {
#if DEBUG
			Plugin.Log.Info($"MultiplayerSpectatorController.Start()");
#endif
			_instance = __instance;
			ScenesManager.ActiveSceneChanged();
		}
	}
}
