using Camera2.Compat;
using System.Reflection;

namespace Camera2.Utils {
	class CustomNotesUtil {
		static PropertyInfo LayerUtils_HMDOnly;

		public static void Reflect() {
			LayerUtils_HMDOnly = Mods.GetType("CustomNotes", "CustomNotes.Utilities.Configuration")?
				.GetProperty("HmdOnlyEnabled", BindingFlags.Public | BindingFlags.Static);
		}

		public static bool HasHMDOnlyEnabled() => LayerUtils_HMDOnly?.GetValue(null) is bool enabled && enabled;
	}
}
