using Mono.Cecil;

namespace CompatCheck;

/// <summary>Helpers around Cecil. A nullable bool means "cannot tell" when null, because an assembly is missing.</summary>
static class Metadata {
	public static IEnumerable<TypeDefinition> SelfAndBases(this TypeDefinition type) {
		for(var t = type; t != null; t = t.BaseType?.Resolve())
			yield return t;
	}

	/// <summary>False if a base type is missing, in which case a member not being found proves nothing</summary>
	public static bool HierarchyIsComplete(this TypeDefinition type) => type.SelfAndBases().Last().BaseType == null;

	public static TypeReference WithoutRef(this TypeReference type) => type switch {
		ByReferenceType r => r.ElementType.WithoutRef(),
		IModifierType m => m.ElementType.WithoutRef(),
		_ => type
	};

	static TypeReference EnumToNumber(TypeReference type) =>
		!type.IsArray && type.Resolve() is { IsEnum: true } e ? e.Fields.First(f => !f.IsStatic).FieldType : type;

	/// <summary>Can a value of type source be used as target?</summary>
	public static bool? IsAssignable(TypeReference target, TypeReference source) {
		target = target.WithoutRef();
		source = source.WithoutRef();

		if(target.FullName == source.FullName || target.FullName == "System.Object")
			return true;
		if(target.ContainsGenericParameter || source.ContainsGenericParameter)
			return null;
		if(target is ArrayType targetArray && source is ArrayType sourceArray) {
			if(targetArray.Rank != sourceArray.Rank || sourceArray.ElementType.IsValueType)
				return false;
			return IsAssignable(targetArray.ElementType, sourceArray.ElementType);
		}
		if(target.IsArray)
			return false;
		if(EnumToNumber(target).FullName == EnumToNumber(source).FullName)
			return true;

		// Only the generic type itself is compared below, not the type arguments
		var name = target.GetElementType().FullName;
		var pending = new Queue<TypeReference>([source]);
		var complete = true;

		while(pending.TryDequeue(out var type)) {
			if(type.GetElementType().FullName == name)
				return true;
			if(type.IsArray)
				return name.StartsWith("System.") ? null : false;
			if(type.Resolve() is not { } definition) {
				complete = false;
				continue;
			}
			if(definition.BaseType != null)
				pending.Enqueue(definition.BaseType);
			foreach(var i in definition.Interfaces)
				pending.Enqueue(i.InterfaceType);
		}

		return complete ? false : null;
	}

	public static bool SameParameters(MethodReference a, MethodReference b) =>
		a.Parameters.Count == b.Parameters.Count &&
		a.Parameters.Zip(b.Parameters).All(p => p.First.ParameterType.FullName == p.Second.ParameterType.FullName);

	/// <summary>The hand written method that (possibly compiler generated) code belongs to</summary>
	public static string SourceName(this MethodDefinition method) {
		var name = method.Name;
		var type = method.DeclaringType;

		while(type.Name.StartsWith('<') && type.DeclaringType != null) {
			// Iterators: the type is called <Method>d__1. Lambdas: the method is called <Method>b__1
			if(name.IndexOf('>') < 2 || !name.StartsWith('<'))
				name = type.Name;
			type = type.DeclaringType;
		}

		if(name.StartsWith('<') && name.IndexOf('>') is > 1 and var end)
			name = name[1..end];

		return name == ".cctor" ? $"static fields of {Format.Type(type)}" : $"{Format.Type(type)}.{name}";
	}

	/// <summary>The class that holds the real body of an iterator or async method</summary>
	public static TypeDefinition? StateMachine(this MethodDefinition method) => method.CustomAttributes
		.Where(a => a.AttributeType.Name is "IteratorStateMachineAttribute" or "AsyncStateMachineAttribute")
		.Select(a => (a.ConstructorArguments[0].Value as TypeReference)?.Resolve())
		.FirstOrDefault();
}

static class Format {
	public static string Type(TypeReference type) => type switch {
		ByReferenceType r => "ref " + Type(r.ElementType),
		ArrayType a => $"{Type(a.ElementType)}[{new string(',', a.Rank - 1)}]",
		PointerType p => Type(p.ElementType) + "*",
		IModifierType m => Type(m.ElementType),
		GenericInstanceType g when g.ElementType.FullName == "System.Nullable`1" => Type(g.GenericArguments[0]) + "?",
		GenericInstanceType g => $"{Type(g.ElementType)}<{string.Join(", ", g.GenericArguments.Select(Type))}>",
		GenericParameter p => p.Name,
		_ => type.FullName switch {
			"System.Void" => "void", "System.Boolean" => "bool", "System.Int32" => "int", "System.UInt32" => "uint",
			"System.Int64" => "long", "System.Single" => "float", "System.Double" => "double", "System.String" => "string",
			"System.Object" => "object", "System.Byte" => "byte",
			_ => (type.DeclaringType != null ? Type(type.DeclaringType) + "." : "") + type.Name.Split('`')[0]
		}
	};

	/// <summary>Member with its types, but without the type that declares it</summary>
	public static string Short(MemberReference member, bool parameterNames = false) => member switch {
		MethodReference m => $"{(m.Name == ".ctor" ? "constructor" : m.Name)}({Parameters(m, parameterNames)}){(m.Name == ".ctor" ? "" : " : " + Type(m.ReturnType))}",
		FieldReference f => $"{f.Name} : {Type(f.FieldType)}",
		PropertyReference p => $"{p.Name} : {Type(p.PropertyType)}",
		_ => member.Name
	};

	static string Parameters(MethodReference method, bool names) =>
		string.Join(", ", method.Parameters.Select(p => Type(p.ParameterType) + (names ? " " + p.Name : "")));

	public static string Member(MemberReference member, bool parameterNames = false) =>
		$"{Type(member.DeclaringType)}.{Short(member, parameterNames)}";

	public static string Assembly(TypeReference type) => type.Scope switch {
		AssemblyNameReference a => a.Name,
		ModuleDefinition m => m.Assembly.Name.Name,
		_ => type.Scope?.Name ?? "?"
	};

	/// <summary>"a, b, c +4 more"</summary>
	public static string List(IEnumerable<string> items, int max = 3) {
		var all = items.Distinct().ToList();
		return string.Join(", ", all.Take(max)) + (all.Count > max ? $" +{all.Count - max} more" : "");
	}

	public static string MaybeNow(IEnumerable<string> candidates) =>
		List(candidates) is { Length: > 0 } list ? $", maybe now: {list}" : "";
}
