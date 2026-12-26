using Camera2.Compat;

namespace Camera2.Utils {
	static class ModMapUtil {
		static readonly bool isModCapable = Mods.IsInstalled("MappingExtensions") || Mods.IsInstalled("NoodleExtensions");

		public static bool IsProbablyWallmap(BeatmapKey beatmapKey) {
			// 05:03 Kyle 1413: what if a song has 50,000 fake walls and a single real wall
			// if(map.beatmapData.obstaclesCount != 0 && map.beatmapData.obstaclesCount < 100)
			// 	return false;

			return IsModdedMap(beatmapKey);
		}

		public static bool IsModdedMap(BeatmapKey beatmapKey) =>
			isModCapable && SongCoreCompat.HasRequirement(beatmapKey, "Mapping Extensions", "Noodle Extensions");
	}
}
