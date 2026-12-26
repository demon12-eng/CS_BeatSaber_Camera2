using Mono.Cecil;
using Mono.Cecil.Cil;

namespace CompatCheck;

/// <summary>What the interpreter knows about a value</summary>
abstract record Value;
/// <param name="Static">Compile time type, if known</param>
sealed record Unknown(TypeReference? Static = null) : Value;
sealed record Null : Value;
/// <summary>Follows from something that does not exist in this version, which is reported where it was looked up</summary>
sealed record Nothing : Value;
/// <param name="Others">Set for an element of an array: It is each of them at some point. For lookups that means one has to exist</param>
sealed record Text(string Content, string[]? Others = null) : Value {
	public string[] All => [Content, .. Others ?? []];
}
sealed record ArrayValue(List<Value> Elements) : Value;
/// <summary>An object of a class of the mod</summary>
sealed record Instance(TypeReference Type, Dictionary<string, Value> Fields) : Value;
sealed record Number(int Content) : Value;
/// <summary>A System.Type</summary>
/// <param name="Definition">Null when the type does not exist in this version</param>
/// <param name="Exact">False for the type of some object, which could also be a derived one</param>
sealed record TypeValue(TypeDefinition? Definition, string Name, bool Exact = true) : Value;
/// <summary>The assembly (or metadata) of another mod</summary>
sealed record PluginValue(string Id) : Value;
/// <summary>The list of all mods</summary>
sealed record PluginList : Value;
sealed record AssemblyValue(AssemblyDefinition Assembly) : Value;
/// <summary>Some methods of a type, or one element of them</summary>
sealed record MethodsOf(TypeValue Type) : Value;
/// <summary>The name of one of those methods</summary>
sealed record NameOf(TypeValue Type) : Value;
sealed record Function(MethodDefinition Method, Value? Target = null) : Value;
sealed record TraverseValue(TypeValue Type) : Value;
/// <summary>The result of a reflection lookup</summary>
sealed record MemberValue(Lookup Lookup) : Value;

enum LookupKind { Type, Method, Property, PropertyGetter, PropertySetter, Field, Constructor }

/// <summary>What the code does with the result of a lookup, which decides how bad it is when it finds nothing</summary>
enum ResultUse { Checked, Stored, Used }

/// <summary>One place where something is looked up by name at runtime</summary>
sealed record Lookup(LookupKind Kind, TypeValue? On, string Name, IMemberDefinition[] Found, string? Problem, ResultUse Use, string? Plugin, Instruction At) {
	public string Site { get; set; } = "";
	public string Target => On == null ? Name : $"{(On.Definition != null ? Format.Type(On.Definition) : On.Name)}.{Name}";
}

/// <summary>A call to Harmony.Patch</summary>
sealed record ManualPatch(Value Original, List<(string Type, Value Method)> Patches, string Site);

/// <summary>
/// Follows types, names and reflection results through the IL of the mod, to learn what it looks up at runtime.
/// Every method is walked once from top to bottom. That is not a real execution, but reflection code is simple enough.
/// </summary>
sealed class Interpreter {
	const int MaxDepth = 6;

	readonly Analysis analysis;
	readonly Refs refs;
	/// <summary>Methods that use reflection, directly or through other methods of the mod</summary>
	public IEnumerable<MethodDefinition> UsingReflection => interesting;
	readonly HashSet<MethodDefinition> interesting = [];
	readonly Dictionary<string, Value> statics = [];
	readonly Stack<MethodDefinition> callStack = [];

	List<Lookup> lookups = [];
	HashSet<Instruction> unresolved = [];
	readonly HashSet<Instruction> resolved = [];
	readonly Dictionary<Instruction, string> everUnresolved = [];
	/// <summary>Methods with lookups that could not be worked out for any of their callers</summary>
	public IEnumerable<string> UnresolvedSites => everUnresolved.Where(x => !resolved.Contains(x.Key)).Select(x => x.Value).Distinct();

	void Unresolved(Instruction at) {
		unresolved.Add(at);
		everUnresolved[at] = callStack.Peek().SourceName();
	}

