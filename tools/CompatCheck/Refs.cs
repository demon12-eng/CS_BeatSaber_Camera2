using System.Text.Json;
using Mono.Cecil;

namespace CompatCheck;

/// <summary>
/// The assemblies of one game version, laid out like a modded Beat Saber folder: refs\version, or a real install.
/// Extra folders fill in what an unmodded game lacks (BSIPA, Libs, Plugins), never the games own assemblies.
/// </summary>
sealed class Refs : IAssemblyResolver {
	// Libs first: BSIPA loads those over the games own copies
	static readonly string[] folders = ["Libs", "Beat Saber_Data/Managed", "Plugins"];

	readonly Dictionary<string, string> paths = new(StringComparer.OrdinalIgnoreCase);
	readonly HashSet<string> plugins = new(StringComparer.OrdinalIgnoreCase);
	readonly HashSet<string> libs = new(StringComparer.OrdinalIgnoreCase);
	readonly Dictionary<string, AssemblyDefinition?> loaded = new(StringComparer.OrdinalIgnoreCase);
	readonly ReaderParameters readerParameters;
	Dictionary<string, List<TypeDefinition>>? typesByName;
	Dictionary<string, AssemblyDefinition>? pluginsById;

	public string Version { get; }

	public Refs(string folder, IEnumerable<string> extraFolders) {
		folder = Path.GetFullPath(folder);
		Version = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));

		Add(folder, false);
		if(!paths.ContainsKey("UnityEngine.CoreModule"))
			throw new UsageException($"{folder} does not look like a game or refs folder, it has no Beat Saber_Data\\Managed\\UnityEngine.CoreModule.dll");

		foreach(var extra in extraFolders)
			Add(Path.GetFullPath(extra), true);

		readerParameters = new ReaderParameters { AssemblyResolver = this, ReadingMode = ReadingMode.Deferred };
	}

	void Add(string root, bool extra) {
		if(!Directory.Exists(root))
			throw new UsageException($"{root} does not exist");

		var any = false;
		foreach(var sub in folders) {
			var dir = Path.Combine(root, sub);
			if(!Directory.Exists(dir))
				continue;

			any = true;
			foreach(var file in Directory.EnumerateFiles(dir, extra && sub.EndsWith("Managed") ? "IPA.*.dll" : "*.dll")) {
				var name = Path.GetFileNameWithoutExtension(file);
				if(paths.TryAdd(name, file) && sub is "Plugins" or "Libs")
					(sub == "Libs" ? libs : plugins).Add(name);
			}
		}

		if(!any) {
			foreach(var file in Directory.EnumerateFiles(root, "*.dll"))
				paths.TryAdd(Path.GetFileNameWithoutExtension(file), file);
		}
	}

	public ModuleDefinition LoadMod(string path) => ModuleDefinition.ReadModule(path, readerParameters);

	/// <summary>Null when this version does not have the assembly</summary>
	public AssemblyDefinition? Find(string name) {
		if(loaded.TryGetValue(name, out var assembly))
			return assembly;

		if(paths.TryGetValue(name, out var path)) {
			try {
				assembly = AssemblyDefinition.ReadAssembly(path, readerParameters);
			} catch(BadImageFormatException) { } // Native dll
		}

		return loaded[name] = assembly;
	}

	AssemblyDefinition IAssemblyResolver.Resolve(AssemblyNameReference name) => Find(name.Name)!;
	AssemblyDefinition IAssemblyResolver.Resolve(AssemblyNameReference name, ReaderParameters parameters) => Find(name.Name)!;

	/// <summary>All types of all assemblies by full name, nested types separated by a slash</summary>
	Dictionary<string, List<TypeDefinition>> TypesByName => typesByName ??= paths.Keys.Select(Find).OfType<AssemblyDefinition>()
		.SelectMany(a => a.MainModule.GetTypes())
		.Where(t => !t.Name.StartsWith('<'))
		.GroupBy(t => t.FullName)
		.ToDictionary(g => g.Key, g => g.ToList());

	/// <param name="name">Reflection (Outer+Inner) or Cecil (Outer/Inner) full name, optionally assembly qualified</param>
	public TypeDefinition? FindType(string name, string? preferredAssembly = null) {
		var comma = name.IndexOf(',');
		if(comma > 0) {
			preferredAssembly = name[(comma + 1)..].Split(',')[0].Trim();
			name = name[..comma];
		}

		name = name.Trim().Replace('+', '/');
		if(preferredAssembly != null && Find(preferredAssembly)?.MainModule.GetType(name) is { } preferred)
			return preferred;

		return TypesByName.GetValueOrDefault(name)?.FirstOrDefault();
	}

	public bool HasType(string fullName) => TypesByName.ContainsKey(fullName);

	/// <summary>Types that a missing type might have become</summary>
	public IEnumerable<TypeDefinition> SimilarTypes(string fullName, Refs? notIn = null) {
		var simple = fullName.Split('.', '/')[^1];

		return TypesByName.Values.SelectMany(x => x)
			.Where(t => (notIn == null || !notIn.HasType(t.FullName)) && !libs.Contains(Format.Assembly(t)))
			.Select(t => (Type: t, Score: Similarity.Score(simple, t.Name)))
			.Where(x => x.Score > 0)
			.OrderByDescending(x => x.Score).ThenBy(x => x.Type.FullName, StringComparer.Ordinal)
			.Select(x => x.Type)
			.Take(3);
	}

	/// <summary>Finds the assembly of a mod by the id in its manifest</summary>
	public AssemblyDefinition? FindPlugin(string id) {
		if(pluginsById == null) {
			pluginsById = new(StringComparer.OrdinalIgnoreCase);
			foreach(var name in plugins) {
				if(Find(name) is { } assembly)
					pluginsById.TryAdd(Manifest.Read(assembly.MainModule)?.Id ?? name, assembly);
			}
		}
		return pluginsById.GetValueOrDefault(id);
	}

	public void Dispose() {
		foreach(var assembly in loaded.Values)
			assembly?.Dispose();
	}
}

