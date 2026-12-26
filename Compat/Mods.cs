using IPA.Loader;
using System;
using System.Linq;

namespace Camera2.Compat {
	/// <summary>
	/// Lookup of other mods. None of them (Besides our declared dependencies) may be referenced directly, only through here
	/// </summary>
	static class Mods {
		// Matches ID or Name and ignores spaces as some mods changed how they write theirs ("Noodle Extensions", "NoodleExtensions")
		static bool Matches(string a, string b) => string.Equals(a?.Replace(" ", ""), b.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);

		public static PluginMetadata Find(string id) => PluginManager.EnabledPlugins.FirstOrDefault(x => Matches(x.Id, id) || Matches(x.Name, id));

		public static bool IsInstalled(string id) => Find(id) != null;

		/// <summary>
		/// Null when the mod is not installed. If it is installed, but doesnt have the type (anymore), that is logged
		/// </summary>
		public static Type GetType(string id, string typeName) {
			var mod = Find(id);

			if(mod == null)
				return null;

			var type = mod.Assembly?.GetType(typeName);

			if(type == null)
				LogUnsupported(id, $"it has no type {typeName}");

			return type;
		}

		public static void LogUnsupported(string id, string reason) =>
			Plugin.Log.Warn($"The integration with {id} {Find(id)?.HVersion} is not available: {reason}");
	}
}