	public List<ManualPatch> ManualPatches { get; } = [];

	public Interpreter(Analysis analysis) {
		this.analysis = analysis;
		refs = analysis.Refs;
		FindInteresting();

		foreach(var constructor in analysis.Mod.GetTypes().SelectMany(t => t.Methods).Where(m => m.Name == ".cctor"))
			Collect(constructor);
	}

	/// <summary>Interprets a method and everything of the mod it calls</summary>
	public (List<Lookup> Lookups, bool HasUnresolved) Collect(MethodDefinition method) {
		lookups = [];
		unresolved = [];
		Run(method, null);


		return (lookups, unresolved.Except(lookups.Select(x => x.At)).Any());
	}

	/// <summary>Methods that use reflection, directly or through other methods. Only those have to be looked into</summary>
	void FindInteresting() {
		var callers = new Dictionary<MethodDefinition, List<MethodDefinition>>();
		var pending = new Queue<MethodDefinition>();

		foreach(var method in analysis.Mod.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody)) {
			foreach(var instruction in method.Body.Instructions) {
				if(instruction.Operand is not MethodReference called)
					continue;
				if(analysis.IsModType(called.DeclaringType)) {
					if(called.Resolve() is { } definition) {
						if(!callers.TryGetValue(definition, out var list))
							callers[definition] = list = [];
						list.Add(method);
					}
				} else if(called.DeclaringType.GetElementType().FullName is "System.Type" or "System.Reflection.Assembly" or
					"HarmonyLib.AccessTools" or "HarmonyLib.Traverse" or "HarmonyLib.Harmony" or "HarmonyLib.HarmonyMethod" or
					"IPA.Loader.PluginManager" or "IPA.Utilities.ReflectionUtil" or "IPA.Utilities.FieldAccessor`2" or
					"IPA.Utilities.PropertyAccessor`2" or "IPA.Utilities.MethodAccessor`2") {
					pending.Enqueue(method);
				}
			}
			if(method.StateMachine() is { } machine)
				foreach(var inner in machine.Methods)
					callers.TryAdd(inner, [method]);
		}

