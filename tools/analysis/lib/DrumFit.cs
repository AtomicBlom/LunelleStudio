using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using BinaryVibrance.Lunelle.Chip;
using BinaryVibrance.Sirrow;
using static Analysis.Dsp;

namespace Analysis;

/// <summary>Renders a patch as the bench did: one note, middle C, struck at full velocity and held 0.3 s, at <see cref="Dsp.Fs"/>.</summary>
public static class DrumRender
{
	public static double[] Render(Patch patch, double seconds, float note = 60, double hold = 0.3, float velocity = 1f)
	{
		using var session = new OfflineSession(Fs);
		var chip = new SynthChip(new ChipOptions { Voices = 4 });
		session.Engine.Play(chip);
		var instrument = chip.AddInstrument(patch);
		session.RenderSeconds(0.01);
		session.Clear();
		chip.Play(instrument, note, velocity, seconds: (float)hold);
		session.RenderSeconds(seconds);
		var left = session.Left();
		var o = new double[left.Length];
		for (var i = 0; i < o.Length; i++)
			o[i] = left[i];
		return o;
	}

	public static double[] Render(JsonObject patch, double seconds) => Render(PatchFile.Load(patch.ToJsonString()), seconds);
}

/// <summary>A fitted value: its name and range, searched on a log scale or not.</summary>
public readonly record struct Param(string Name, double Lo, double Hi, bool Log = false)
{
	/// <summary>From 0..1 to the value.</summary>
	public double At(double u) => Log ? Math.Exp(Math.Log(Lo) + u * (Math.Log(Hi) - Math.Log(Lo))) : Lo + u * (Hi - Lo);
}

/// <summary>A drum shape with its values left open: what the fitter searches, and how values make a patch.</summary>
public sealed record Template(string Name, Param[] Params, Func<IReadOnlyDictionary<string, double>, JsonObject> Make)
{
	public Dictionary<string, double> Values(double[] u) => Params.Select((p, i) => (p.Name, V: p.At(u[i]))).ToDictionary(x => x.Name, x => x.V);
}

/// <summary>The kick, tom and snare templates.</summary>
public static class Templates
{
	private static double R(double v, int digits) => Math.Round(v, digits);
	private static string Decay(double s) => "decay " + s.ToString("0.0000", CultureInfo.InvariantCulture);
	private static string F(double v, string format) => v.ToString(format, CultureInfo.InvariantCulture);

	private static JsonObject Op(string name, string kind, string envelope, double? fixedHz = null, double? phase = null, double? feedback = null,
		(string Op, double Index)? modulatedBy = null, bool pink = false)
	{
		var o = new JsonObject { ["name"] = name, ["kind"] = kind };
		if (pink)
			o["pink"] = true;
		if (fixedHz is { } f)
			o["fixed"] = R(f, 2);
		if (phase is { } ph)
			o["phase"] = R(ph, 4);
		o["envelope"] = envelope;
		if (feedback is { } fb)
			o["feedback"] = R(fb, 3);
		if (modulatedBy is { } m)
			o["modulatedBy"] = new JsonArray(new JsonObject { ["op"] = m.Op, ["index"] = R(m.Index, 3) });
		return o;
	}

	private static JsonObject Out(string op, double? level = null)
	{
		var o = new JsonObject { ["op"] = op };
		if (level is { } l)
			o["level"] = R(l, 4);
		return o;
	}

	// Arrays, not collection expressions into JsonArray: those compile to JsonArray.Add<T>, which native AOT refuses
	private static JsonObject Patch(string about, JsonNode[] ops, JsonNode[] outs, double drop, double dropT, double cutoff, double? q = null)
	{
		var filter = new JsonObject { ["kind"] = "lowPass", ["cutoff"] = R(cutoff, 1) };
		if (q is { } qv)
			filter["q"] = R(qv, 3);
		return new()
		{
			["format"] = "lunelle-patch/2",
			["about"] = about,
			["operators"] = new JsonArray(ops),
			["out"] = new JsonArray(outs),
			["pitchDrop"] = new JsonObject { ["semitones"] = R(drop, 3), ["seconds"] = R(dropT, 4) },
			["filter"] = filter,
		};
	}

