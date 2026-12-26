using CompatCheck;

const string usage = """
	Checks whether a compiled mod still fits a Beat Saber version, without running the game.

	CompatCheck check <mod.dll> <version folder>... [--baseline <version folder>] [--extra <folder>]... [--verbose] [--json]
	CompatCheck diff <mod.dll> <old version folder> <new version folder> [--extra <folder>]... [--full] [--json]
	CompatCheck selftest <mod.dll> <version folder> [--extra <folder>]...

	A version folder is refs\<version> made by tools/setup-refs.ps1, or a real game folder.

	--baseline A version the mod works on. Names that are looked up at runtime and exist there, but not in the checked
	           version, are then broken for sure. Without it, code that handles a missing name is only listed to check by hand
	--extra    More folders to look for BSIPA, Libs and Plugins in, for game folders without mods. For example refs\1.47.0
	--verbose  Also list every hook target and injected parameter that was found
	--full     Also list all other changes to the types the mod uses
	--json     Machine readable output

	Exit code: 0 nothing broken, 1 something is broken (check) or changed (diff), 2 could not run
	""";

try {
	var positional = new List<string>();
	var extra = new List<string>();
	var flags = new HashSet<string>();
	string? baselineFolder = null;

	for(var i = 0; i < args.Length; i++) {
		if(args[i] == "--extra")
			extra.Add(++i < args.Length ? args[i] : throw new UsageException("--extra needs a folder"));
		else if(args[i] == "--baseline")
			baselineFolder = ++i < args.Length ? args[i] : throw new UsageException("--baseline needs a folder");
		else if(args[i] is "--verbose" or "--full" or "--json")
			flags.Add(args[i]);
		else if(args[i].StartsWith("--"))
			throw new UsageException($"Unknown option {args[i]}");
		else
			positional.Add(args[i]);
	}

	if(positional.Count < 3 || positional[0] is not ("check" or "diff" or "selftest")
		|| positional[0] == "diff" && positional.Count != 4 || positional[0] == "selftest" && positional.Count != 3)
		throw new UsageException(usage);

	var mod = positional[1];
	if(!File.Exists(mod))
		throw new UsageException($"{mod} does not exist");

	if(positional[0] == "selftest")
		return SelfTest.Run(mod, new Refs(positional[2], extra)) ? 0 : 1;

	var baseline = baselineFolder != null ? new Analysis(mod, new Refs(baselineFolder, extra)) : null;
	var analyses = positional.Skip(2).Select(folder => new Analysis(mod, new Refs(folder, extra), baseline)).ToList();
	var json = flags.Contains("--json");

	if(positional[0] == "diff") {
		var diff = new Diff(analyses[0], analyses[1]);
		if(json)
			Console.WriteLine(Report.Serialize(diff.ToJson()));
		else
			diff.Print(flags.Contains("--full"));
		return diff.Changes.Count > 0 ? 1 : 0;
	}

	if(json) {
		Console.WriteLine(Report.Serialize(analyses.Select(a => a.Report.ToJson(mod, a.Refs.Version))));
	} else {
		foreach(var a in analyses)
			a.Report.Print($"=== {Path.GetFileName(mod)} {Manifest.Read(a.Mod)?.Version} on {a.Refs.Version}", flags.Contains("--verbose"));
	}

	return analyses.Any(a => a.Report.Broken.Count > 0) ? 1 : 0;
} catch(UsageException ex) {
	Console.Error.WriteLine(ex.Message);
	return 2;
} catch(Exception ex) {
	Console.Error.WriteLine(ex);
	return 2;
}

namespace CompatCheck {
	sealed class UsageException(string message) : Exception(message);
}
