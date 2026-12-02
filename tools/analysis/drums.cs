#!/usr/bin/env dotnet
#:project $(LunelleSource)BinaryVibrance.Lunelle/BinaryVibrance.Lunelle.csproj
#:include lib/Dsp.cs
#:include lib/Wav.cs
#:include lib/DrumScore.cs
#:include lib/DrumFit.cs
#:include lib/DrumPage.cs

// Scores synthesised drums against console references, fits patches to them, and builds the listening page.
// Run from the repository root (dotnet run tools/analysis/drums.cs -- <command> ...), or publish it (native AOT).
//
//   score <refsDir> <piece> <candidate.wav | patch.json> <outPrefix>
//       Scores one candidate: outPrefix.json (with the picture's data), .console.wav and .clean.wav. A patch is rendered
//       first, to <its name>.wav beside it.
//   rescore <analysisDir> <set>
//       Scores again every candidate a set has scored (drum-scores/<set>/vs-*.json), as they now are.
//   fit <refsDir> <piece> <template> <outDir> [--gens n] [--pop n] [--seed n]   (template: kick, tom, snare, snare-thud)
//       Fits the template to the reference: outDir/<piece>.patch.json, .fit.json, .wav, and its score vs-<piece>.*.
//   page <analysisDir> <set[=label]> ...
//       Writes analysisDir/drum-refs/listen.html.

using System.Text.Json;
using System.Text.Json.Nodes;
using Analysis;

var indented = new JsonSerializerOptions { WriteIndented = true };
var rest = args.ToList();

string Option(string name, string fallback)
{
	var i = rest.IndexOf(name);
	if (i < 0)
		return fallback;
	var v = rest[i + 1];
	rest.RemoveRange(i, 2);
	return v;
}

void WriteJson(string path, JsonNode node) => File.WriteAllText(path, node.ToJsonString(indented));

// Scores a candidate (its samples at 48 kHz) and writes outPrefix.json, .console.wav and .clean.wav
void Score(Reference reference, double[] cand, string name, string outPrefix)
{
	var report = DrumScore.Compare(reference, cand, name);
	var dir = Path.GetDirectoryName(Path.GetFullPath(outPrefix))!;
	Directory.CreateDirectory(dir);
	WriteJson(outPrefix + ".json", DrumScore.ToJson(report));
	Wav.Write(outPrefix + ".console.wav", report.ConsoleCand);
	Wav.Write(outPrefix + ".clean.wav", report.CleanCand);
	var c = report.Console;
	Console.WriteLine($"{reference.Piece} vs {name}: console spectral {c.Spectral:F2} bands {c.Bands:F2} attack {c.Attack:F2} wave {c.Wave:F3}"
		+ (report.Clean.Pitch is { } p ? $" pitch {p:F2} st" : "") + $", level off {report.LevelOffDb:+0.0;-0.0} dB");
}

// A candidate's samples at 48 kHz: a WAV resampled, or a patch rendered (and its render written beside it)
(double[] Samples, string Name) Candidate(string path)
{
	if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
	{
		var samples = DrumRender.Render(JsonNode.Parse(File.ReadAllText(path))!.AsObject(), 0.8);
		var wav = path.EndsWith(".patch.json", StringComparison.OrdinalIgnoreCase) ? path[..^".patch.json".Length] + ".wav" : Path.ChangeExtension(path, ".wav");
		Wav.Write(wav, samples);
		return (samples, Path.GetFileName(wav));
	}
	var (x, rate) = Wav.Read(path);
	return (Dsp.Resample(x, rate, Dsp.Fs), Path.GetFileName(path));
}

switch (rest.FirstOrDefault())
{
	case "score" when rest.Count == 5:
		{
			var reference = new Reference(rest[1], rest[2]);
			var (samples, name) = Candidate(rest[3]);
			Score(reference, samples, name, rest[4]);
			return 0;
		}
	case "rescore" when rest.Count == 3:
		{
			var refsDir = Path.Combine(rest[1], "drum-refs");
			var setDir = Path.Combine(rest[1], "drum-scores", rest[2]);
			foreach (var json in Directory.GetFiles(setDir, "vs-*.json").Order())
			{
				var old = JsonNode.Parse(File.ReadAllText(json))!;
				var piece = old["piece"]!.GetValue<string>();
				var (samples, name) = Candidate(Path.Combine(setDir, old["candidate"]!.GetValue<string>()));
				Score(new Reference(refsDir, piece), samples, name, json[..^".json".Length]);
			}
			return 0;
		}
	case "fit":
		{
			var gens = int.Parse(Option("--gens", "40"));
			var pop = int.Parse(Option("--pop", "8"));
			var seed = int.Parse(Option("--seed", "1"));
			if (rest.Count != 5 || !Templates.All.TryGetValue(rest[3], out var template))
				break;
			var (refsDir, piece, outDir) = (rest[1], rest[2], rest[4]);
			var reference = new Reference(refsDir, piece);
			Directory.CreateDirectory(outDir);
			var (patch, cost, parts, values) = DrumFit.Fit(reference, template, gens, pop, seed, Console.Out);
			var patchPath = Path.Combine(outDir, $"{piece}.patch.json");
			WriteJson(patchPath, patch);
			WriteJson(Path.Combine(outDir, $"{piece}.fit.json"), new JsonObject
			{
				["cost"] = cost,
				["parts"] = new JsonObject(parts.Select(p => KeyValuePair.Create<string, JsonNode?>(p.Key, p.Value))),
				["values"] = new JsonObject(values.Select(p => KeyValuePair.Create<string, JsonNode?>(p.Key, p.Value))),
			});
			Console.WriteLine(patchPath);
			var (samples, name) = Candidate(patchPath);
			Score(reference, samples, name, Path.Combine(outDir, $"vs-{piece}"));
			return 0;
		}
	case "page" when rest.Count >= 3:
		{
			var sets = rest.Skip(2).Select(s => s.Split('=', 2) is [var k, var l] ? (k, l) : (s, s)).ToList();
			Console.WriteLine(DrumPage.Write(rest[1], sets));
			return 0;
		}
}

Console.Error.WriteLine("""
	drums score <refsDir> <piece> <candidate.wav | patch.json> <outPrefix>
	drums rescore <analysisDir> <set>
	drums fit <refsDir> <piece> <kick|tom|snare|snare-thud> <outDir> [--gens n] [--pop n] [--seed n]
	drums page <analysisDir> <set[=label]> ...
	""");
return 1;
