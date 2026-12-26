using UnityEngine;

namespace Camera2.Utils {
	/// <summary>
	/// GameObject.Find goes through every active object of the scene. Looking for something which might never show up
	/// is fine a few times a second, but not in every frame. Use one instance for each thing that is looked for
	/// </summary>
	class SceneSearch {
		const float Interval = 0.1f;

		float nextSearch = 0f;

		public Transform Find(string name, string alternative = null) {
			if(Time.unscaledTime < nextSearch)
				return null;

			var found = GameObject.Find(name);
			if(found == null && alternative != null)
				found = GameObject.Find(alternative);

			if(found != null)
				return found.transform;

			nextSearch = Time.unscaledTime + Interval;
			return null;
		}
	}
}
