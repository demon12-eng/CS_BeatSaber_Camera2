using Camera2.HarmonyPatches;
using IPA.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace Camera2.Compat {
	/// <summary>
	/// The summary logged on startup. If something doesnt work on some game version this should tell why
	/// </summary>
	static class CompatReport {
		static readonly string[] interestingMods = {
			"BSIPA", "BeatSaberMarkupLanguage", "SiraUtil", "SongCore", "ScoreSaber", "BeatLeader", "NoodleExtensions", "MappingExtensions", "CustomNotes"
		};

		static string builtAgainst => Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
			.FirstOrDefault(x => x.Key == "BuiltAgainstGameVersion")?.Value ?? "?";

		public static string DescribeRendering() => Try(GetRendering);

		static string GetRendering() {
			var pipeline = GraphicsSettings.currentRenderPipeline;
			var display = GlobalFPSCap.GetActiveVrDevice();

			return $"{(pipeline == null ? "built-in render pipeline" : $"{pipeline.GetType().Name} '{pipeline.name}'")}, {SystemInfo.graphicsDeviceType}, " +
				$"{(display == null ? "no VR display" : $"VR display '{display.subsystemDescriptor?.id}'")}";
		}

		// So that no part of the report can take the others with it
		static string Try(Func<string> getter) {
			try {
				return getter();
			} catch(Exception ex) {
				return $"<{ex.GetBaseException().Message}>";
			}
		}

		static string DescribeMods() {
			var installed = new List<string>();
			var missing = new List<string>();

			foreach(var id in interestingMods) {
				var mod = Mods.Find(id);

				if(mod == null)
					missing.Add(id);
				else
					installed.Add($"{id} {mod.HVersion}");
			}

			return $"{string.Join(", ", installed)}{(missing.Count == 0 ? "" : $" (Not installed: {string.Join(", ", missing)})")}";
		}

		public static void Log() {
			var failed = GamePatches.entries.Where(x => x.error != null).ToArray();
			var skipped = GamePatches.entries.Where(x => x.skipped != null).ToArray();

			var game = Try(() => UnityGame.GameVersion.ToString());

			Plugin.Log.Info($"Camera2 {Try(() => Mods.Find("Camera2")?.HVersion.ToString() ?? "?")} (Built against {Try(() => builtAgainst)}) on Beat Saber {game}, Unity {Try(() => Application.unityVersion)}");
			Plugin.Log.Info($"Rendering: {DescribeRendering()}");
			Plugin.Log.Info($"Mods: {Try(DescribeMods)}");
			Plugin.Log.Info($"Game hooks: {GamePatches.entries.Count(x => x.isApplied)} OK, {failed.Length} failed, {skipped.Length} skipped");

			foreach(var x in GamePatches.entries.Where(x => x.isApplied))
				Plugin.Log.Debug($"Hook {x.name}: OK, {x.patchedMethods} method(s)");

			foreach(var x in skipped)
				Plugin.Log.Info($"Skipped {x.name}: {x.skipped}");

			foreach(var x in failed) {
				var message = $"{(x.required ? "ESSENTIAL FEATURE BROKEN" : "Feature not available")} on Beat Saber {game}: {x.feature}" +
					$"{(x.fallback == null ? "" : $" - Fallback: {x.fallback}")} [{x.name}: {x.error.GetBaseException().Message}]";

				if(x.required)
					Plugin.Log.Critical(message);
				else
					Plugin.Log.Error(message);

				Plugin.Log.Debug(x.error);
			}
		}
	}
}
