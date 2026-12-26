using Mono.Cecil;

namespace CompatCheck;

/// <summary>
/// Everything about Harmony patches that only fails when the game runs. Follows what HarmonyX (the Harmony of BSIPA) does,
/// see AttributePatch, PatchClassProcessor and HarmonyManipulator in there.
/// </summary>
sealed class HarmonyCheck(Analysis analysis, Interpreter interpreter) {
	// Order matters, it is the order Harmony looks for them
	static readonly string[] patchTypes = ["Prefix", "Postfix", "Transpiler", "Finalizer", "ReversePatch", "ILManipulator"];
	static readonly string[] methodTypes = ["Normal", "Getter", "Setter", "Constructor", "StaticConstructor", "Enumerator", "Async"];

	/// <summary>The HarmonyMethod of an attribute, or several of them merged</summary>
	sealed record Target(TypeReference? Type, string? TypeName, string? Name, string? Kind, List<TypeReference>? Arguments) {
		public static readonly Target Empty = new(null, null, null, null, null);

		public bool HasType => Type != null || TypeName != null;

		public Target With(Target more) => new(more.HasType ? more.Type : Type, more.HasType ? more.TypeName : TypeName,
			more.Name ?? Name, more.Kind ?? Kind, more.Arguments ?? Arguments);

		public override string ToString() {
			var type = Type != null ? Format.Type(Type) : TypeName ?? "?";
			var arguments = Arguments != null ? $"({string.Join(", ", Arguments.Select(Format.Type))})" : "";
			return $"{type}.{Name ?? (Kind is null or "Normal" ? "?" : "")}{arguments}{(Kind is null or "Normal" ? "" : $" [{Kind}]")}";
		}
	}

	sealed record PatchMethod(MethodDefinition Method, string Type, Target Target);

	readonly Report report = analysis.Report;

	public void Run() {
		var brokenBefore = report.Broken.Count;
		var classes = analysis.Mod.GetTypes().Where(t => t.CustomAttributes.Any(IsHarmonyPatch)).ToList();
		foreach(var type in classes)
			CheckClass(type);
		foreach(var patch in interpreter.ManualPatches)
			CheckManualPatch(patch);

		var patchesAll = analysis.Mod.GetMemberReferences().Any(m => m.Name == "PatchAll" && m.DeclaringType.Name == "Harmony");
		if(patchesAll && report.Broken.Count > brokenBefore)
			report.Notes.Add(new("Harmony", "The mod uses Harmony.PatchAll, which stops at the first patch class that fails. The ones after it are not applied either, " +
				"and the exception ends the method that called it (Unless the class has a Cleanup method that returns null)"));
	}

	static bool IsHarmonyPatch(CustomAttribute attribute) => attribute.AttributeType.FullName == "HarmonyLib.HarmonyPatch";

	static Target Parse(CustomAttribute attribute) {
		var target = Target.Empty;
		var strings = new List<string>();

		foreach(var argument in attribute.ConstructorArguments) {
			switch(argument.Type.FullName) {
				case "System.Type": target = target with { Type = (TypeReference?)argument.Value }; break;
				case "System.String": strings.Add((string)argument.Value); break;
				case "HarmonyLib.MethodType": target = target with { Kind = methodTypes.ElementAtOrDefault((int)argument.Value) ?? "?" }; break;
				case "System.Type[]" when argument.Value is CustomAttributeArgument[] types:
					target = target with { Arguments = types.Select(t => (TypeReference)t.Value).ToList() };
					break;
				case "HarmonyLib.ArgumentType[]" when argument.Value is CustomAttributeArgument[] variations && target.Arguments != null:
					// Normal, Ref, Out, Pointer
					target = target with {
						Arguments = target.Arguments.Zip(variations, (t, v) => (int)v.Value switch {
							1 or 2 => new ByReferenceType(t),
							3 => new PointerType(t),
							_ => t
						}).ToList()
					};
					break;
			}
		}

		// The only constructors with two strings are (typeName, methodName, ...)
		return strings.Count == 2 ? target with { TypeName = strings[0], Name = strings[1] } : target with { Name = strings.FirstOrDefault() };
	}

	static Target Merge(IEnumerable<Target> targets) => targets.Aggregate(Target.Empty, (a, b) => a.With(b));

	static string? PatchTypeOf(MethodDefinition method) => patchTypes.FirstOrDefault(t =>
		method.Name == t || method.CustomAttributes.Any(a => a.AttributeType.FullName == "HarmonyLib.Harmony" + t));

