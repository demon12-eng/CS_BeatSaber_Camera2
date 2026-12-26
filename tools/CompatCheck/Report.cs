using System.Text.Encodings.Web;
using System.Text.Json;

namespace CompatCheck;

sealed record Finding(string Group, string Text);

sealed class Report {
	public List<Finding> Broken { get; } = [];
	public List<Finding> CheckByHand { get; } = [];
	public List<Finding> Notes { get; } = [];
	/// <summary>What was looked at. Without this a clean result could also mean that nothing was checked</summary>
	public SortedDictionary<string, int> Ok { get; } = [];
	/// <summary>Everything that was found, for --verbose</summary>
	public List<Finding> Details { get; } = [];

	public void Count(string what) => Ok[what] = Ok.GetValueOrDefault(what) + 1;

	public void Print(string title, bool verbose) {
		Console.WriteLine(title);
		PrintSection("BROKEN", Broken);
		PrintSection("CHECK BY HAND", CheckByHand);
		PrintSection("NOTES", Notes);
		if(verbose)
			PrintSection("DETAILS", Details);
		Console.WriteLine($"OK: {(Ok.Count == 0 ? "nothing" : string.Join(", ", Ok.Select(x => $"{x.Value} {x.Key}")))}");
		Console.WriteLine();
	}

	static void PrintSection(string name, List<Finding> findings) {
		if(findings.Count == 0) {
			if(name == "BROKEN")
				Console.WriteLine("BROKEN: nothing found");
			return;
		}

		Console.WriteLine($"{name} ({findings.Count})");
		foreach(var group in findings.GroupBy(x => x.Group)) {
			Console.WriteLine($"  {group.Key}");
			foreach(var finding in group)
				Console.WriteLine($"    - {finding.Text}");
		}
	}

	public object ToJson(string mod, string version) => new {
		mod, version, broken = Broken, checkByHand = CheckByHand, notes = Notes, ok = Ok
	};

	public static string Serialize(object value) => JsonSerializer.Serialize(value, new JsonSerializerOptions {
		WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	});
}