	// Swells in over a seconds, then dies 60 dB over d (held or not: a drum's hit is shorter than its note)
	private static string Swell(double a, double d) => $"adsr {F(a, "0.00000")} {F(d, "0.0000")} 0 {F(d, "0.0000")}";

	public static readonly Template Kick = new("kick",
	[
		new("end", 45, 110, true), new("drop", 6, 30), new("dropT", 0.01, 0.2, true), new("decay", 0.05, 1.5, true),
		new("fb", 0, 2.0), new("modRatio", 0.5, 4, true), new("modIndex", 0, 4), new("modDecay", 0.005, 0.3, true),
		new("click", 0, 1.0), new("clickDecay", 0.001, 0.02, true), new("grit", 0, 0.3), new("gritDecay", 0.02, 0.5, true),
		new("cutoff", 800, 12000, true),
		// The body's swell, where in its cycle it starts, and its 2nd and 3rd harmonics (in phase with it, so the 3rd
		// flattens its tops): the rounder shape a saturated sine has, where feedback leans it toward a saw
		new("attack", 0.0003, 0.008, true), new("phase", 0, 1), new("h2", 0, 0.5), new("h3", 0, 0.4),
	], v =>
	{
		var bodyEnv = $"adsr {F(v["attack"], "0.00000")} {F(v["decay"], "0.0000")} 0 {F(v["decay"], "0.0000")}";
		JsonObject Harm(int n) => Op($"h{n}", "sine", bodyEnv, v["end"] * n, v["phase"] * n % 1);
		return Patch("A kick: a sine swelling in and swept down onto its body, rounded by its harmonics, FM for its edge, a click and grit of noise",
			[
				Op("edge", "sine", Decay(v["modDecay"]), v["end"] * v["modRatio"]),
				Op("body", "sine", bodyEnv, v["end"], v["phase"], v["fb"], ("edge", v["modIndex"])),
				Harm(2), Harm(3),
				Op("click", "noise", Decay(v["clickDecay"])),
				Op("grit", "noise", Decay(v["gritDecay"])),
			],
			[Out("body"), Out("h2", v["h2"]), Out("h3", v["h3"]), Out("click", v["click"]), Out("grit", v["grit"])],
			v["drop"], v["dropT"], v["cutoff"]);
	});

	public static readonly Template Tom = new("tom",
	[
		new("end", 80, 400, true), new("drop", 0, 12), new("dropT", 0.01, 0.4, true), new("decay", 0.05, 1.5, true),
		new("fb", 0, 1.5), new("over", 1.2, 3.2), new("overLevel", 0, 0.8), new("overDecay", 0.01, 0.5, true),
		new("modIndex", 0, 3), new("modDecay", 0.003, 0.2, true), new("skin", 0, 1.0), new("skinDecay", 0.01, 0.4, true),
		new("cutoff", 800, 12000, true),
		// The head's swell and where in its cycle it starts, as the kick's: the waveform measure sees both
		new("attack", 0.0003, 0.008, true), new("phase", 0, 1),
	], v => Patch("A tom: a head swelling in and gliding down, an overtone, FM on the strike and skin noise",
		[
			Op("strike", "sine", Decay(v["modDecay"]), v["end"] * 1.5),
			Op("head", "sine", Swell(v["attack"], v["decay"]), v["end"], v["phase"], v["fb"], ("strike", v["modIndex"])),
			Op("overtone", "sine", Decay(v["overDecay"]), v["end"] * v["over"]),
			Op("skin", "noise", Decay(v["skinDecay"])),
		],
		[Out("head"), Out("overtone", v["overLevel"]), Out("skin", v["skin"])],
		v["drop"], v["dropT"], v["cutoff"]));

