using Mono.Cecil;
using Mono.Cecil.Cil;

namespace CompatCheck;

/// <summary>Runs all checks of one mod against one game version</summary>
sealed class Analysis {
	public Refs Refs { get; }
	public ModuleDefinition Mod { get; }
	public Report Report { get; } = new();

	/// <summary>Everything outside of the mod that it uses, and where. The input for the diff mode.</summary>
	public Dictionary<string, Use> Uses { get; } = [];

	public sealed class Use(IMemberDefinition definition) {
		public IMemberDefinition Definition => definition;
		public HashSet<string> Sites { get; } = [];
		/// <summary>Harmony matches parameters by name, so for these the parameter names matter too</summary>
		public bool IsPatchTarget { get; set; }
		/// <summary>Found by a [HarmonyPatch], and not by code</summary>
		public bool IsAttributeTarget { get; set; }
		public bool IsInjected { get; set; }
		/// <summary>Found through a string</summary>
		public bool IsLookedUp { get; set; }
		public HashSet<ParameterDefinition> InjectedParameters { get; } = [];
	}

	/// <summary>Every lookup by name, and whether it finds something</summary>
	public Dictionary<string, bool> Lookups { get; } = [];
	/// <summary>A version that is known to work</summary>
	public Analysis? Baseline { get; }

	public Analysis(string modPath, Refs refs, Analysis? baseline = null) {
		Refs = refs;
		Baseline = baseline;
		Mod = refs.LoadMod(modPath);

		new ReferenceCheck(this).Run();
		var interpreter = new Interpreter(this);
		new HarmonyCheck(this, interpreter).Run();
		new ReflectionCheck(this, interpreter).Run();
	}

	public bool IsModType(TypeReference type) => type.GetElementType().Scope == Mod;

	public Use? AddUse(IMemberDefinition? definition, string site) {
		if(definition == null || definition is TypeDefinition t && IsModType(t) || definition.DeclaringType is { } d && IsModType(d))
			return null;

		var key = definition.GetType().Name + definition.FullName;
		if(!Uses.TryGetValue(key, out var use))
			Uses[key] = use = new Use(definition);
		use.Sites.Add(site);

		if(definition is not TypeDefinition)
			AddUse(definition.DeclaringType, site);
		return use;
	}
}

/// <summary>Everything the compiled code references directly. This is what recompiling would find too.</summary>
sealed class ReferenceCheck(Analysis analysis) {
	const string group = "Direct references (code that touches these throws when it first runs)";

	readonly Report report = analysis.Report;
	readonly Refs refs = analysis.Refs;
	readonly Dictionary<string, HashSet<string>> sites = [];

	public void Run() {
		CollectSites();

		var missingTypes = new HashSet<string>();
		CheckTypes(missingTypes);
		CheckMembers(missingTypes);

		foreach(var type in analysis.Mod.GetTypes().Where(t => !t.IsInterface))
			CheckContract(type);
	}

	IEnumerable<string> SitesOf(MemberReference member) => sites.GetValueOrDefault(member.FullName) ?? ["?"];

	string UsedBy(MemberReference member) => $"  [{Format.List(SitesOf(member))}]";

	void CollectSites() {
		void AddType(TypeReference? type, string site) {
			switch(type) {
				case null or GenericParameter: return;
				case GenericInstanceType g:
					foreach(var argument in g.GenericArguments)
						AddType(argument, site);
					AddType(g.ElementType, site);
					return;
				case TypeSpecification s: AddType(s.ElementType, site); return;
			}
			Add(type, site);
			AddType(type.DeclaringType, site);
		}

		void Add(MemberReference member, string site) {
			if(!sites.TryGetValue(member.FullName, out var set))
				sites[member.FullName] = set = [];
			set.Add(site);
		}

		void AddMethodTypes(MethodReference method, string site) {
			AddType(method.ReturnType, site);
			foreach(var parameter in method.Parameters)
				AddType(parameter.ParameterType, site);
		}

		foreach(var type in analysis.Mod.GetTypes()) {
			var typeName = Format.Type(type);
			AddType(type.BaseType, typeName);
			foreach(var i in type.Interfaces)
				AddType(i.InterfaceType, typeName);
			foreach(var field in type.Fields)
				AddType(field.FieldType, $"{typeName}.{field.Name}");

			foreach(var method in type.Methods) {
				var site = method.SourceName();
				AddMethodTypes(method, site);
				if(!method.HasBody)
					continue;

				foreach(var variable in method.Body.Variables)
					AddType(variable.VariableType, site);
				foreach(var instruction in method.Body.Instructions) {
					switch(instruction.Operand) {
						case TypeReference t:
							AddType(t, site);
							break;
						case FieldReference f:
							Add(f, site);
							AddType(f.DeclaringType, site);
							AddType(f.FieldType, site);
							if(instruction.OpCode.Code is Code.Ldsfld or Code.Stsfld or Code.Ldsflda && f.Resolve() is { IsStatic: false })
								report.Broken.Add(new(group, $"{Format.Member(f)} is not static anymore  [{site}]"));
							break;
						case MethodReference m:
							if(m is GenericInstanceMethod g) {
								foreach(var argument in g.GenericArguments)
									AddType(argument, site);
								m = g.ElementMethod;
							}
							Add(m, site);
							AddType(m.DeclaringType, site);
							AddMethodTypes(m, site);
							break;
					}
				}
			}
		}
	}