	static MethodDefinition? Auxiliary(TypeDefinition type, string name) =>
		type.Methods.FirstOrDefault(m => m.CustomAttributes.Any(a => a.AttributeType.FullName == "HarmonyLib.Harmony" + name))
			?? type.Methods.FirstOrDefault(m => m.Name == name);

	public static bool IsTargetMethod(MethodDefinition method) =>
		method.DeclaringType.CustomAttributes.Any(IsHarmonyPatch) &&
		(Auxiliary(method.DeclaringType, "TargetMethods") == method || Auxiliary(method.DeclaringType, "TargetMethod") == method);

	static List<PatchMethod> PatchMethods(TypeDefinition type, Target container) {
		var patches = new List<PatchMethod>();

		foreach(var method in type.Methods) {
			if(PatchTypeOf(method) is not { } patchType)
				continue;

			// Several attributes that each name a target are several targets, everything else gets merged
			var attributes = method.CustomAttributes.Where(IsHarmonyPatch).Select(Parse).ToList();
			var complete = attributes.Where(t => (container.HasType || t.HasType) && t.Name != null).ToList();
			var rest = attributes.Except(complete, ReferenceEqualityComparer.Instance).Cast<Target>().ToList();

			var targets = complete.Count > 1 ? complete.Select(c => Merge([.. rest, c])) : [Merge(attributes)];
			patches.AddRange(targets.Select(t => new PatchMethod(method, patchType, container.With(t))));
		}

		return patches;
	}

	void CheckClass(TypeDefinition type) {
		var patches = PatchMethods(type, Merge(type.CustomAttributes.Where(IsHarmonyPatch).Select(Parse)));

		foreach(var patch in patches.DistinctBy(p => p.Method)) {
			if(patch.Type is "Transpiler" or "ILManipulator")
				report.CheckByHand.Add(new($"Harmony patch {Format.Type(type)}", $"{patch.Type} depends on the body of the method, which cannot be checked"));
		}

		if((Auxiliary(type, "TargetMethods") ?? Auxiliary(type, "TargetMethod")) is { } targetMethod)
			CheckDynamic(type, targetMethod, patches);
		else
			CheckStatic(type, patches);
	}

	void CheckStatic(TypeDefinition type, List<PatchMethod> patches) {
		var group = $"Harmony patch {Format.Type(type)}";
		// Prepare runs before the targets are looked up, and can turn the patch off
		var severity = Auxiliary(type, "Prepare") != null ? report.CheckByHand : report.Broken;
		var suffix = severity == report.Broken ? "" : " (Prepare() might turn this patch off here)";

		foreach(var targets in patches.GroupBy(p => p.Target.ToString())) {
			var target = targets.First().Target;
			var problem = FindTarget(target, out var method);

			if(problem != null) {
				severity.Add(new(group, problem + suffix));
				continue;
			}
			if(method == null) {
				report.CheckByHand.Add(new(group, $"{target} cannot be checked, a base class is in a missing assembly"));
				continue;
			}

			CheckTarget(group, type, method, true);
			foreach(var patch in targets) {
				if(target.Kind is "Enumerator" or "Async")
					report.CheckByHand.Add(new(group, $"{patch.Type} patches the compiler generated class of {target}, its parameters are not checked"));
				else
					CheckParameters(patch.Method, patch.Type, method, group, severity);
			}
		}
	}

