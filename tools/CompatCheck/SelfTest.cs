using System.Text.RegularExpressions;
using Mono.Cecil;

namespace CompatCheck;

/// <summary>
/// Proves that a clean result is not just the checker not looking: changes everything the mod uses, one kind of change
/// at a time and only in memory, and expects every single one of them to be reported.
/// </summary>
static class SelfTest {
	const string suffix = "_renamedBySelfTest";

	sealed record Expected(string Name, string Subject, bool MustBeBroken);

	public static bool Run(string mod, Refs refs) {
		var clean = new Analysis(mod, refs);
		var known = Findings(clean.Report).Select(f => f.Text).ToHashSet();
		var uses = clean.Uses.Values.Where(u => !Format.Assembly(u.Definition as TypeDefinition ?? u.Definition.DeclaringType).StartsWith("System")
			&& Format.Assembly(u.Definition as TypeDefinition ?? u.Definition.DeclaringType) is not ("mscorlib" or "netstandard")).ToList();
		var targets = uses.Where(u => u.IsPatchTarget).ToList();
		var success = true;

		bool Mentions(IEnumerable<Finding> findings, string text) =>
			findings.Any(f => !known.Contains(f.Text) && Regex.IsMatch(f.Text, $@"(?<!\w){Regex.Escape(text)}(?!\w)"));

		void Test(string name, IEnumerable<(Expected Expected, Action Break, Action Undo)> changes, bool oneByOne = false) {
			var all = changes.ToList();
			var missed = all.Chunk(oneByOne ? 1 : Math.Max(all.Count, 1)).SelectMany(batch => {
				foreach(var change in batch)
					change.Break();
				var report = new Analysis(mod, refs, clean).Report;
				foreach(var change in batch)
					change.Undo();

				return batch.Where(c => !Mentions(c.Expected.MustBeBroken ? report.Broken : Findings(report), c.Expected.Name));
			}).ToList();
			success &= missed.Count == 0;
			Console.WriteLine($"{(all.Count == 0 ? "none  " : missed.Count == 0 ? "ok    " : "FAILED")} {name}: {all.Count - missed.Count} of {all.Count} reported");
			foreach(var miss in missed)
				Console.WriteLine($"         not reported: {miss.Expected.Subject}");
		}

		Test("hooked method renamed", targets.Select(u => Rename(u.Definition, u.IsAttributeTarget)));

		Test("hooked method got an overload", targets.Where(u => u.IsAttributeTarget).Select(u => {
			var method = (MethodDefinition)u.Definition;
			var overload = new MethodDefinition(method.Name, method.Attributes, method.ReturnType);
			overload.Parameters.Add(new ParameterDefinition(method.DeclaringType));
			return (new Expected(method.Name, method.FullName, true),
				(Action)(() => method.DeclaringType.Methods.Add(overload)), (Action)(() => method.DeclaringType.Methods.Remove(overload)));
		}));

		var injectedFields = uses.Where(u => u.IsInjected).Select(u => (FieldDefinition)u.Definition).ToList();
		Test("injected ___field renamed", injectedFields.Select(f => Rename(f, true)));
		Test("injected ___field has another type", injectedFields.Select(f => {
			var type = f.FieldType;
			return (new Expected("___" + f.Name, f.FullName, true), (Action)(() => f.FieldType = f.Module.TypeSystem.Char), (Action)(() => f.FieldType = type));
		}));

		Test("injected parameter renamed", targets.SelectMany(u => u.InjectedParameters).Select(p => {
			var name = p.Name;
			return (new Expected(name, $"{name} of {((MethodDefinition)p.Method).FullName}", true), (Action)(() => p.Name += suffix), (Action)(() => p.Name = name));
		}));

		// A lookup can depend on what another one found, then only the first failure shows
		Test("looked up name renamed", uses.Where(u => u.IsLookedUp && u.Definition is not TypeDefinition).Select(u => Rename(u.Definition, true)), true);

		// Something of the same name in a base class can legitimately take over
		Test("used method or field renamed", uses.Where(u => u.Definition is MethodDefinition { IsConstructor: false } or FieldDefinition && !u.IsPatchTarget && !u.IsInjected && !u.IsLookedUp
			&& u.Definition.DeclaringType.SelfAndBases().Skip(1).All(t => !t.Methods.Any(m => m.Name == u.Definition.Name)))
			.Select(u => Rename(u.Definition, false)));

		// Finding nothing to break would prove nothing
		return success && targets.Count > 0;
	}

	static IEnumerable<Finding> Findings(Report report) => report.Broken.Concat(report.CheckByHand);

	static (Expected, Action, Action) Rename(IMemberDefinition member, bool mustBeBroken) {
		var name = member.Name;
		return (new Expected(name, member.FullName, mustBeBroken), () => member.Name += suffix, () => member.Name = name);
	}
}