/// <summary>The parts of the BSIPA manifest embedded in every mod that matter here</summary>
sealed record Manifest(string? Id, string? Version, string[] DependsOn) {
	public static Manifest? Read(ModuleDefinition module) {
		foreach(var resource in module.Resources.OfType<EmbeddedResource>().Where(r => r.Name.EndsWith("manifest.json"))) {
			try {
				var json = JsonDocument.Parse(resource.GetResourceStream(), new JsonDocumentOptions {
					AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip
				}).RootElement;

				string? Get(string name) => json.TryGetProperty(name, out var x) ? x.GetString() : null;
				var dependsOn = json.TryGetProperty("dependsOn", out var d) && d.ValueKind == JsonValueKind.Object
					? d.EnumerateObject().Select(p => p.Name).ToArray() : [];

				return new Manifest(Get("id"), Get("version"), dependsOn);
			} catch(JsonException) { }
		}
		return null;
	}
}

static class Similarity {
	/// <summary>0 when the names have nothing to do with each other</summary>
	public static double Score(string a, string b) {
		if(a == b)
			return 1;
		if(a.Length < 4 || b.Length < 4)
			return 0;

		double max = Math.Max(a.Length, b.Length);
		if(a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase)) {
			var ratio = Math.Min(a.Length, b.Length) / max;
			return ratio > .6 ? ratio : 0;
		}

		if(Math.Abs(a.Length - b.Length) > 4)
			return 0;

		var score = 1 - Distance(a, b) / max;
		return score > .75 ? score : 0;
	}

	static int Distance(string a, string b) {
		var row = Enumerable.Range(0, b.Length + 1).ToArray();
		for(var i = 1; i <= a.Length; i++) {
			var diagonal = row[0];
			row[0] = i;
			for(var j = 1; j <= b.Length; j++) {
				var previous = row[j];
				row[j] = Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
				diagonal = previous;
			}
		}
		return row[^1];
	}
}
