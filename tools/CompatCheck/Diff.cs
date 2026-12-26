using Mono.Cecil;

namespace CompatCheck;

sealed record Change(string Kind, string Subject, string Text, string[] UsedBy);

/// <summary>What happened between two versions to the types and members the mod uses. Starts from what it uses in the old one</summary>
sealed class Diff {
	readonly Analysis old;
	readonly Analysis @new;
	readonly SortedDictionary<string, List<string>> otherChanges = new(StringComparer.Ordinal);

	public List<Change> Changes { get; } = [];
	int unchanged;

	public Diff(Analysis old, Analysis @new) {
		this.old = old;
		this.@new = @new;

		var uses = old.Uses.Values.Where(u => !IsFramework(u.Definition as TypeDefinition ?? u.Definition.DeclaringType)).ToList();
		foreach(var use in uses.Where(u => u.Definition is TypeDefinition).OrderBy(u => u.Definition.FullName, StringComparer.Ordinal))
			CompareType((TypeDefinition)use.Definition, use);
		foreach(var use in uses.Where(u => u.Definition is not TypeDefinition).OrderBy(u => u.Definition.FullName, StringComparer.Ordinal))
			CompareMember(use);
	}

	static bool IsFramework(TypeDefinition type) => Format.Assembly(type) is var name
		&& (name is "mscorlib" or "netstandard" or "System" || name.StartsWith("System.") || name.StartsWith("Microsoft."));

	TypeDefinition? Counterpart(TypeDefinition type) => @new.Refs.FindType(type.FullName, Format.Assembly(type));

	void Add(string kind, string subject, string text, Analysis.Use use) => Changes.Add(new(kind, subject, text, [.. use.Sites]));

	void CompareType(TypeDefinition a, Analysis.Use use) {
		if(Counterpart(a) is not { } b) {
			// Mods that are not installed for one of the versions
			if(@new.Refs.Find(Format.Assembly(a)) == null)
				Add("removed", a.FullName, $"{Format.Assembly(a)}.dll does not exist", use);
			else
				Add("removed", a.FullName, Format.MaybeNow(@new.Refs.SimilarTypes(a.FullName, old.Refs).Select(t => t.FullName)).TrimStart(',', ' '), use);
			return;
		}

		var changes = new List<string>();
		if(Format.Assembly(a) != Format.Assembly(b))
			changes.Add($"moved from {Format.Assembly(a)} to {Format.Assembly(b)}");
		if(a.BaseType?.FullName != b.BaseType?.FullName)
			changes.Add($"base class {Name(a.BaseType)} -> {Name(b.BaseType)}");
		if(a.IsAbstract != b.IsAbstract)
			changes.Add(b.IsAbstract ? "became abstract or static" : "is not abstract or static anymore");
		var lostInterfaces = a.Interfaces.Select(i => i.InterfaceType).ExceptBy(b.Interfaces.Select(i => i.InterfaceType.FullName), i => i.FullName).ToList();
		if(lostInterfaces.Count > 0)
			changes.Add($"does not implement {Format.List(lostInterfaces.Select(Format.Type))} anymore");
		// Enum values get compiled into the mod, so nothing else would ever complain about these
		if(a.IsEnum && b.IsEnum) {
			foreach(var value in a.Fields.Where(f => f.IsStatic)) {
				var other = b.Fields.FirstOrDefault(f => f.Name == value.Name);
				if(other == null || !Equals(other.Constant, value.Constant))
					changes.Add($"{value.Name} = {value.Constant} -> {other?.Constant ?? "gone"}");
			}
		}

		if(changes.Count > 0)
			Add("changed", a.FullName, string.Join("; ", changes), use);
		else
			unchanged++;

		var before = Members(a).ToHashSet();
		var after = Members(b).ToHashSet();
		var other_ = before.Except(after).Order(StringComparer.Ordinal).Select(x => "- " + x)
			.Concat(after.Except(before).Order(StringComparer.Ordinal).Select(x => "+ " + x)).ToList();
		if(other_.Count > 0)
			otherChanges[a.FullName] = other_;
	}

	static string Name(TypeReference? type) => type == null ? "none" : Format.Type(type);

	static IEnumerable<string> Members(TypeDefinition type) =>
		type.Fields.Select(f => Format.Short(f)).Concat(type.Methods.Select(m => Format.Short(m, true))).Where(x => !x.StartsWith('<'));