	void CheckTypes(HashSet<string> missingTypes) {
		var missingAssemblies = new HashSet<string>();

		foreach(var type in analysis.Mod.GetTypeReferences()) {
			if(type.Resolve() is { } definition) {
				report.Count("types");
				foreach(var site in SitesOf(type))
					analysis.AddUse(definition, site);
				continue;
			}

			missingTypes.Add(type.FullName);
			var assembly = Format.Assembly(type);

			if(refs.Find(assembly) == null) {
				if(missingAssemblies.Add(assembly))
					ReportMissingAssembly(assembly);
				continue;
			}
			if(type.DeclaringType != null && missingTypes.Contains(type.DeclaringType.FullName))
				continue;

			var moved = refs.FindType(type.FullName);
			report.Broken.Add(new(group, moved != null
				? $"{type.FullName} moved from {assembly} to {Format.Assembly(moved)}, recompiling fixes it" + UsedBy(type)
				: $"type {type.FullName} ({assembly}) is gone{Format.MaybeNow(refs.SimilarTypes(type.FullName).Select(t => t.FullName))}" + UsedBy(type)));
		}
	}

	void ReportMissingAssembly(string name) {
		var users = analysis.Mod.GetTypeReferences().Where(t => Format.Assembly(t) == name).ToList();
		var text = $"{name}.dll is missing, {users.Count} types used from it could not be checked  [{Format.List(users.SelectMany(SitesOf))}]";

		// Mods are named differently from their dll, BeatSaberMarkupLanguage is BSML.dll for example
		var optional = !name.StartsWith("Unity") && Manifest.Read(analysis.Mod) is { } manifest
			&& OptionalMods.Contains(name) && !manifest.DependsOn.Contains(name);
		(optional ? report.Notes : report.Broken).Add(new(optional ? "Optional mods that are not in the references" : group, text));
	}

	/// <summary>Mods referenced directly that Camera2 works without</summary>
	static readonly string[] OptionalMods = ["SongCore", "SiraUtil"];

