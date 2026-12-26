using HarmonyLib;
using System;
using System.Reflection;

namespace Camera2.Compat {
	interface IGameMember {
		/// <summary>
		/// Null if everything is alright
		/// </summary>
		string problem { get; }
	}

	/// <summary>
	/// A private field of the game. Unlike a ___field parameter in a Harmony patch it can have fallback names for
	/// other game versions, and can be checked before the patch that needs it is applied (See GamePatches)
	/// </summary>
	class GameField<T> : IGameMember where T : class {
		readonly string typeName;
		readonly string[] names;
		readonly Lazy<FieldInfo> field;

		public GameField(string typeName, params string[] names) {
			this.typeName = typeName;
			this.names = names;
			field = new Lazy<FieldInfo>(Resolve);
		}

		FieldInfo Resolve() {
			// Searching every assembly is slow, so thats only done if the type was moved out of Main
			var type = Type.GetType($"{typeName}, Main") ?? AccessTools.TypeByName(typeName);

			if(type == null)
				return null;

			foreach(var name in names) {
				var x = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

				if(x != null && typeof(T).IsAssignableFrom(x.FieldType))
					return x;
			}

			return null;
		}

		public string problem => field.Value != null ? null : $"The game has no field {typeName}.{string.Join("/", names)} of type {typeof(T).Name}";

		public T Get(object instance) => field.Value?.GetValue(instance) as T;
	}
}