	public static readonly Template Snare = new("snare",
	[
		new("head", 120, 400, true), new("headDecay", 0.03, 0.6, true), new("headLevel", 0, 1), new("over", 1.3, 3.5),
		new("overLevel", 0, 0.8), new("overDecay", 0.01, 0.3, true), new("drop", 0, 8), new("dropT", 0.005, 0.1, true),
		new("noise", 0.2, 1.5), new("noiseDecay", 0.05, 0.8, true), new("snap", 0, 1.0), new("snapDecay", 0.003, 0.05, true),
		new("cutoff", 1500, 14000, true),
	], v => Patch("A snare: a head and its overtone, a snap of noise and the wires ringing on",
		[
			Op("head", "sine", Decay(v["headDecay"]), v["head"]),
			Op("overtone", "sine", Decay(v["overDecay"]), v["head"] * v["over"]),
			Op("snap", "noise", Decay(v["snapDecay"])),
			Op("wires", "noise", Decay(v["noiseDecay"])),
		],
		[Out("head", v["headLevel"]), Out("overtone", v["overLevel"]), Out("snap", v["snap"]), Out("wires", v["noise"])],
		v["drop"], v["dropT"], v["cutoff"]));

	/// <summary>
	/// A snare whose body is a cluster, not a note: the head and two modes close above it (Sonic 3's: 194, 218 and 250 Hz),
	/// beating, so the body dips and swells and its pitch seems to wander; noise phase-modulating the head for the strike;
	/// each part swelling in rather than slamming; and the wires, white and pink, coming in after the snap. The one filter
	/// is a low-pass with its resonance fitted: a high-pass would thin the body too.
	/// </summary>
	public static readonly Template SnareThud = new("snare-thud",
	[
		new("head", 120, 400, true), new("headAttack", 0.0003, 0.01, true), new("headDecay", 0.03, 0.6, true), new("headLevel", 0, 1),
		new("mode2", 1.03, 1.4), new("mode2Level", 0, 1), new("mode2Phase", 0, 1),
		new("mode3", 1.1, 1.7), new("mode3Level", 0, 1), new("mode3Phase", 0, 1),
		new("smear", 0, 4), new("smearDecay", 0.01, 0.5, true),
		new("over", 1.3, 3.5), new("overLevel", 0, 0.8), new("overDecay", 0.01, 0.3, true),
		new("drop", 0, 8), new("dropT", 0.005, 0.1, true),
		new("snap", 0, 1.0), new("snapAttack", 0.0003, 0.005, true), new("snapDecay", 0.003, 0.05, true),
		new("white", 0, 1.5), new("pink", 0, 1.5), new("wiresAttack", 0.0005, 0.03, true), new("wiresDecay", 0.05, 0.8, true),
		new("cutoff", 1500, 14000, true), new("q", 0.5, 3, true),
	], v => Patch("A snare: a head and two modes close above it, beating, struck with noise; an overtone, a snap of noise and the wires, white and pink, swelling in after it",
		[
			Op("smear", "noise", Decay(v["smearDecay"])),
			Op("head", "sine", Swell(v["headAttack"], v["headDecay"]), v["head"], modulatedBy: ("smear", v["smear"])),
			Op("mode2", "sine", Swell(v["headAttack"], v["headDecay"]), v["head"] * v["mode2"], v["mode2Phase"]),
			Op("mode3", "sine", Swell(v["headAttack"], v["headDecay"]), v["head"] * v["mode3"], v["mode3Phase"]),
			Op("overtone", "sine", Swell(v["headAttack"], v["overDecay"]), v["head"] * v["over"]),
			Op("snap", "noise", Swell(v["snapAttack"], v["snapDecay"])),
			Op("wires", "noise", Swell(v["wiresAttack"], v["wiresDecay"])),
			Op("rattle", "noise", Swell(v["wiresAttack"], v["wiresDecay"]), pink: true),
		],
		[Out("head", v["headLevel"]), Out("mode2", v["mode2Level"]), Out("mode3", v["mode3Level"]), Out("overtone", v["overLevel"]),
			Out("snap", v["snap"]), Out("wires", v["white"]), Out("rattle", v["pink"])],
		v["drop"], v["dropT"], v["cutoff"], v["q"]));