	void CheckMembers(HashSet<string> missingTypes) {
		var publicized = analysis.Mod.Assembly.CustomAttributes.Where(a => a.AttributeType.Name == "IgnoresAccessChecksToAttribute")
			.Select(a => (string)a.ConstructorArguments[0].Value).ToHashSet();

		foreach(var member in analysis.Mod.GetMemberReferences()) {
			// Generic classes of the mod itself are in here too
			if(member.DeclaringType is ArrayType || analysis.IsModType(member.DeclaringType) || missingTypes.Contains(member.DeclaringType.GetElementType().FullName))
				continue;
			if(member.DeclaringType.Resolve() is not { } type)
				continue;

			IMemberDefinition? definition = member switch {
				MethodReference m => m.Resolve(),
				FieldReference f => f.Resolve(),
				_ => null
			};

			if(definition == null) {
				// Something like a base class in an assembly we do not have. Not the mods problem
				if(!type.HierarchyIsComplete()) {
					report.Count("members undecidable because of missing assemblies");
					continue;
				}
				// A type in the signature being gone is already reported
				if(member is MethodReference r && r.Parameters.Any(p => missingTypes.Contains(p.ParameterType.GetElementType().FullName)))
					continue;

				report.Broken.Add(new(group, $"{Format.Member(member)} is gone{Format.MaybeNow(Candidates(type, member))}" + UsedBy(member)));
				continue;
			}

			if(member is MethodReference reference && definition is MethodDefinition method && reference.HasThis == method.IsStatic) {
				report.Broken.Add(new(group, $"{Format.Member(member)} {(method.IsStatic ? "became static" : "is not static anymore")}" + UsedBy(member)));
				continue;
			}

			// The publicizer hides this from the compiler only for some assemblies. At runtime Mono does not care, as the mod is allowed to skip verification
			if(definition is MethodDefinition { IsPublic: false, IsFamily: false, IsFamilyOrAssembly: false } or FieldDefinition { IsPublic: false, IsFamily: false, IsFamilyOrAssembly: false }
				&& !publicized.Contains(Format.Assembly(definition.DeclaringType)))
				report.CheckByHand.Add(new(group, $"{Format.Member(member)} is not public anymore, to compile {Format.Assembly(definition.DeclaringType)} needs Publicize=\"true\" in the csproj" + UsedBy(member)));

			report.Count(member is MethodReference ? "methods" : "fields");
			foreach(var site in SitesOf(member))
				analysis.AddUse(definition, site);
		}
	}

	static IEnumerable<string> Candidates(TypeDefinition type, MemberReference member) {
		var sameName = type.SelfAndBases().SelectMany(t => t.Methods.Cast<MemberReference>().Concat(t.Fields))
			.Where(m => m.Name == member.Name).Select(m => Format.Short(m)).ToList();
		if(sameName.Count > 0)
			return sameName;

		return type.Methods.Cast<MemberReference>().Concat(type.Fields)
			.Where(m => m is MethodReference == member is MethodReference && Similarity.Score(m.Name, member.Name) > 0)
			.Select(m => Format.Short(m));
	}

	/// <summary>Overrides have to override something, and interfaces and abstract classes have to be implemented completely</summary>
	void CheckContract(TypeDefinition type) {
		foreach(var method in type.Methods.Where(m => m.IsVirtual && !m.IsNewSlot && !m.HasOverrides)) {
			var overridden = type.SelfAndBases().Skip(1).SelectMany(t => t.Methods)
				.FirstOrDefault(m => m.IsVirtual && m.Name == method.Name && m.Parameters.Count == method.Parameters.Count
					&& (m.DeclaringType.HasGenericParameters || Metadata.SameParameters(m, method)));

			if(overridden != null) {
				if(!analysis.IsModType(overridden.DeclaringType))
					report.Count("overrides");
				analysis.AddUse(overridden, method.SourceName());
			} else if(type.HierarchyIsComplete()) {
				report.Broken.Add(new(group, $"{Format.Member(method)} overrides nothing anymore, the game will never call it"));
			}
		}

		if(type.IsAbstract || !type.HierarchyIsComplete())
			return;

		var implemented = type.SelfAndBases().SelectMany(t => t.Methods).Where(m => m.IsVirtual).ToList();
		var required = type.SelfAndBases().TakeWhile(analysis.IsModType).SelectMany(t => t.Interfaces).SelectMany(i => AllInterfaces(i.InterfaceType))
			.Concat(type.SelfAndBases().SkipWhile(analysis.IsModType).Where(t => t.IsAbstract))
			.Where(t => !analysis.IsModType(t)).Distinct();

		foreach(var contract in required) {
			foreach(var method in contract.Methods.Where(m => m.IsAbstract)) {
				var done = implemented.Any(m => !m.IsAbstract && (
					m.Overrides.Any(o => o.Name == method.Name && o.DeclaringType.GetElementType().FullName == contract.FullName) ||
					m.Name == method.Name && m.Parameters.Count == method.Parameters.Count &&
						(contract.HasGenericParameters || Metadata.SameParameters(m, method))));

				if(!done)
					report.Broken.Add(new(group, $"{Format.Type(type)} does not implement {Format.Member(method)}, so the class cannot be loaded"));
			}
		}
	}

	static IEnumerable<TypeDefinition> AllInterfaces(TypeReference type) {
		if(type.Resolve() is not { } definition)
			return [];
		return definition.Interfaces.SelectMany(i => AllInterfaces(i.InterfaceType)).Prepend(definition);
	}
}