	/// <summary>Returns what is wrong, or null</summary>
	string? FindTarget(Target target, out MethodDefinition? method) {
		method = null;
		if(!target.HasType)
			return $"{target} has no target type";

		var name = target.Type?.FullName ?? target.TypeName!;
		var type = target.Type?.Resolve() ?? (target.Type == null ? analysis.Refs.FindType(name) : null);
		if(type == null) {
			var moved = analysis.Refs.FindType(name);
			return moved != null
				? $"target type {name} moved to {Format.Assembly(moved)}, recompiling fixes it"
				: $"target type {name} is gone{Format.MaybeNow(analysis.Refs.SimilarTypes(name).Select(t => t.FullName))}";
		}

		List<MethodDefinition> candidates;
		switch(target.Kind) {
			case "Getter" or "Setter": {
					var properties = type.Properties.Where(p => target.Name != null ? p.Name == target.Name : p.HasParameters).ToList();
					candidates = properties.Select(p => target.Kind == "Getter" ? p.GetMethod : p.SetMethod).Where(m => m != null).ToList();
					break;
				}
			case "Constructor":
				candidates = type.Methods.Where(m => m.IsConstructor && !m.IsStatic).ToList();
				// Without argument types Harmony wants the one without parameters
				target = target with { Name = ".ctor", Arguments = target.Arguments ?? [] };
				break;
			case "StaticConstructor":
				candidates = type.Methods.Where(m => m.IsConstructor && m.IsStatic).ToList();
				break;
			default:
				if(target.Name == null)
					return $"{target} names no method to patch";
				candidates = type.Methods.Where(m => m.Name == target.Name).ToList();
				break;
		}

		if(candidates.Count == 0) {
			var inherited = type.SelfAndBases().Skip(1).SelectMany(t => t.Methods).FirstOrDefault(m => m.Name == target.Name);
			if(inherited != null)
				return $"{target} is not declared there but in the base class {Format.Type(inherited.DeclaringType)}. HarmonyPatch only finds declared methods";

			var similar = type.Methods.Where(m => target.Name != null && Similarity.Score(m.Name, target.Name) > 0).Select(m => Format.Short(m));
			return $"{target} is gone{Format.MaybeNow(similar)}";
		}

		if(target.Arguments is { } arguments) {
			method = candidates.FirstOrDefault(m => m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(arguments.Select(a => a.FullName)))
				?? candidates.FirstOrDefault(m => m.Parameters.Count == arguments.Count
					&& m.Parameters.Zip(arguments).All(p => Metadata.IsAssignable(p.First.ParameterType, p.Second) == true));
			if(method == null)
				return $"no overload fits {target}, there is: {Format.List(candidates.Select(m => Format.Short(m)), 5)}";
		} else if(candidates.Count > 1) {
			return $"{target} is ambiguous, there are {candidates.Count} overloads: {Format.List(candidates.Select(m => Format.Short(m)), 5)}";
		} else {
			method = candidates[0];
		}

		return method.IsAbstract ? $"{target} is abstract, there is nothing to patch" : null;
	}

	/// <summary>A target that exists</summary>
	void CheckTarget(string group, TypeDefinition patchClass, MethodDefinition method, bool byAttribute = false) {
		var size = method.HasBody ? method.Body.CodeSize : 0;
		report.Count("Harmony targets");
		report.Details.Add(new(group, $"target {Format.Member(method, true)}{(size > 0 ? $", {size} bytes of IL" : "")}"));
		if(analysis.AddUse(method, Format.Type(patchClass)) is { } use) {
			use.IsPatchTarget = true;
			use.IsAttributeTarget |= byAttribute;
		}

		// Mono inlines methods below 20 bytes of IL. Callers that were compiled before the patch then never reach it.
		// Reference assemblies have no method bodies, so this can only be seen with a real game folder.
		if(size is > 0 and < 20 && !method.IsVirtual && !method.NoInlining
			&& !method.Body.HasExceptionHandlers && !calledByUnity.Contains(method.Name))
			report.CheckByHand.Add(new(group, $"{Format.Member(method)} is only {size} bytes of IL, Mono might inline it into its callers and the patch would never run"));
	}

	static readonly HashSet<string> calledByUnity = ["Awake", "Start", "OnEnable", "OnDisable", "OnDestroy", "Update", "LateUpdate", "FixedUpdate"];

	/// <summary>
	/// Every parameter of a patch method means something: ___field is a field of the class, __instance the object,
	/// and names without underscores are parameters of the patched method.
	/// </summary>
	void CheckParameters(MethodDefinition patch, string patchType, MethodDefinition target, string group, List<Finding> severity) {
		if(patchType is "Transpiler" or "ILManipulator" or "ReversePatch")
			return;

		foreach(var problem in ParameterProblems(patch, patchType, target))
			severity.Add(new(group, $"{patch.Name} on {Format.Type(target.DeclaringType)}.{target.Name}: {problem}"));
	}