	void CompareMember(Analysis.Use use) {
		var a = (MemberReference)use.Definition;
		if(Counterpart(use.Definition.DeclaringType) is not { } type)
			return; // Reported with the type

		var sameName = type.SelfAndBases().SelectMany(t => MembersLike(t, a)).Where(m => m.Name == a.Name).ToList();
		var b = sameName.FirstOrDefault(m => Signature(m) == Signature(a));
		var subject = Format.Member(a, use.IsPatchTarget);

		if(b == null) {
			if(sameName.Count > 0) {
				Add("signature", subject, "now " + Format.List(sameName.Select(m => Format.Short(m, use.IsPatchTarget)), 5), use);
				return;
			}

			// Something new that looks the same apart from the name, or has a similar name
			var oldNames = use.Definition.DeclaringType.Fields.Select(f => f.Name).Concat(use.Definition.DeclaringType.Methods.Select(m => m.Name)).ToHashSet();
			var added = MembersLike(type, a).Where(m => !oldNames.Contains(m.Name) && !m.Name.StartsWith('<')).ToList();
			var similar = added.Where(m => Similarity.Score(m.Name, a.Name) > 0).ToList();
			if(similar.Count == 0)
				similar = added.Where(m => Signature(m) == Signature(a) && a is not MethodReference { Parameters.Count: 0 }).ToList();
			Add("removed", subject, Format.MaybeNow(similar.Select(m => Format.Short(m))).TrimStart(',', ' '), use);
			return;
		}

		var changes = new List<string>();
		if(IsStatic(a) != IsStatic(b))
			changes.Add(IsStatic(b) ? "became static" : "is not static anymore");
		if(use.IsPatchTarget) {
			var (oldMethod, newMethod) = ((MethodDefinition)a, (MethodDefinition)b);
			if(!oldMethod.Parameters.Select(p => p.Name).SequenceEqual(newMethod.Parameters.Select(p => p.Name)))
				changes.Add($"parameter names changed: {Format.Short(newMethod, true)}");
			if(newMethod.DeclaringType.FullName != oldMethod.DeclaringType.FullName)
				changes.Add($"moved to base class {Format.Type(newMethod.DeclaringType)}");
			var (before, after) = (Overloads(oldMethod), Overloads(newMethod));
			if(before != after)
				changes.Add($"has {after} overloads instead of {before}");
			if(newMethod.IsAbstract && !oldMethod.IsAbstract)
				changes.Add("became abstract");
		}

		if(changes.Count > 0)
			Add("changed", subject, string.Join("; ", changes), use);
		else
			unchanged++;
	}

	static int Overloads(MethodDefinition method) => method.DeclaringType.Methods.Count(m => m.Name == method.Name);

	static IEnumerable<MemberReference> MembersLike(TypeDefinition type, MemberReference member) => member switch {
		MethodReference => type.Methods,
		FieldReference => type.Fields,
		_ => type.Properties
	};

	/// <summary>Types only, without the name and the declaring class</summary>
	static string Signature(MemberReference member) => member switch {
		MethodReference m => $"{m.ReturnType.FullName}({string.Join(",", m.Parameters.Select(p => p.ParameterType.FullName))})",
		FieldReference f => f.FieldType.FullName,
		PropertyReference p => p.PropertyType.FullName,
		_ => ""
	};

	static bool IsStatic(MemberReference member) => member is MethodDefinition { IsStatic: true } or FieldDefinition { IsStatic: true };

	public void Print(bool full) {
		Console.WriteLine($"=== {old.Refs.Version} -> {@new.Refs.Version}: what happened to the things {old.Mod.Name} uses");

		foreach(var (kind, title) in new[] { ("removed", "REMOVED"), ("signature", "SIGNATURE CHANGED"), ("changed", "CHANGED") }) {
			var changes = Changes.Where(c => c.Kind == kind).ToList();
			if(changes.Count == 0)
				continue;
			Console.WriteLine($"{title} ({changes.Count})");
			foreach(var change in changes) {
				Console.WriteLine($"  - {change.Subject}  [{Format.List(change.UsedBy)}]");
				if(change.Text != "")
					Console.WriteLine($"      {change.Text}");
			}
		}

		if(full) {
			Console.WriteLine("ALL MEMBER CHANGES OF THE USED TYPES");
			foreach(var (type, changes) in otherChanges) {
				Console.WriteLine($"  {type}");
				foreach(var change in changes)
					Console.WriteLine($"    {change}");
			}
		} else if(otherChanges.Count > 0) {
			Console.WriteLine($"{otherChanges.Count} used types have changes, mostly to members the mod does not use (--full lists them)");
		}

		Console.WriteLine($"UNCHANGED: {unchanged} types and members");
		Console.WriteLine();
	}

	public object ToJson() => new { from = old.Refs.Version, to = @new.Refs.Version, changes = Changes, allMemberChanges = otherChanges, unchanged };
}