		while(pending.TryDequeue(out var method)) {
			if(interesting.Add(method) && callers.TryGetValue(method, out var list))
				list.ForEach(pending.Enqueue);
		}
	}

	Value Run(MethodDefinition method, List<Value>? arguments) {
		if(!method.HasBody || callStack.Count >= MaxDepth || callStack.Contains(method))
			return new Unknown(method.ReturnType);

		callStack.Push(method);
		var result = Interpret(method, arguments);
		// The body of an iterator only creates the state machine
		if(method.StateMachine()?.Methods.FirstOrDefault(m => m.Name == "MoveNext") is { } moveNext)
			Interpret(moveNext, [result]);
		callStack.Pop();
		return result;
	}

	static bool IsVague(Value value) => value is Unknown or Null or Nothing or TypeValue { Definition: null };

	/// <summary>Two paths meet, for example after ?? or ?. - keep the one we know more about</summary>
	static Value Best(Value a, Value b) => IsVague(a) && (!IsVague(b) || a is Null or Unknown { Static: null }) ? b : a;

	Value Interpret(MethodDefinition method, List<Value>? arguments) {
		var stack = new List<Value>();
		var locals = new Dictionary<int, Value>();
		var incoming = new Dictionary<Instruction, List<Value>>();
		var handlers = method.Body.ExceptionHandlers.Where(h => h.HandlerType is ExceptionHandlerType.Catch or ExceptionHandlerType.Filter)
			.SelectMany(h => new[] { h.HandlerStart, h.FilterStart }).ToHashSet();
		var reachable = true;
		Value? result = null;

		Value Pop() {
			if(stack.Count == 0)
				return new Unknown();
			var value = stack[^1];
			stack.RemoveAt(stack.Count - 1);
			return value;
		}

		List<Value> PopMany(int count) {
			var values = new List<Value>();
			while(count-- > 0)
				values.Insert(0, Pop());
			return values;
		}

		void Jump(Instruction target) {
			if(target.Offset > 0)
				incoming.TryAdd(target, [.. stack]);
		}

		foreach(var instruction in method.Body.Instructions) {
			if(incoming.TryGetValue(instruction, out var other)) {
				if(!reachable || other.Count != stack.Count)
					stack = [.. other];
				else
					stack = stack.Zip(other, (a, b) => Best(b, a)).ToList();
			} else if(!reachable) {
				stack.Clear();
				if(handlers.Contains(instruction))
					stack.Add(new Unknown());
			}
			reachable = true;

			switch(instruction.OpCode.Code) {
				case Code.Nop or Code.Volatile or Code.Constrained or Code.Readonly or Code.Unaligned or Code.Tail:
					break;
				case Code.Ldstr:
					stack.Add(new Text((string)instruction.Operand));
					break;
				case Code.Ldnull:
					stack.Add(new Null());
					break;
				case >= Code.Ldc_I4_M1 and <= Code.Ldc_I4_8:
					stack.Add(new Number(instruction.OpCode.Code - Code.Ldc_I4_0));
					break;
				case Code.Ldc_I4 or Code.Ldc_I4_S:
					stack.Add(new Number(Convert.ToInt32(instruction.Operand)));
					break;
				case Code.Ldtoken:
					stack.Add(instruction.Operand is TypeReference { IsGenericParameter: false } token ? ToType(token) : new Unknown());
					break;
				case Code.Dup:
					stack.Add(stack.Count > 0 ? stack[^1] : new Unknown());
					break;
				case Code.Castclass or Code.Isinst or Code.Box or Code.Unbox_Any: {
						var value = Pop();
						stack.Add(value is Unknown ? new Unknown((TypeReference)instruction.Operand) : value);
						break;
					}
				case >= Code.Ldarg_0 and <= Code.Ldarg_3 or Code.Ldarg or Code.Ldarg_S or Code.Ldarga or Code.Ldarga_S: {
						// Counted with "this" if there is one
						var index = instruction.Operand is ParameterDefinition p ? p.Index + (method.HasThis ? 1 : 0) : instruction.OpCode.Code - Code.Ldarg_0;
						var type = method.HasThis ? index == 0 ? method.DeclaringType : method.Parameters[index - 1].ParameterType : method.Parameters[index].ParameterType;
						// What the caller has can be more specific than the parameter
						stack.Add(arguments != null && index < arguments.Count && arguments[index] is not Unknown { Static: null } ? arguments[index] : new Unknown(type));
						break;
					}
				case >= Code.Ldloc_0 and <= Code.Ldloc_3 or Code.Ldloc or Code.Ldloc_S or Code.Ldloca or Code.Ldloca_S: {
						var index = instruction.Operand is VariableDefinition v ? v.Index : instruction.OpCode.Code - Code.Ldloc_0;
						stack.Add(locals.GetValueOrDefault(index) ?? new Unknown(method.Body.Variables[index].VariableType));
						break;
					}
				case >= Code.Stloc_0 and <= Code.Stloc_3 or Code.Stloc or Code.Stloc_S: {
						var index = instruction.Operand is VariableDefinition v ? v.Index : instruction.OpCode.Code - Code.Stloc_0;
						if(Pop() is not Unknown { Static: null } and var value)
							locals[index] = value is Unknown ? new Unknown(method.Body.Variables[index].VariableType) : value;
						break;
					}
				case Code.Ldsfld or Code.Ldfld or Code.Ldsflda or Code.Ldflda: {
						var fields = instruction.OpCode.Code is Code.Ldfld or Code.Ldflda && Pop() is Instance o ? o.Fields : statics;
						var field = (FieldReference)instruction.Operand;
						stack.Add(fields.GetValueOrDefault(field.FullName)
							// Iterators copy their parameters from <>3__name to name
							?? fields.GetValueOrDefault(field.FullName.Replace("::", "::<>3__"))
							?? new Unknown(field.FieldType));
						break;
					}
				case Code.Stsfld or Code.Stfld: {
						var value = Pop();
						var fields = instruction.OpCode.Code == Code.Stfld && Pop() is Instance o ? o.Fields : statics;
						if(value is not (Unknown or Null))
							fields[((FieldReference)instruction.Operand).FullName] = value;
						break;
					}
				case Code.Ldftn or Code.Ldvirtftn: {
						if(instruction.OpCode.Code == Code.Ldvirtftn)
							Pop();
						if(analysis.IsModType(((MethodReference)instruction.Operand).DeclaringType) && ((MethodReference)instruction.Operand).Resolve() is { } function)
							stack.Add(new Function(function));
						else
							stack.Add(new Unknown());
						break;
					}
				case Code.Newobj: {
						var constructor = (MethodReference)instruction.Operand;
						var values = PopMany(constructor.Parameters.Count);
						stack.Add(Create(constructor, values));
						break;
					}
				case Code.Newarr:
					Pop();
					stack.Add(new ArrayValue([]));
					break;
				case Code.Stelem_Ref: {
						var value = Pop();
						Pop();
						if(Pop() is ArrayValue array)
							array.Elements.Add(value);
						break;
					}
				case Code.Ldelem_Ref: {
						Pop();
						var texts = Pop() is ArrayValue array ? array.Elements.OfType<Text>().Select(t => t.Content).ToArray() : [];
						stack.Add(texts.Length > 0 ? new Text(texts[0], texts[1..]) : new Unknown());
						break;
					}
				case Code.Call or Code.Callvirt: {
						var called = (MethodReference)instruction.Operand;
						var values = PopMany(called.Parameters.Count + (called.HasThis ? 1 : 0));
						var value = Call(called, values, instruction, method);
						if(called.ReturnType.FullName != "System.Void")
							stack.Add(value);
						break;
					}
				case Code.Br or Code.Br_S:
					Jump((Instruction)instruction.Operand);
					reachable = false;
					break;
				case Code.Leave or Code.Leave_S:
					stack.Clear();
					Jump((Instruction)instruction.Operand);
					reachable = false;
					break;
				case Code.Ret:
					if(stack.Count > 0)
						result = result == null ? Pop() : Best(result, Pop());
					reachable = false;
					break;
				case Code.Throw or Code.Rethrow or Code.Endfinally or Code.Endfilter:
					reachable = false;
					break;
				case Code.Switch:
					Pop();
					foreach(var target in (Instruction[])instruction.Operand)
						Jump(target);
					break;
				default: {
						PopMany(PopCount(instruction.OpCode.StackBehaviourPop));
						if(instruction.Operand is Instruction target)
							Jump(target);
						if(instruction.OpCode.StackBehaviourPush != StackBehaviour.Push0)
							stack.Add(new Unknown());
						break;
					}
			}
		}

		return result ?? new Unknown(method.ReturnType);
	}

	Value Create(MethodReference constructor, List<Value> values) {
		if(constructor.DeclaringType.FullName == "HarmonyLib.HarmonyMethod")
			return HarmonyMethod(values);

		// A delegate. Nobody might call it in a way we understand, so look at it here already
		if(values is [var target, Function function]) {
			function = function with { Target = target };
			if(interesting.Contains(function.Method))
				Call(function);
			return function;
		}

		if(!analysis.IsModType(constructor.DeclaringType))
			return values.OfType<Function>().FirstOrDefault() as Value ?? new Unknown(constructor.DeclaringType); // Lazy<T>

		var instance = new Instance(constructor.DeclaringType, []);
		if(constructor.Resolve() is { } definition && (interesting.Contains(definition) || values.Any(v => !IsVague(v) && v is not Number)))
			Run(definition, [instance, .. values]);
		return instance;
	}

	Value Call(Function function, params Value[] arguments) =>
		Run(function.Method, function.Method.HasThis ? [function.Target ?? new Unknown(), .. arguments] : [.. arguments]);

	static int PopCount(StackBehaviour behaviour) => behaviour switch {
		StackBehaviour.Pop0 => 0,
		StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
		StackBehaviour.Popi_popi_popi or StackBehaviour.Popref_popi_popi or StackBehaviour.Popref_popi_popi8 or
			StackBehaviour.Popref_popi_popr4 or StackBehaviour.Popref_popi_popr8 or StackBehaviour.Popref_popi_popref => 3,
		_ => 2
	};

	static TypeValue ToType(TypeReference type, bool exact = true) => new(type.Resolve(), type.FullName, exact);

	Value Call(MethodReference called, List<Value> values, Instruction at, MethodDefinition caller) {
		var type = called.DeclaringType.GetElementType().FullName;
		var name = called.Name;
		var first = values.FirstOrDefault();
		var unknown = new Unknown(called.ReturnType);

		if(analysis.IsModType(called.DeclaringType)) {
			var definition = called.Resolve();
			return definition != null && interesting.Contains(definition) ? Run(definition, values) : unknown;
		}
		if(first is Nothing)
			return first;

		switch(type) {
			case "System.Type" when name == "GetTypeFromHandle":
			case "System.Reflection.IntrospectionExtensions":
				return first!;

			case "System.Object" when name == "GetType":
				return first is Unknown { Static: { IsGenericParameter: false } s } && s.FullName != "System.Object" ? ToType(s, false) : unknown;

			case "IPA.Loader.PluginManager" when name is "get_EnabledPlugins" or "get_AllPlugins":
				return new PluginList();

			case "IPA.Loader.PluginManager" when values.OfType<Text>().FirstOrDefault() is { } id:
				return new PluginValue(id.Content);

			case "IPA.Loader.PluginMetadata" when name == "get_Assembly":
				return first!;

			case "System.Type" when name == "get_Assembly" && first is TypeValue { Definition: { } d }:
				return new AssemblyValue(d.Module.Assembly);

			case "System.Type" when name == "GetType":
			case "System.Reflection.Assembly" when name == "GetType":
			case "HarmonyLib.AccessTools" when name == "TypeByName":
				return FindType(values, at, caller);

			case "System.Type" when name is "GetMethods" or "GetRuntimeMethods":
			case "HarmonyLib.AccessTools" when name == "GetDeclaredMethods":
				return first is TypeValue t ? new MethodsOf(t) : unknown;

			case "HarmonyLib.AccessTools" when name == "FirstMethod" && first is TypeValue on && values[1] is Function predicate: {
					var before = lookups.Count;
					Call(predicate, new MethodsOf(on));
					return lookups.Count > before ? new MemberValue(lookups[^1]) : unknown;
				}

			case "System.Type" when KindOf(name, "Get") is { } kind:
				return FindMember(kind, first, values.Skip(1).ToList(), at, caller, name, called);

			case "HarmonyLib.AccessTools" when KindOf(name.Replace("Declared", ""), "") is { } kind:
				return FindMember(kind, first, values.Skip(1).ToList(), at, caller, name, called);

			case "HarmonyLib.AccessTools" when name is "FieldRefAccess" or "StaticFieldRefAccess" && called is GenericInstanceMethod g && first is Text:
				return FindMember(LookupKind.Field, ToType(g.GenericArguments[0]), values, at, caller, name, called);

			case "HarmonyLib.Traverse" when name == "Create":
				return first switch {
					TypeValue created => new TraverseValue(created),
					Unknown { Static: { IsGenericParameter: false } o } when o.FullName != "System.Object" => new TraverseValue(ToType(o, false)),
					_ => unknown
				};

			case "HarmonyLib.Traverse" when KindOf(name, "") is { } kind: {
					var found = FindMember(kind, (first as TraverseValue)?.Type, values.Skip(1).ToList(), at, caller, name, called);
					var memberType = found is MemberValue m ? TypeOf(m.Lookup) : null;
					return memberType != null ? new TraverseValue(ToType(memberType, false)) : unknown;
				}

			case "IPA.Utilities.FieldAccessor`2" or "IPA.Utilities.PropertyAccessor`2" or "IPA.Utilities.MethodAccessor`2"
				when values.OfType<Text>().FirstOrDefault() is { } member && called.DeclaringType is GenericInstanceType g: {
					var kind = type.Contains("Field") ? LookupKind.Field : type.Contains("Property") ? LookupKind.Property : LookupKind.Method;
					return FindMember(kind, ToType(g.GenericArguments[0]), [member], at, caller, name, called);
				}

			case "IPA.Utilities.ReflectionUtil" when called is GenericInstanceMethod g && values.OfType<Text>().FirstOrDefault() is { } member: {
					// The type is the generic argument that the first parameter has
					var on = g.ElementMethod.Parameters[0].ParameterType is GenericParameter p ? ToType(g.GenericArguments[p.Position]) : first;
					return FindMember(name.Contains("Field") ? LookupKind.Field : name.Contains("Property") ? LookupKind.Property : LookupKind.Method,
						on, [member], at, caller, name, called);
				}

			case "System.Reflection.MemberInfo" when name == "get_Name" && first is MethodsOf m:
				return new NameOf(m.Type);

			// Types of a found member
			case "System.Reflection.MethodInfo" when name == "get_ReturnType" && first is MemberValue m:
				return TypeOf(m.Lookup) is { } returned ? ToType(returned) : new Nothing();
			case "System.Reflection.FieldInfo" or "System.Reflection.PropertyInfo" when name is "get_FieldType" or "get_PropertyType" && first is MemberValue m:
				return TypeOf(m.Lookup) is { } held ? ToType(held) : new Nothing();

			case "System.String" when name == "Concat" && values.Count > 0 && values.All(v => v is Text { Others: null }):
				return new Text(string.Concat(values.Cast<Text>().Select(t => t.Content)));

			case "System.String" when name is "op_Equality" or "Equals" or "StartsWith" or "EndsWith" or "Contains"
				&& values.OfType<NameOf>().FirstOrDefault() is { } compared && values.OfType<Text>().FirstOrDefault() is { } text: {
					FindMethodsByName(compared.Type, text.Content, name, at);
					return unknown;
				}

			case "HarmonyLib.Harmony" when name == "Patch":
				AddManualPatch(called, values, caller);
				return unknown;
		}

		// Where(), ToList(), GetEnumerator(), Current, MakeGenericMethod() and so on
		if(values.OfType<MethodsOf>().FirstOrDefault() is { } methods) {
			foreach(var function in values.OfType<Function>())
				Call(function, methods);
			return called.ReturnType.FullName is "System.Boolean" or "System.Int32" ? unknown : methods;
		}
		// plugins.FirstOrDefault(x => x.Id == "Mod"), the name is in the lambda or captured by it
		if(first is PluginList) {
			var id = values.OfType<Function>().Select(f => (f.Target as Instance)?.Fields.Values.OfType<Text>().FirstOrDefault()?.Content
				?? f.Method.Body.Instructions.Select(i => i.Operand).OfType<string>().FirstOrDefault()).FirstOrDefault();
			return called.ReturnType.FullName == "System.Boolean" ? unknown : id != null ? new PluginValue(id) : first;
		}
		// Lazy<T>.Value and the like
		return first is MemberValue && called.ReturnType.Name is "MethodInfo" or "MethodBase" ? first! : unknown;
	}

	static TypeReference? TypeOf(Lookup lookup) => lookup.Found.FirstOrDefault() switch {
		FieldDefinition f => f.FieldType,
		PropertyDefinition p => p.PropertyType,
		MethodDefinition m => m.ReturnType,
		_ => null
	};

	static LookupKind? KindOf(string name, string prefix) => name == prefix + "Method" ? LookupKind.Method
		: name == prefix + "Field" ? LookupKind.Field
		: name == prefix + "Property" ? LookupKind.Property
		: name == prefix + "PropertyGetter" ? LookupKind.PropertyGetter
		: name == prefix + "PropertySetter" ? LookupKind.PropertySetter
		: null;

	Value FindType(List<Value> values, Instruction at, MethodDefinition caller) {
		if(values.OfType<Text>().FirstOrDefault()?.Content is not { } name) {
			// Type.GetType(string) but also object.GetType() end up here
			if(values.Count > 0)
				Unresolved(at);
			return new Unknown();
		}

		var plugin = values.OfType<PluginValue>().FirstOrDefault()?.Id;
		var found = plugin != null ? refs.FindPlugin(plugin)?.MainModule.GetType(name.Replace('+', '/'))
			: values.OfType<AssemblyValue>().FirstOrDefault() is { } a ? a.Assembly.MainModule.GetType(name.Replace('+', '/'))
			: FindTypeByName(name);

		Add(new(LookupKind.Type, null, name, found != null ? [found] : [], null, UseOf(at, caller), plugin, at));
		return new TypeValue(found, name);
	}

	TypeDefinition? FindTypeByName(string name) {
		// With an assembly it is only searched there
		if(name.Split(',') is [var type, var assembly, ..])
			return refs.Find(assembly.Trim())?.MainModule.GetType(type.Trim().Replace('+', '/'));
		return refs.FindType(name) ?? analysis.Mod.GetType(name);
	}

	Value FindMember(LookupKind kind, Value? on, List<Value> values, Instruction at, MethodDefinition caller, string api, MethodReference called) {
		var names = values.OfType<Text>().FirstOrDefault()?.All;

		if(on is Nothing)
			return on;
		// AccessTools.Method("Type:Method")
		if(on is Text { Content: var combined } && combined.Contains(':')) {
			var parts = combined.Split(':');
			on = FindType([new Text(parts[0])], at, caller);
			names = [parts[1]];
		}

		if(on is not TypeValue type || names == null) {
			Unresolved(at);
			return new Unknown();
		}
		if(type.Definition == null) // Already reported as a missing type
			return new Nothing();

		var harmony = called.DeclaringType.Name != "Type";
		var flags = harmony ? null : values.OfType<Number>().FirstOrDefault()?.Content;
		var types = api.StartsWith("Declared") ? [type.Definition] : type.Definition.SelfAndBases();
		var all = types.SelectMany(t => Members(t, kind)).Where(m => names.Contains(m.Name)).ToList();
		// It is a MonoBehaviour or so, that says nothing about what it really is
		if(all.Count == 0 && !type.Exact && Format.Assembly(type.Definition) == "UnityEngine.CoreModule") {
			Unresolved(at);
			return new Unknown();
		}
		// Without flags System.Type only finds public members, and private ones of base classes never
		var found = harmony ? all : all.Where(m => FitsFlags(m, flags ?? 0x1C) && (!IsPrivate(m) || m.DeclaringType == type.Definition)).ToList();

		string? problem = null;
		if(found.Count == 0 && all.Count > 0)
			problem = "exists, but not with those BindingFlags";
		else if(kind == LookupKind.Method && found.Count(m => m.DeclaringType == found[0].DeclaringType && m.Name == found[0].Name) is > 1 and var overloads && !HasTypeList(called, values))
			problem = $"has {overloads} overloads, so the lookup is ambiguous";
		else if(found.Count == 0 && !type.Definition.HierarchyIsComplete())
			problem = "cannot be checked, a base class is in a missing assembly";

		var lookup = new Lookup(kind, type, string.Join("/", names), problem == null || found.Count > 1 ? [.. found] : [], problem, UseOf(at, caller), null, at);
		Add(lookup);
		return new MemberValue(lookup);
	}

	void FindMethodsByName(TypeValue type, string text, string comparison, Instruction at) {
		if(type.Definition == null)
			return;

		var found = type.Definition.Methods.Where(m => comparison switch {
			"StartsWith" => m.Name.StartsWith(text),
			"EndsWith" => m.Name.EndsWith(text),
			"Contains" => m.Name.Contains(text),
			_ => m.Name == text
		});
		Add(new(LookupKind.Method, type, text, [.. found], null, ResultUse.Checked, null, at));
	}

	/// <summary>Keeps the newest lookup last, FirstMethod relies on it</summary>
	void Add(Lookup lookup) {
		lookups.RemoveAll(x => x.At == lookup.At && x.Name == lookup.Name && x.On?.Name == lookup.On?.Name);
		lookups.Add(lookup);
		resolved.Add(lookup.At);

		// A helper method that gets the name passed says nothing on its own
		var (inside, start) = (callStack.Peek(), callStack.Last());
		var isNameInside = inside.Body.Instructions.Any(i => i.Operand is string s && lookup.Name.Contains(s));
		lookup.Site = inside.SourceName() + (isNameInside || inside == start ? "" : $" called by {start.SourceName()}");
	}

	static bool HasTypeList(MethodReference called, List<Value> values) {
		var offset = called.Parameters.Count - values.Count;
		return called.Parameters.Where((p, i) => p.ParameterType.FullName == "System.Type[]" && i >= offset && values[i - offset] is not Null).Any();
	}

	static IEnumerable<IMemberDefinition> Members(TypeDefinition type, LookupKind kind) => kind switch {
		LookupKind.Field => type.Fields,
		LookupKind.Property => type.Properties,
		LookupKind.PropertyGetter => type.Properties.Where(p => p.GetMethod != null),
		LookupKind.PropertySetter => type.Properties.Where(p => p.SetMethod != null),
		_ => type.Methods
	};

	static bool IsPrivate(IMemberDefinition member) => member switch {
		MethodDefinition m => m.IsPrivate,
		FieldDefinition f => f.IsPrivate,
		PropertyDefinition p => (p.GetMethod?.IsPrivate ?? true) && (p.SetMethod?.IsPrivate ?? true),
		_ => false
	};

	static bool FitsFlags(IMemberDefinition member, int flags) {
		var (isPublic, isStatic) = member switch {
			MethodDefinition m => (m.IsPublic, m.IsStatic),
			FieldDefinition f => (f.IsPublic, f.IsStatic),
			PropertyDefinition p => (p.GetMethod?.IsPublic == true || p.SetMethod?.IsPublic == true, (p.GetMethod ?? p.SetMethod)?.IsStatic == true),
			_ => (true, false)
		};
		return (flags & (isPublic ? 0x10 : 0x20)) != 0 && (flags & (isStatic ? 0x8 : 0x4)) != 0;
	}

	static ResultUse UseOf(Instruction at, MethodDefinition method) {
		// Expected to fail
		if(method.Body.ExceptionHandlers.Any(h => h.HandlerType == ExceptionHandlerType.Catch && at.Offset >= h.TryStart.Offset && at.Offset < h.TryEnd.Offset))
			return ResultUse.Checked;

		var next = at.Next;
		while(next?.OpCode.Code is Code.Nop or Code.Castclass)
			next = next.Next;

		return next?.OpCode.Code switch {
			Code.Dup or Code.Brtrue or Code.Brtrue_S or Code.Brfalse or Code.Brfalse_S or Code.Ldnull or Code.Isinst or Code.Pop => ResultUse.Checked,
			Code.Stfld or Code.Stsfld or Code.Ret or (>= Code.Stloc_0 and <= Code.Stloc_3) or Code.Stloc or Code.Stloc_S => ResultUse.Stored,
			_ => ResultUse.Used
		};
	}

	/// <summary>new HarmonyMethod(typeof(Type), "Method") or new HarmonyMethod(methodInfo)</summary>
	static Value HarmonyMethod(List<Value> values) {
		if(values.FirstOrDefault() is TypeValue { Definition: { } type } && values.OfType<Text>().FirstOrDefault() is { } name) {
			var method = type.Methods.FirstOrDefault(m => m.Name == name.Content);
			return method != null ? new Function(method) : new Unknown();
		}
		return values.FirstOrDefault() ?? new Unknown();
	}

	void AddManualPatch(MethodReference called, List<Value> values, MethodDefinition caller) {
		// Parameter names (prefix, postfix, ...) are not part of a reference
		var names = called.Resolve()?.Parameters.Select(p => p.Name).ToList();
		var patches = called.Parameters.Select((_, i) => (names?[i] ?? "patch", values[i + 1])).Skip(1).Where(x => x.Item2 is not Null).ToList();

		ManualPatches.RemoveAll(p => p.Site == caller.SourceName() && p.Original == values[1]);
		ManualPatches.Add(new(values[1], patches, caller.SourceName()));
	}
}