	IEnumerable<string> ParameterProblems(MethodDefinition patch, string patchType, MethodDefinition target) {
		var type = target.DeclaringType;
		var parameters = patch.Parameters.AsEnumerable();

		// A postfix can return the new result, its first parameter is the old one
		if(patchType is "Postfix" or "Finalizer" && patch.ReturnType.FullName != "System.Void" && patch.Parameters.Count > 0
			&& patch.Parameters[0].ParameterType.FullName == patch.ReturnType.FullName) {
			parameters = parameters.Skip(1);
			if(patchType == "Postfix" && Metadata.IsAssignable(target.ReturnType, patch.ReturnType) == false)
				yield return $"returns {Format.Type(patch.ReturnType)}, but the method returns {Format.Type(target.ReturnType)}";
		}

		foreach(var parameter in parameters) {
			var name = RealName(patch, parameter);
			var wanted = parameter.ParameterType;
			TypeReference actual;
			string what;

			if(name is "__originalMethod" or "__runOriginal" or "__state" or "__exception" or "__args" or "__resultRef") {
				report.Count("injected parameters");
				continue;
			} else if(name == "__instance") {
				if(target.IsStatic) {
					yield return "__instance is null, because the method is static";
					continue;
				}
				(actual, what) = (type, "the class");
			} else if(name == "__result") {
				if(target.ReturnType.FullName == "System.Void") {
					yield return "__result cannot be used, the method returns nothing";
					continue;
				}
				(actual, what) = (target.ReturnType, "the result");
			} else if(name.StartsWith("___")) {
				var fieldName = name[3..];
				var field = fieldName.All(char.IsDigit)
					? type.Fields.ElementAtOrDefault(int.Parse(fieldName))
					: type.SelfAndBases().SelectMany(t => t.Fields).FirstOrDefault(f => f.Name == fieldName);

				if(field == null) {
					if(type.HierarchyIsComplete())
						yield return $"{Format.Type(type)} has no field {fieldName}{Format.MaybeNow(SimilarFields(type, fieldName, wanted))}";
					continue;
				}
				if(!field.IsStatic && target.IsStatic) {
					yield return $"field {fieldName} needs an instance, but the method is static";
					continue;
				}
				if(analysis.AddUse(field, Format.Type(patch.DeclaringType)) is { } use)
					use.IsInjected = true;
				(actual, what) = (field.FieldType, "the field");
			} else {
				var index = name.StartsWith("__") && int.TryParse(name[2..], out var number) ? number
					: target.Parameters.ToList().FindIndex(p => p.Name == name);
				if(index < 0 || index >= target.Parameters.Count) {
					if(wanted.Resolve()?.BaseType?.FullName == "System.MulticastDelegate")
						continue; // Can be a [HarmonyDelegate]
					yield return $"the method has no parameter {name}, it is {Format.Short(target, true)}";
					continue;
				}
				analysis.AddUse(target, Format.Type(patch.DeclaringType))?.InjectedParameters.Add(target.Parameters[index]);
				(actual, what) = (target.Parameters[index].ParameterType, "the parameter");
			}

			if(Metadata.IsAssignable(wanted, actual) == false) {
				yield return $"{name} is declared as {Format.Type(wanted.WithoutRef())}, but {what} is {Format.Type(actual.WithoutRef())}";
				continue;
			}

			report.Count("injected parameters");
			report.Details.Add(new($"Harmony patch {Format.Type(patch.DeclaringType)}", $"{Format.Type(wanted)} {parameter.Name} fits {what} of {Format.Type(type)}.{target.Name}: {Format.Type(actual)}"));
		}
	}

	static string RealName(MethodDefinition patch, ParameterDefinition parameter) {
		static bool IsArgument(CustomAttribute a) => a.AttributeType.FullName == "HarmonyLib.HarmonyArgument";
		static string? Original(CustomAttribute a) => a.ConstructorArguments[0].Value switch {
			string s => s,
			int index => "__" + index,
			_ => null
		};

		if(parameter.CustomAttributes.FirstOrDefault(IsArgument) is { } own)
			return Original(own) ?? parameter.Name;

		return patch.CustomAttributes.Concat(patch.DeclaringType.CustomAttributes).Where(IsArgument)
			.Where(a => a.ConstructorArguments.Count == 2 && a.ConstructorArguments[1].Value as string == parameter.Name)
			.Select(Original).FirstOrDefault() ?? parameter.Name;
	}

	static IEnumerable<string> SimilarFields(TypeDefinition type, string name, TypeReference fieldType) {
		var fields = type.SelfAndBases().TakeWhile(t => !t.FullName.StartsWith("UnityEngine.")).SelectMany(t => t.Fields).ToList();
		var similar = fields.Where(f => Similarity.Score(f.Name, name) > 0).ToList();
		// Renamed completely, but still the same thing
		return (similar.Count > 0 ? similar : fields.Where(f => f.FieldType.FullName == fieldType.WithoutRef().FullName)).Select(f => Format.Short(f));
	}