	public static readonly IReadOnlyDictionary<string, Template> All = new Dictionary<string, Template>
	{
		["kick"] = Kick,
		["tom"] = Tom,
		["snare"] = Snare,
		["snare-thud"] = SnareThud,
	};
}

/// <summary>
/// What the fitter minimises: the hit after the console's degrade (its spectra and bands, the attack counted again),
/// the clean bands as a check that it's right without the degrade, the body's waveform and its first 20 ms' level
/// (what the spectral measures can't see), and the low partial's pitch.
/// </summary>
public sealed class Judge(Reference reference)
{
	public const double WaveWeight = 4.0, EarlyWeight = 0.5, PitchWeight = 2.0;

	private readonly double[]? _refPitch = reference.Pitched ? DrumScore.PitchTrack(reference.Clean) : null;

	public Reference Reference => reference;

	public (double Cost, Dictionary<string, double>? Parts) Cost(double[] cand)
	{
		if (cand.Any(v => !double.IsFinite(v)) || cand.Max(Math.Abs) < 1e-6)
			return (1e3, null);
		var c = DrumScore.Align(reference.Clean, cand);
		var gain = Math.Sqrt(DrumScore.MeanSquare(reference.Clean) / Math.Max(DrumScore.MeanSquare(c), 1e-20));
		for (var i = 0; i < c.Length; i++)
			c[i] *= gain;
		var k = DrumScore.Align(reference.Console, DrumScore.Degrade(cand.Select(v => v * gain).ToArray(), reference.Rate));
		var hiClean = Math.Min(reference.Rate / 2, Fs / 2.0) * 0.95;
		var (sp, _) = DrumScore.Spectral(reference.Console, k, Fs / 2.0 * 0.95);
		var (bd, at, _, _) = DrumScore.Bands(reference.Console, k, Fs / 2.0 * 0.95);
		var (cbd, _, _, _) = DrumScore.Bands(reference.Clean, c, hiClean);
		var wave = DrumScore.BodyWave(reference.Clean, c);
		var early = DrumScore.EarlyLevel(reference.Clean, c).Average(Math.Abs);
		var parts = new Dictionary<string, double>
		{
			["spectral"] = sp, ["bands"] = bd, ["attack"] = at, ["clean_bands"] = cbd, ["wave"] = wave, ["early"] = early,
		};
		var total = sp + bd + 0.5 * at + 0.5 * cbd + WaveWeight * wave + EarlyWeight * early;
		if (_refPitch is not null)
		{
			var pc = DrumScore.PitchTrack(c);
			var n = 0;
			for (var i = 0; i < Math.Min(_refPitch.Length, pc.Length); i++)
				if (!double.IsNaN(_refPitch[i]) && !double.IsNaN(pc[i]))
					n++;
			var pitch = n > 5 ? DrumScore.PitchOff(_refPitch, pc)!.Value : 12.0;
			parts["pitch"] = pitch;
			total += PitchWeight * pitch;
		}
		return (total, parts);
	}
}

