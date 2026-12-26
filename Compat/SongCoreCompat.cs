using System;
using System.Collections;
using System.Reflection;

namespace Camera2.Compat {
	/// <summary>
	/// SongCore is optional. There are game versions without a SongCore release, so this must not reference it
	/// </summary>
	static class SongCoreCompat {
		const BindingFlags ANY_INSTANCE = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

		static MethodInfo getDifficultyData;
		static FieldInfo additionalDifficultyData;
		static FieldInfo requirements;

		public static void Reflect() {
			var method = Mods.GetType("SongCore", "SongCore.Collections")?
				.GetMethod("GetCustomLevelSongDifficultyData", BindingFlags.Static | BindingFlags.Public);

			additionalDifficultyData = method?.ReturnType.GetField("additionalDifficultyData", ANY_INSTANCE);
			requirements = additionalDifficultyData?.FieldType.GetField("_requirements", ANY_INSTANCE);

			if(requirements != null)
				getDifficultyData = method;
			else if(Mods.IsInstalled("SongCore"))
				Mods.LogUnsupported("SongCore", "the requirements of a map cannot be read, modded maps are treated like normal ones");
		}

		public static bool HasRequirement(object beatmapKey, params string[] names) {
			if(getDifficultyData == null)
				return false;

			try {
				var data = getDifficultyData.Invoke(null, new[] { beatmapKey });
				var additional = data == null ? null : additionalDifficultyData.GetValue(data);

				if(additional != null && requirements.GetValue(additional) is IEnumerable list)
					foreach(var x in list)
						if(Array.IndexOf(names, x as string) != -1)
							return true;
			} catch(Exception ex) {
				Plugin.Log.Warn($"Failed to get the map requirements from SongCore: {ex.GetBaseException().Message}");
			}

			return false;
		}
	}
}