	/// <summary>Patch classes that pick their targets in code</summary>
	void CheckDynamic(TypeDefinition type, MethodDefinition targetMethod, List<PatchMethod> patches) {
		var group = $"Harmony patch {Format.Type(type)}, targets chosen by {targetMethod.Name}()";

		foreach(var patch in patches.Where(p => p.Target.Name != null || p.Target.Arguments != null || p.Target.Kind is not (null or "Normal")))
			report.Broken.Add(new(group, $"{patch.Type} also has a [HarmonyPatch] with a target, Harmony does not allow both"));

		var (lookups, hasUnresolved) = interpreter.Collect(targetMethod);
		var methods = lookups.Where(l => l.Kind != LookupKind.Type).ToList();
		var found = new List<string>();

		foreach(var lookup in methods.Where(l => l.Found.Length > 0)) {
			var works = 0;
			var problems = new List<Finding>();

			foreach(var member in lookup.Found) {
				var method = member switch {
					MethodDefinition m => m,
					PropertyDefinition p => lookup.Kind == LookupKind.PropertySetter ? p.SetMethod : p.GetMethod,
					_ => null
				};
				if(method == null)
					continue;

				CheckTarget(group, type, method);
				var before = problems.Count;
				foreach(var patch in patches)
					CheckParameters(patch.Method, patch.Type, method, group, problems);
				if(problems.Count == before)
					works++;
			}

			// With several overloads we do not know which one the code picks, unless none of them would work
			(works == 0 ? report.Broken : report.CheckByHand).AddRange(problems);
			found.Add(lookup.Target + (lookup.Found.Length > 1 ? $" ({lookup.Found.Length} overloads)" : ""));
		}

		var missing = methods.Where(l => l.Found.Length == 0).Select(l => $"{l.Target} {l.Problem ?? "does not exist"}")
			.Concat(lookups.Where(l => l.Kind == LookupKind.Type && l.Found.Length == 0).Select(l => $"type {l.Name} does not exist"))
			.ToList();
		// typeof() of a type that is gone
		var hasMissingTypes = Bodies(targetMethod).SelectMany(m => m.Body.Instructions).Select(i => i.Operand).OfType<TypeReference>().Any(t => t.Resolve() == null);

		if(found.Count == 0 && (missing.Count > 0 || hasMissingTypes)) {
			var otherModMissing = lookups.Any(l => l.Plugin != null && analysis.Refs.FindPlugin(l.Plugin) == null);
			(otherModMissing || Auxiliary(type, "Prepare") != null ? report.CheckByHand : report.Broken)
				.Add(new(group, $"found none of its targets: {(missing.Count > 0 ? Format.List(missing, 6) : "their types are gone")}"));
			return;
		}

		report.CheckByHand.Add(new(group, found.Count == 0 ? "no targets could be worked out" : $"probable targets, all exist: {Format.List(found, 8)}"));
		if(missing.Count > 0)
			report.CheckByHand.Add(new(group, $"but NOT FOUND: {Format.List(missing, 6)}"));
		if(hasUnresolved)
			report.CheckByHand.Add(new(group, "some of its lookups use names that are only known at runtime"));
	}

	static IEnumerable<MethodDefinition> Bodies(MethodDefinition method) =>
		new[] { method }.Concat(method.StateMachine()?.Methods ?? Enumerable.Empty<MethodDefinition>()).Where(m => m.HasBody);

	/// <summary>harmony.Patch(original, new HarmonyMethod(...))</summary>
	void CheckManualPatch(ManualPatch patch) {
		var group = $"Harmony.Patch call in {patch.Site}";
		var targets = (patch.Original as MemberValue)?.Lookup.Found.OfType<MethodDefinition>().ToList();

		if(targets == null || targets.Count == 0) {
			report.CheckByHand.Add(new(group, patch.Original is MemberValue m ? $"target {m.Lookup.Target} was not found" : "the target could not be worked out"));
			return;
		}

		foreach(var target in targets) {
			CheckTarget(group, analysis.Mod.GetTypes().First(t => patch.Site.StartsWith(Format.Type(t) + ".")), target);
			foreach(var (type, value) in patch.Patches) {
				var name = patchTypes.FirstOrDefault(t => t.Equals(type, StringComparison.OrdinalIgnoreCase)) ?? "Postfix";
				if(value is Function f)
					CheckParameters(f.Method, name, target, group, targets.Count == 1 ? report.Broken : report.CheckByHand);
				else
					report.CheckByHand.Add(new(group, $"the {type} for {target.Name} could not be worked out"));
			}
		}
	}
}