/// <summary>
/// Differential evolution as scipy's differential_evolution(strategy='best1bin', updating='deferred', polish=False,
/// init='latinhypercube'): a population over the unit cube, each generation's trials all scored before any replace.
/// </summary>
public sealed class Evolution(int dims, Func<double[][], double[]> score, int popSize, int seed,
	(double Lo, double Hi) mutation = default, double recombination = 0.7, double tol = 1e-4)
{
	private readonly Random _rng = new(seed);

	public double[] Best { get; private set; } = [];
	public double BestEnergy { get; private set; } = double.PositiveInfinity;

	/// <summary>Runs up to <paramref name="generations"/>, calling <paramref name="report"/> after each.</summary>
	public void Run(int generations, Action<int>? report = null)
	{
		var (mLo, mHi) = mutation == default ? (0.5, 1.0) : mutation;
		var n = Math.Max(5, popSize * dims);
		// Latin hypercube: each dimension's n segments, one sample in each, shuffled
		var pop = new double[n][];
		for (var i = 0; i < n; i++)
			pop[i] = new double[dims];
		for (var j = 0; j < dims; j++)
		{
			var order = Enumerable.Range(0, n).OrderBy(_ => _rng.Next()).ToArray();
			for (var i = 0; i < n; i++)
				pop[order[i]][j] = (i + _rng.NextDouble()) / n;
		}
		var energy = score(pop);
		Promote(pop, energy);
		report?.Invoke(0);
		for (var gen = 1; gen <= generations; gen++)
		{
			var scale = mLo + _rng.NextDouble() * (mHi - mLo);
			var trials = new double[n][];
			for (var i = 0; i < n; i++)
			{
				int r0, r1;
				do r0 = _rng.Next(n); while (r0 == i);
				do r1 = _rng.Next(n); while (r1 == i || r1 == r0);
				var trial = (double[])pop[i].Clone();
				var fill = _rng.Next(dims);
				for (var j = 0; j < dims; j++)
					if (j == fill || _rng.NextDouble() < recombination)
					{
						var v = pop[0][j] + scale * (pop[r0][j] - pop[r1][j]);
						trial[j] = v is < 0 or > 1 ? _rng.NextDouble() : v;
					}
				trials[i] = trial;
			}
			var te = score(trials);
			for (var i = 0; i < n; i++)
				if (te[i] < energy[i])
				{
					pop[i] = trials[i];
					energy[i] = te[i];
				}
			Promote(pop, energy);
			report?.Invoke(gen);
			var mean = energy.Average();
			var sd = Math.Sqrt(energy.Average(e => (e - mean) * (e - mean)));
			if (sd <= tol * Math.Abs(mean))
				break;
		}
	}

	// The best to index 0, where best1bin mutates from
	private void Promote(double[][] pop, double[] energy)
	{
		var b = Array.IndexOf(energy, energy.Min());
		(pop[0], pop[b]) = (pop[b], pop[0]);
		(energy[0], energy[b]) = (energy[b], energy[0]);
		if (energy[0] < BestEnergy)
		{
			BestEnergy = energy[0];
			Best = (double[])pop[0].Clone();
		}
	}
}

/// <summary>Fits a template to a reference: renders each generation in parallel, in memory.</summary>
public static class DrumFit
{
	public static (JsonObject Patch, double Cost, Dictionary<string, double> Parts, Dictionary<string, double> Values) Fit(
		Reference reference, Template template, int generations, int popSize, int seed, TextWriter log)
	{
		var judge = new Judge(reference);
		var seconds = reference.Seconds;
		var clock = Stopwatch.StartNew();
		double bestCost = double.PositiveInfinity;
		Dictionary<string, double>? bestParts = null;
		var gate = new Lock();
		double[] Score(double[][] xs)
		{
			var costs = new double[xs.Length];
			Parallel.For(0, xs.Length, i =>
			{
				double cost;
				Dictionary<string, double>? parts;
				try
				{
					(cost, parts) = judge.Cost(DrumRender.Render(template.Make(template.Values(xs[i])), seconds));
				}
				catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException)
				{
					(cost, parts) = (1e3, null);
				}
				costs[i] = cost;
				lock (gate)
					if (cost < bestCost)
						(bestCost, bestParts) = (cost, parts);
			});
			return costs;
		}
		var evolution = new Evolution(template.Params.Length, Score, popSize, seed);
		evolution.Run(generations, gen =>
		{
			var parts = bestParts is null ? "" : string.Join("  ", bestParts.Select(p => $"{p.Key} {p.Value:F2}"));
			log.WriteLine($"gen {gen,3}  best {bestCost,6:F2}  {parts}  ({clock.Elapsed.TotalSeconds:F0}s)");
		});
		var values = template.Values(evolution.Best);
		return (template.Make(values), bestCost, bestParts ?? [], values);
	}
}