/// <summary>Everything else that is looked up by name: AccessTools, Traverse, Type.GetMethod, BSIPAs FieldAccessor and so on</summary>
sealed class ReflectionCheck(Analysis analysis, Interpreter interpreter) {
	const string group = "Lookups by name";

	readonly Report report = analysis.Report;

	public void Run() {
		var seen = new HashSet<(object, string)>();
		var absentMods = new SortedDictionary<string, List<string>>();

		// Lambdas and iterators are looked into together with the method they are in
		foreach(var method in interpreter.UsingReflection.Where(m => !m.Name.StartsWith('<') && !m.DeclaringType.Name.StartsWith('<')).OrderBy(m => m.FullName, StringComparer.Ordinal)) {
			if(HarmonyCheck.IsTargetMethod(method))
				continue;

			var lookups = interpreter.Collect(method).Lookups;
			foreach(var lookup in lookups)
				analysis.Lookups.TryAdd(lookup.Kind + lookup.Target, lookup.Found.Length > 0);

			foreach(var lookup in lookups.Where(l => seen.Add((l.At, l.Kind + l.Target)))) {
				if(lookup.Found.Length > 0 && lookup.Problem == null) {
					report.Count("lookups by name");
					report.Details.Add(new(group, $"{lookup.Kind} {lookup.Target}  [{lookup.Site}]"));
					foreach(var member in lookup.Found)
						if(analysis.AddUse(member, lookup.Site) is { } use)
							use.IsLookedUp = true;
				} else if(lookup.Kind == LookupKind.Type && lookups.Any(l => l.Kind == LookupKind.Type && l.Found.Length > 0 && l.Name.Split(',')[0] == lookup.Name.Split(',')[0])) {
					// Type.GetType("X, Main") ?? AccessTools.TypeByName("X")
				} else if(lookup.Plugin != null && analysis.Refs.FindPlugin(lookup.Plugin) == null) {
					if(!absentMods.TryGetValue(lookup.Plugin, out var sites))
						absentMods[lookup.Plugin] = sites = [];
					sites.Add($"{lookup.Name}  [{lookup.Site}]");
				} else {
					ReportMissing(lookup, lookups);
				}
			}
		}

		foreach(var (mod, sites) in absentMods)
			report.Notes.Add(new("Optional mods that are not in the references", $"{mod}, not checked: {Format.List(sites)}"));
		if(interpreter.UnresolvedSites.Any())
			report.CheckByHand.Add(new(group, $"names or types only known at runtime in {Format.List(interpreter.UnresolvedSites, 8)}"));
	}

	/// <summary>Did this work in the baseline version, and nothing replaces it?</summary>
	bool IsRegression(Lookup lookup, List<Lookup> others) => analysis.Baseline is { } before && before.Lookups.GetValueOrDefault(lookup.Kind + lookup.Target)
		&& !others.Any(l => l.Kind == lookup.Kind && l.On == lookup.On && l.Found.Length > 0 && !before.Lookups.GetValueOrDefault(l.Kind + l.Target));

	void ReportMissing(Lookup lookup, List<Lookup> others) {
		var candidates = lookup.On?.Definition is { } type
			? type.SelfAndBases().SelectMany(t => t.Fields.Cast<IMemberDefinition>().Concat(t.Methods).Concat(t.Properties))
				.Where(m => lookup.Problem == null && lookup.Name.Split('/').Any(n => Similarity.Score(m.Name, n) > 0)).Select(m => Format.Short((MemberReference)m))
			: analysis.Refs.SimilarTypes(lookup.Name).Select(t => t.FullName);

		var text = $"{lookup.Kind.ToString().ToLowerInvariant()} {lookup.Target} {lookup.Problem ?? "does not exist" + Format.MaybeNow(candidates)}";
		var undecidable = lookup.Problem?.StartsWith("cannot") == true;
		var ambiguous = lookup.Found.Length > 1;

		// Being ambiguous throws. Finding nothing returns null, which is only certain to be a problem when nobody looks at it
		var broken = !undecidable && lookup.On is not { Exact: false } && (ambiguous || lookup.Use == ResultUse.Used);
		if(!undecidable && IsRegression(lookup, others)) {
			broken = true;
			text += $". It did in {analysis.Baseline!.Refs.Version}";
		} else if(!broken && !undecidable)
			text += lookup.Use == ResultUse.Checked ? ", but the code expects that this can happen" : ", see what the code does without it";

		(broken ? report.Broken : report.CheckByHand).Add(new(group, $"{text}  [{lookup.Site}]"));
	}
}
