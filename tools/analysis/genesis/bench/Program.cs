using System.IO.Compression;
using System.Numerics;
using BinaryVibrance.Lunelle.Chip;
using BinaryVibrance.Sirrow;

const int Rate = 44100;

switch (args[0])
{
	case "batch":
		{
			// batch <list> : each line "patch.json out.wav totalSeconds"; a patch that won't build writes no wav and says why
			Parallel.ForEach(File.ReadAllLines(args[1]).Where(l => l.Trim().Length > 0), line =>
			{
				var p = line.Split('\t');
				try
				{
					WriteWav(p[1], Render(PatchFile.Load(File.ReadAllText(p[0])), 60, 0.3, double.Parse(p[2]), 1f));
				}
				catch (Exception e)
				{
					Console.WriteLine($"{p[0]}: {e.Message}");
				}
			});
			break;
		}
	case "render":
		{
			// render <patch.json> <note> <holdSeconds> <totalSeconds> <out.wav> [velocity]
			var patch = PatchFile.Load(File.ReadAllText(args[1]));
			var samples = Render(patch, float.Parse(args[2]), double.Parse(args[3]), double.Parse(args[4]), args.Length > 6 ? float.Parse(args[6]) : 1f);
			WriteWav(args[5], samples);
			Console.WriteLine($"{args[5]} peak {samples.Max(MathF.Abs):F3}");
			break;
		}
	case "compare":
		{
			// compare <ref.wav> <patch.json> <note> <hold> <seconds> <out.png>
			var reference = ReadWav(args[1]);
			var patch = PatchFile.Load(File.ReadAllText(args[2]));
			var note = float.Parse(args[3]);
			var seconds = double.Parse(args[5]);
			var mine = Render(patch, note, double.Parse(args[4]), seconds, 1f);
			WriteWav(Path.ChangeExtension(args[6], ".wav"), mine);
			var a = reference.AsSpan(0, Math.Min(reference.Length, (int)(seconds * Rate))).ToArray();
			Spectrograms(args[6], [a, mine], seconds);
			var f0 = 440.0 * Math.Pow(2, (note - 69) / 12.0);
			Console.WriteLine($"f0 ref {Pitch(a, f0):F1} Hz, render {Pitch(mine, f0):F1} Hz (note {f0:F1})");
			Harmonics("ref", a, f0);
			Harmonics("lunelle", mine, f0);
			Envelope("ref", a);
			Envelope("lunelle", mine);
			break;
		}
	case "match":
		{
			// match <note> <patchDir> <ref.wav...>: how far each patch's harmonics are from each recording's
			var note = float.Parse(args[1]);
			var f0 = 440.0 * Math.Pow(2, (note - 69) / 12.0);
			var patches = Directory.GetFiles(args[2], "*.patch.json").Order().ToArray();
			var renders = patches.Select(p => Render(PatchFile.Load(File.ReadAllText(p)), note, 1.5, 2.0, 1f)).ToArray();
			Console.WriteLine("ref".PadRight(26) + string.Join(" ", patches.Select(p => Path.GetFileName(p)[..^11].PadLeft(7))));
			foreach (var r in args[3..])
			{
				var s = ReadWav(r);
				var pr = Profile(s, f0);
				Console.WriteLine(Path.GetFileNameWithoutExtension(r).PadRight(26) + string.Join(" ", renders.Select(m => $"{Distance(pr, Profile(m, f0)),7:F1}")));
			}
			break;
		}
	case "hit":
		{
			// hit <wav|patch.json> : every 10 ms, strongest 30-600 Hz, centroid, level, and noise share above 2 kHz
			var s = args[1].EndsWith(".json") ? Render(PatchFile.Load(File.ReadAllText(args[1])), 60, 0.3, 0.5, 1f) : ReadWav(args[1]);
			var peak = s.Max(MathF.Abs);
			Console.WriteLine($"{Path.GetFileName(args[1])}: {s.Length * 1000 / Rate} ms, peak {peak:F2}");
			const int n = 1024;
			for (var at = 0; at + n <= s.Length && at < Rate * 0.4; at += Rate / 100)
			{
				var buf = new Complex[n];
				for (var i = 0; i < n; i++) buf[i] = s[at + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)));
				Fft(buf);
				var mags = buf.Take(n / 2).Select(c => c.Magnitude).ToArray();
				double hzPer = (double)Rate / n, tot = 0, cen = 0, high = 0, best = 0, bestHz = 0;
				for (var k = 1; k < n / 2; k++)
				{
					var p = mags[k] * mags[k];
					tot += p; cen += p * k * hzPer;
					if (k * hzPer > 2000) high += p;
					if (k * hzPer is > 30 and < 600 && mags[k] > best) { best = mags[k]; bestHz = k * hzPer; }
				}
				var rms = Math.Sqrt(s.Skip(at).Take(n).Average(x => (double)x * x)) / peak;
				Console.WriteLine($"  {at * 1000 / Rate,4} ms  level {20 * Math.Log10(rms + 1e-9),6:F1} dB  low peak {bestHz,5:F0} Hz  centroid {cen / tot,6:F0} Hz  above 2k {100 * high / tot,3:F0}%");
			}
			break;
		}
	case "peaks":
		{
			// peaks <wav|patch.json> [windowMs] : the five strongest spectral peaks 30 Hz-4 kHz, every 10 ms, zero-padded to 2.7 Hz bins
			var s = args[1].EndsWith(".json") ? Render(PatchFile.Load(File.ReadAllText(args[1])), 60, 0.3, 0.5, 1f) : ReadWav(args[1]);
			var win = (int)((args.Length > 2 ? double.Parse(args[2]) : 30) * Rate / 1000);
			const int n = 16384;
			for (var at = 0; at + win <= s.Length && at < Rate * 0.25; at += Rate / 100)
			{
				var buf = new Complex[n];
				for (var i = 0; i < win; i++) buf[i] = s[at + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (win - 1)));
				Fft(buf);
				var m = buf.Take(n / 2).Select(c => c.Magnitude).ToArray();
				var hzPer = (double)Rate / n;
				var top = m.Max();
				var peaks = Enumerable.Range(2, (int)(4000 / hzPer)).Where(k => k * hzPer > 30 && m[k] > m[k - 1] && m[k] >= m[k + 1])
					.OrderByDescending(k => m[k]).Take(5).OrderBy(k => k)
					.Select(k => $"{k * hzPer,5:F0}Hz {20 * Math.Log10(m[k] / top),4:F0}");
				Console.WriteLine($"  {at * 1000 / Rate,4} ms  " + string.Join("  ", peaks));
			}
			break;
		}
	case "song":
		{
			// song <projectDir> <songName> <seconds> <out.wav>: the folder's song played offline, in stereo
			var folder = BinaryVibrance.Lunelle.Music.MusicFolder.FromDirectory(args[1]);
			foreach (var problem in folder.Problems)
				Console.WriteLine($"problem: {problem}");
			var build = folder.Songs.FirstOrDefault(s => s.Name == args[2]).Build ?? throw new InvalidOperationException($"no song {args[2]}: {string.Join(", ", folder.Songs.Select(s => s.Name))}");
			var song = build();
			using var session = new OfflineSession(Rate);
			var player = new BinaryVibrance.Lunelle.Music.MusicPlayer(session.Engine, session.Engine.Master);
			player.Play(player.Prepare(song), 0f);
			var frames = (int)(double.Parse(args[3]) * Rate);
			var clock = System.Diagnostics.Stopwatch.StartNew();
			for (var done = 0; done < frames; done += 256)
			{
				player.Update();
				session.Render(Math.Min(256, frames - done));
			}
			var left = session.Left();
			var right = session.Right();
			using (var w = new BinaryWriter(File.Create(args[4])))
			{
				w.Write("RIFF"u8); w.Write(36 + left.Length * 4); w.Write("WAVEfmt "u8);
				w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(Rate); w.Write(Rate * 4); w.Write((short)4); w.Write((short)16);
				w.Write("data"u8); w.Write(left.Length * 4);
				for (var i = 0; i < left.Length; i++)
				{
					w.Write((short)Math.Clamp(left[i] * 32767f, -32768f, 32767f));
					w.Write((short)Math.Clamp(right[i] * 32767f, -32768f, 32767f));
				}
			}
			Console.WriteLine($"{args[4]}: {left.Length / (double)Rate:F1} s in {clock.Elapsed.TotalSeconds:F1} s, peak {Math.Max(left.Max(MathF.Abs), right.Max(MathF.Abs)):F2}");
			break;
		}
	case "solo":
		{
			// solo <song> <seconds> <outPrefix> <prefix...>: the SixteenBit song with only the tracks whose names start with a
			// prefix heard, a WAV per prefix (no master effects), for setting beside a real channel's stem
			foreach (var prefix in args[4..])
			{
				var song = SixteenBit.Catalog.Songs.First(s => s.Name == args[1]).Build();
				song.MasterEffects = [];
				// Nothing on the sends either: the stems are dry
				song.SpaceEffects = [];
				song.EchoEffects = [];
				using var session = new OfflineSession(Rate);
				var player = new BinaryVibrance.Lunelle.Music.MusicPlayer(session.Engine, session.Engine.Master);
				player.Play(player.Prepare(song), 0f);
				foreach (var track in song.Tracks)
					if (track.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
						player.Solo(track, true);
				var frames = (int)(double.Parse(args[2]) * Rate);
				for (var done = 0; done < frames; done += 256)
				{
					player.Update();
					session.Render(Math.Min(256, frames - done));
				}
				var l = session.Left();
				var path = $"{args[3]}-{prefix.ToLowerInvariant()}.wav";
				WriteWav(path, l);
				Console.WriteLine($"{path}: {song.Tracks.Count(t => t.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))} tracks, peak {l.Max(MathF.Abs):F2}");
			}
			break;
		}
	case "hitpair":
		{
			// hitpair <real.wav> <patch.json>: a real hit and the patch's, side by side every 20 ms: level (dB re each's own
			// peak 10 ms) and centroid, then their three strongest peaks at 0, 40 and 100 ms
			var real = ReadWav(args[1]);
			var mine = Render(PatchFile.Load(File.ReadAllText(args[2])), 60, 0.3, 0.5, 1f);
			var lr = Loudness(real, 0.5);
			var lm = Loudness(mine, 0.5);
			double pr = lr.Max(), pm = lm.Max();
			var cr = Centroids(real, 0.5);
			var cm = Centroids(mine, 0.5);
			Console.WriteLine("   ms   real dB  ours dB   real Hz  ours Hz");
			for (var i = 0; i < Math.Min(lr.Length, 26); i += 2)
				Console.WriteLine($"  {i * 10,3}   {lr[i] - pr,6:F1}   {(i < lm.Length ? lm[i] - pm : double.NaN),6:F1}   {(i / 4 < cr.Length ? cr[i / 4] : 0),6:F0}   {(i / 4 < cm.Length ? cm[i / 4] : 0),6:F0}");
			foreach (var at in new[] { 0, 40, 100 })
				Console.WriteLine($"  peaks at {at} ms: real {TopPeaks(real, at)}  ours {TopPeaks(mine, at)}");
			break;
		}
	case "hitspec":
		{
			// hitspec <out.png> <seconds> <a.wav|patch.json> ...: fine spectrograms of short sounds, stacked, each against its
			// own loudest (70 dB of range, 30 Hz to 8 kHz, a column every 1.5 ms), with a grey line at each octave of A and a
			// tick every 20 ms
			var seconds = double.Parse(args[2]);
			var signals = args[3..].Select(p => p.EndsWith(".json") ? Render(PatchFile.Load(File.ReadAllText(p)), 60, 0.3, seconds, 1f) : ReadWav(p))
				.Select(s => s.AsSpan(0, Math.Min(s.Length, (int)(seconds * Rate))).ToArray()).ToArray();
			FineSpectrograms(args[1], signals, seconds);
			break;
		}
	case "vibratos":
		{
			// vibratos <song>: each built track's patch's vibrato, as the SixteenBit catalog builds the song
			var song = SixteenBit.Catalog.Songs.First(s => s.Name == args[1]).Build();
			foreach (var t in song.Tracks.Where(t => t.Patch is { VibratoHz: > 0f }))
				Console.WriteLine($"  {t.Name,-14} {t.Patch!.Name,-16} {t.Patch.VibratoHz} Hz, {t.Patch.VibratoSemitones} semitones after {t.Patch.VibratoDelaySeconds} s");
			break;
		}
	case "score":
		{
			// score <ref.wav> <patch.json> <note> <hold> <seconds> [patchNote]: one line of how far the patch is from the
			// recording: harmonics (dB, rms over 50 ms, 300 ms and 1 s), loudness over time against each's own peak (dB, mean),
			// brightness (median centroid, Hz) and level (dB, rms over the note)
			var reference = ReadWav(args[1]);
			var note = float.Parse(args[3]);
			var hold = double.Parse(args[4]);
			var seconds = double.Parse(args[5]);
			var patchNote = args.Length > 6 ? float.Parse(args[6]) : note;
			var mine = Render(PatchFile.Load(File.ReadAllText(args[2])), patchNote, hold, seconds, 1f);
			// The pitch heard: the patch's note (a voice an octave up for its patch sounds an octave below the chip's note)
			var f0 = 440.0 * Math.Pow(2, (patchNote - 69) / 12.0);
			var r = reference.AsSpan(0, Math.Min(reference.Length, (int)(seconds * Rate))).ToArray();
			var harm = Distance(Profile(r, f0), Profile(mine, f0));
			var lr = Loudness(r, seconds);
			var lm = Loudness(mine, seconds);
			double pr = lr.Max(), pm = lm.Max();
			var frames = Enumerable.Range(0, Math.Min(lr.Length, lm.Length)).Where(i => lr[i] - pr > -60 || lm[i] - pm > -60).ToArray();
			var env = frames.Average(i => Math.Abs(Math.Max(lr[i] - pr, -60) - Math.Max(lm[i] - pm, -60)));
			double Median(double[] x) { var s = x.Where(v => v > 0).Order().ToArray(); return s.Length == 0 ? 0 : s[s.Length / 2]; }
			var cr = Median(Centroids(r, hold));
			var cm = Median(Centroids(mine, hold));
			Console.WriteLine($"harmonics {harm,5:F1} dB  envelope {env,5:F1} dB  brightness {cm,5:F0} vs {cr,5:F0} Hz  peak {pm - pr,5:F1} dB");
			break;
		}
	case "map":
		{
			// map <seconds> <ours...> -- <real...>: how alike each pair's loudness over time is (10 ms frames, in dB),
			// to find which real channel each of ours is
			var split = Array.IndexOf(args, "--");
			var seconds = double.Parse(args[1]);
			var ours = args[2..split];
			var real = args[(split + 1)..];
			var oursEnv = ours.Select(p => Loudness(ReadWav(p), seconds)).ToArray();
			var realEnv = real.Select(p => Loudness(ReadWav(p), seconds)).ToArray();
			Console.WriteLine("".PadRight(14) + string.Join("", real.Select(r => Path.GetFileNameWithoutExtension(r).PadLeft(8))));
			for (var i = 0; i < ours.Length; i++)
				Console.WriteLine(Path.GetFileNameWithoutExtension(ours[i]).PadRight(14) + string.Join("", realEnv.Select(r => $"{Correlation(oursEnv[i], r),8:F2}")));
			break;
		}
	case "pair":
		{
			// pair <ours.wav> <real.wav> <seconds>: level and brightness, ours against the real channel's, where both sound
			var seconds = double.Parse(args[3]);
			var a = ReadWav(args[1]);
			var b = ReadWav(args[2]);
			var la = Loudness(a, seconds);
			var lb = Loudness(b, seconds);
			var ca = Centroids(a, seconds);
			var cb = Centroids(b, seconds);
			var both = Enumerable.Range(0, Math.Min(la.Length, lb.Length)).Where(i => la[i] > -50 && lb[i] > -50).ToArray();
			double Median(IEnumerable<double> x) { var s = x.Order().ToArray(); return s.Length == 0 ? double.NaN : s[s.Length / 2]; }
			Console.WriteLine($"{Path.GetFileName(args[1])} vs {Path.GetFileName(args[2])}: sounding together {both.Length * 100 / Math.Max(1, la.Length)}% of the time, loudness correlation {Correlation(la, lb):F2}");
			Console.WriteLine($"  level: ours {Median(both.Select(i => la[i])):F1} dB, real {Median(both.Select(i => lb[i])):F1} dB (median, where both sound)");
			Console.WriteLine($"  brightness: ours {Median(both.Select(i => ca[i / 4])):F0} Hz, real {Median(both.Select(i => cb[i / 4])):F0} Hz (median spectral centroid)");
			// Envelope shape: after each onset in the real channel, how far each falls over 50, 150 and 400 ms
			var onsets = new List<int>();
			for (var i = 2; i < lb.Length - 40; i++)
				if (lb[i] > -45 && lb[i] - lb[i - 2] > 8)
				{
					onsets.Add(i);
					i += 10;
				}
			foreach (var span in new[] { 5, 15, 40 })
			{
				var fa = Median(onsets.Where(o => o + span < la.Length).Select(o => la[o + span] - la.Skip(o).Take(3).Max()));
				var fb = Median(onsets.Where(o => o + span < lb.Length).Select(o => lb[o + span] - lb.Skip(o).Take(3).Max()));
				Console.WriteLine($"  {span * 10} ms after a note starts: ours {fa:F1} dB, real {fb:F1} dB from its peak");
			}
			break;
		}
	case "zone":
		{
			// zone <song> <seconds> <out.wav> [time:cue=value ...]: the catalog's song with its cues moved at those times
			// (a choice by its option's index), printing each section as it starts
			var song = SixteenBit.Catalog.Songs.First(s => s.Name == args[1]).Build();
			var moves = args.Skip(4).Select(a => { var t = a.Split(':'); var kv = t[1].Split('='); return (At: double.Parse(t[0]), Cue: kv[0], Value: float.Parse(kv[1])); }).OrderBy(m => m.At).ToList();
			using var session = new OfflineSession(Rate);
			var player = new BinaryVibrance.Lunelle.Music.MusicPlayer(session.Engine, session.Engine.Master);
			foreach (var m in moves.Where(m => m.At == 0))
				player.Set(song.Cues.First(c => c.Name == m.Cue), m.Value);
			player.Play(player.Prepare(song), 0f);
			var frames = (int)(double.Parse(args[2]) * Rate);
			string? last = null;
			for (var done = 0; done < frames; done += 256)
			{
				var now = done / (double)Rate;
				foreach (var m in moves.Where(m => m.At > 0 && m.At <= now && m.At > now - 256.0 / Rate))
				{
					player.Set(song.Cues.First(c => c.Name == m.Cue), m.Value);
					Console.WriteLine($"{now,6:F1}s  {m.Cue} = {m.Value}");
				}
				player.Update();
				session.Render(Math.Min(256, frames - done));
				if ((typeof(BinaryVibrance.Lunelle.Music.MusicPlayer).GetProperty("SectionPlaying", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(player) as BinaryVibrance.Lunelle.Music.Section)?.Name is { } name && name != last)
					Console.WriteLine($"{now,6:F1}s  section {last = name}");
			}
			var l = session.Left();
			var r = session.Right();
			using (var w = new BinaryWriter(File.Create(args[3])))
			{
				w.Write("RIFF"u8); w.Write(36 + l.Length * 4); w.Write("WAVEfmt "u8);
				w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(Rate); w.Write(Rate * 4); w.Write((short)4); w.Write((short)16);
				w.Write("data"u8); w.Write(l.Length * 4);
				for (var i = 0; i < l.Length; i++)
				{
					w.Write((short)Math.Clamp(l[i] * 32767f, -32768f, 32767f));
					w.Write((short)Math.Clamp(r[i] * 32767f, -32768f, 32767f));
				}
			}
			Console.WriteLine($"{args[3]}: peak {Math.Max(l.Max(MathF.Abs), r.Max(MathF.Abs)):F2}");
			break;
		}
	case "catalog":
		{
			// catalog <song> <seconds> <out.wav> [raw]: the SixteenBit project's song as its catalog builds it (its hooks run);
			// "raw" takes its master effects off, for comparing
			var song = SixteenBit.Catalog.Songs.First(s => s.Name == args[1]).Build();
			if (args.Length > 4 && args[4] == "raw")
				song.MasterEffects = [];
			Console.WriteLine($"master effects: {song.MasterEffects.Length}");
			using var session = new OfflineSession(Rate);
			var player = new BinaryVibrance.Lunelle.Music.MusicPlayer(session.Engine, session.Engine.Master);
			player.Play(player.Prepare(song), 0f);
			var frames = (int)(double.Parse(args[2]) * Rate);
			for (var done = 0; done < frames; done += 256)
			{
				player.Update();
				session.Render(Math.Min(256, frames - done));
			}
			var l = session.Left();
			var r = session.Right();
			using (var w = new BinaryWriter(File.Create(args[3])))
			{
				w.Write("RIFF"u8); w.Write(36 + l.Length * 4); w.Write("WAVEfmt "u8);
				w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(Rate); w.Write(Rate * 4); w.Write((short)4); w.Write((short)16);
				w.Write("data"u8); w.Write(l.Length * 4);
				for (var i = 0; i < l.Length; i++)
				{
					w.Write((short)Math.Clamp(l[i] * 32767f, -32768f, 32767f));
					w.Write((short)Math.Clamp(r[i] * 32767f, -32768f, 32767f));
				}
			}
			Console.WriteLine($"{args[3]}: peak {Math.Max(l.Max(MathF.Abs), r.Max(MathF.Abs)):F2}");
			break;
		}
	case "spec":
		{
			// spec <out.png> <seconds> <a.wav> [b.wav...]
			var seconds = double.Parse(args[2]);
			Spectrograms(args[1], [.. args[3..].Select(ReadWav).Select(s => s.AsSpan(0, Math.Min(s.Length, (int)(seconds * Rate))).ToArray())], seconds);
			break;
		}
}

static float[] Render(Patch patch, float note, double hold, double total, float velocity)
{
	using var session = new OfflineSession(Rate);
	var chip = new SynthChip(new ChipOptions { Voices = 4 });
	session.Engine.Play(chip);
	var instrument = chip.AddInstrument(patch);
	session.RenderSeconds(0.01);
	session.Clear();
	chip.Play(instrument, note, velocity, seconds: (float)hold);
	session.RenderSeconds(total);
	return session.Left();
}

static string TopPeaks(float[] s, int ms)
{
	const int n = 16384;
	var win = Rate * 30 / 1000;
	var start = ms * Rate / 1000;
	if (start + win > s.Length) return "-";
	var buf = new Complex[n];
	for (var i = 0; i < win; i++) buf[i] = s[start + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (win - 1)));
	Fft(buf);
	var m = buf.Take(n / 2).Select(c => c.Magnitude).ToArray();
	var hz = (double)Rate / n;
	return string.Join(" ", Enumerable.Range(2, (int)(3000 / hz)).Where(k => k * hz > 30 && m[k] > m[k - 1] && m[k] >= m[k + 1])
		.OrderByDescending(k => m[k]).Take(3).OrderBy(k => k).Select(k => $"{k * hz:F0}"));
}

static void FineSpectrograms(string path, float[][] signals, double seconds)
{
	const int n = 2048, hop = 64, rows = 240, xs = 3, gapRows = 6;
	const double lo = 30, hi = 8000, range = 70;
	var cols = (int)(seconds * Rate / hop);
	var width = cols * xs;
	var height = rows * signals.Length + gapRows * (signals.Length - 1);
	var image = new byte[height, width, 3];
	var window = Enumerable.Range(0, n).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1))).ToArray();
	for (var k = 0; k < signals.Length; k++)
	{
		var s = signals[k];
		var frames = new double[cols][];
		var top = -1e9;
		for (var x = 0; x < cols; x++)
		{
			var buf = new Complex[n];
			// Centred on the column's time, so the hit's start isn't smeared before it
			var at = x * hop - n / 4;
			for (var i = 0; i < n; i++)
				buf[i] = at + i >= 0 && at + i < s.Length ? s[at + i] * window[i] : 0;
			Fft(buf);
			frames[x] = buf.Take(n / 2).Select(c => 20 * Math.Log10(c.Magnitude + 1e-9)).ToArray();
			top = Math.Max(top, frames[x].Max());
		}
		for (var x = 0; x < cols; x++)
			for (var y = 0; y < rows; y++)
			{
				var hz = lo * Math.Pow(hi / lo, 1 - (double)y / (rows - 1));
				var bin = Math.Clamp((int)Math.Round(hz * n / Rate), 1, n / 2 - 1);
				var v = Math.Clamp((frames[x][bin] - top + range) / range, 0, 1);
				var (r, g, b) = Heat(v);
				var py = k * (rows + gapRows) + y;
				for (var dx = 0; dx < xs; dx++) { image[py, x * xs + dx, 0] = r; image[py, x * xs + dx, 1] = g; image[py, x * xs + dx, 2] = b; }
			}
		for (var a = 55.0; a < hi; a *= 2)
		{
			var y = (int)Math.Round((1 - Math.Log(a / lo) / Math.Log(hi / lo)) * (rows - 1)) + k * (rows + gapRows);
			for (var x = 0; x < width; x += 4) { image[y, x, 0] = 110; image[y, x, 1] = 110; image[y, x, 2] = 110; }
		}
		for (var t = 0.0; t < seconds - 0.01; t += 0.02)
		{
			var x = (int)(t * Rate / hop) * xs;
			for (var y = 0; y < 5; y++) { var py = k * (rows + gapRows) + y; image[py, x, 0] = 255; image[py, x, 1] = 255; image[py, x, 2] = 255; }
		}
	}
	WritePng(path, image);
}

static double[] Loudness(float[] s, double seconds)
{
	const int frame = Rate / 100;
	var n = (int)Math.Min(s.Length / frame, seconds * 100);
	var o = new double[n];
	for (var i = 0; i < n; i++)
	{
		double sum = 0;
		for (var j = 0; j < frame; j++) sum += (double)s[i * frame + j] * s[i * frame + j];
		o[i] = Math.Max(-90, 10 * Math.Log10(sum / frame + 1e-12));
	}
	return o;
}

// The spectral centroid every 40 ms (a 2048-point FFT)
static double[] Centroids(float[] s, double seconds)
{
	const int n = 2048, hop = Rate / 25;
	var count = (int)Math.Min((s.Length - n) / hop, seconds * 25);
	var o = new double[Math.Max(0, count)];
	for (var k = 0; k < o.Length; k++)
	{
		var buf = new Complex[n];
		for (var i = 0; i < n; i++) buf[i] = s[k * hop + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)));
		Fft(buf);
		double tot = 0, cen = 0;
		for (var i = 1; i < n / 2; i++) { var p = buf[i].Magnitude * buf[i].Magnitude; tot += p; cen += p * i * Rate / (double)n; }
		o[k] = tot > 0 ? cen / tot : 0;
	}
	return o;
}

static double Correlation(double[] a, double[] b)
{
	var n = Math.Min(a.Length, b.Length);
	double ma = a.Take(n).Average(), mb = b.Take(n).Average(), num = 0, da = 0, db = 0;
	for (var i = 0; i < n; i++) { num += (a[i] - ma) * (b[i] - mb); da += (a[i] - ma) * (a[i] - ma); db += (b[i] - mb) * (b[i] - mb); }
	return da > 0 && db > 0 ? num / Math.Sqrt(da * db) : 0;
}

static double[] Profile(float[] s, double f0)
{
	double[] times = [0.05, 0.3, 1.0];
	var list = new List<double>();
	foreach (var t in times)
	{
		var mags = Enumerable.Range(1, 12).Select(m => Goertzel(s, (int)(t * Rate), 4096, f0 * m)).ToArray();
		var max = mags.Max() + 1e-12;
		list.AddRange(mags.Select(m => Math.Max(-50, 20 * Math.Log10(m / max + 1e-9))));
	}
	return [.. list];
}

static double Distance(double[] a, double[] b) => Math.Sqrt(a.Zip(b, (x, y) => (x - y) * (x - y)).Average());

static void Harmonics(string label, float[] s, double f0)
{
	double[] times = [0.02, 0.1, 0.3, 0.8, 2.0];
	double[] mults = [0.5, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 14, 16];
	Console.WriteLine($"  {label,-8} dB re strongest   " + string.Join(" ", mults.Select(m => $"{m,5}")));
	foreach (var t in times)
	{
		var start = (int)(t * Rate);
		const int n = 4096;
		if (start + n > s.Length) continue;
		var mags = mults.Select(m => Goertzel(s, start, n, f0 * m)).ToArray();
		var max = mags.Max();
		var rms = Math.Sqrt(s.Skip(start).Take(n).Average(x => (double)x * x));
		Console.WriteLine($"  t={t,4:F2}s rms {20 * Math.Log10(rms + 1e-9),6:F1} |  " + string.Join(" ", mags.Select(m => $"{Math.Max(-60, 20 * Math.Log10(m / max + 1e-9)),5:F0}")));
	}
}

static void Envelope(string label, float[] s)
{
	var peak = 0.0;
	var levels = new List<double>();
	for (var i = 0; i + 441 <= s.Length; i += 441)
	{
		var r = Math.Sqrt(s.Skip(i).Take(441).Average(x => (double)x * x));
		levels.Add(r);
		peak = Math.Max(peak, r);
	}
	var marks = new[] { 1, 3, 5, 10, 20, 30, 50, 80, 120, 200, 300 };
	Console.WriteLine($"  {label,-8} level (dB re peak) at ms: " + string.Join(" ", marks.Where(m => m < levels.Count).Select(m => $"{m * 10}:{20 * Math.Log10(levels[m] / peak + 1e-9):F0}")));
}

static double Goertzel(float[] s, int start, int n, double hz)
{
	var w = 2 * Math.PI * hz / Rate;
	var c = 2 * Math.Cos(w);
	double s1 = 0, s2 = 0;
	for (var i = 0; i < n; i++)
	{
		var win = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1));
		var v = s[start + i] * win + c * s1 - s2;
		s2 = s1;
		s1 = v;
	}
	return Math.Sqrt(s1 * s1 + s2 * s2 - c * s1 * s2);
}

static double Pitch(float[] s, double near)
{
	// The strongest of 400 candidates within a semitone either side, a little after the attack
	var start = Math.Min((int)(0.1 * Rate), Math.Max(0, s.Length - 8192));
	var best = near;
	var bestMag = 0.0;
	for (var k = -200; k <= 200; k++)
	{
		var hz = near * Math.Pow(2, k / 2400.0);
		var m = Goertzel(s, start, Math.Min(8192, s.Length - start), hz);
		if (m > bestMag) { bestMag = m; best = hz; }
	}
	return best;
}

static void Spectrograms(string path, float[][] signals, double seconds)
{
	const int n = 4096, hop = 256, rows = 300;
	var width = (int)(seconds * Rate / hop);
	var height = rows * signals.Length + 4 * (signals.Length - 1);
	var image = new byte[height, width, 3];
	const double lo = 40, hi = 14000;
	var window = Enumerable.Range(0, n).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1))).ToArray();
	for (var k = 0; k < signals.Length; k++)
	{
		var s = signals[k];
		var peak = s.Max(MathF.Abs) + 1e-9f;
		var frames = new double[width][];
		var top = -1e9;
		for (var x = 0; x < width; x++)
		{
			var buf = new Complex[n];
			var at = x * hop;
			for (var i = 0; i < n; i++)
				buf[i] = at + i < s.Length ? s[at + i] / peak * window[i] : 0;
			Fft(buf);
			frames[x] = buf.Take(n / 2).Select(c => 20 * Math.Log10(c.Magnitude + 1e-9)).ToArray();
			top = Math.Max(top, frames[x].Max());
		}
		for (var x = 0; x < width; x++)
			for (var y = 0; y < rows; y++)
			{
				var hz = lo * Math.Pow(hi / lo, 1 - (double)y / (rows - 1));
				var bin = Math.Clamp((int)Math.Round(hz * n / Rate), 0, n / 2 - 1);
				var db = frames[x][bin] - top;           // 0 at the loudest
				var v = Math.Clamp((db + 80) / 80, 0, 1);   // 80 dB of range
				var (r, g, b) = Heat(v);
				var py = k * (rows + 4) + y;
				image[py, x, 0] = r; image[py, x, 1] = g; image[py, x, 2] = b;
			}
	}
	// Faint lines at each octave of A, and a white mark every 100 ms along the top
	for (var k = 0; k < signals.Length; k++)
		for (var a = 55.0; a < hi; a *= 2)
		{
			var y = (int)Math.Round((1 - Math.Log(a / lo) / Math.Log(hi / lo)) * (rows - 1)) + k * (rows + 4);
			for (var x = 0; x < width; x += 3) { image[y, x, 0] = 90; image[y, x, 1] = 90; image[y, x, 2] = 90; }
		}
	for (var t = 0.0; t < seconds - 0.05; t += 0.1)
	{
		var x = (int)(t * Rate / hop);
		for (var y = 0; y < 6; y++) { image[y, x, 0] = 255; image[y, x, 1] = 255; image[y, x, 2] = 255; }
	}
	WritePng(path, image);
}

static (byte, byte, byte) Heat(double v)
{
	// Black, purple, orange, yellow-white
	double r = Math.Clamp(v * 2.2 - 0.2, 0, 1), g = Math.Clamp(v * 2 - 0.9, 0, 1), b = Math.Clamp(v < 0.4 ? v * 1.8 : 0.72 - (v - 0.4) * 1.2 + Math.Max(0, v - 0.85) * 4, 0, 1);
	return ((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
}

static void Fft(Complex[] a)
{
	var n = a.Length;
	for (int i = 1, j = 0; i < n; i++)
	{
		var bit = n >> 1;
		for (; (j & bit) != 0; bit >>= 1) j ^= bit;
		j ^= bit;
		if (i < j) (a[i], a[j]) = (a[j], a[i]);
	}
	for (var len = 2; len <= n; len <<= 1)
	{
		var w = Complex.FromPolarCoordinates(1, -2 * Math.PI / len);
		for (var i = 0; i < n; i += len)
		{
			Complex wn = 1;
			for (var j = 0; j < len / 2; j++)
			{
				var u = a[i + j];
				var v = a[i + j + len / 2] * wn;
				a[i + j] = u + v;
				a[i + j + len / 2] = u - v;
				wn *= w;
			}
		}
	}
}

static float[] ReadWav(string path)
{
	var audio = AudioDecoder.DecodeWav(File.ReadAllBytes(path));
	var ch = audio.Channels;
	var mono = new float[audio.Samples.Length / ch];
	for (var i = 0; i < mono.Length; i++)
		mono[i] = audio.Samples[i * ch];
	if (audio.SampleRate == Rate)
		return mono;
	var step = (double)audio.SampleRate / Rate;
	var outp = new float[(int)(mono.Length / step)];
	for (var i = 0; i < outp.Length; i++)
	{
		var x = i * step;
		var j = (int)x;
		var f = (float)(x - j);
		outp[i] = j + 1 < mono.Length ? mono[j] * (1 - f) + mono[j + 1] * f : mono[j];
	}
	return outp;
}

static void WriteWav(string path, float[] samples)
{
	using var w = new BinaryWriter(File.Create(path));
	w.Write("RIFF"u8); w.Write(36 + samples.Length * 2); w.Write("WAVEfmt "u8);
	w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
	w.Write("data"u8); w.Write(samples.Length * 2);
	foreach (var s in samples) w.Write((short)Math.Clamp(s * 32767f, -32768f, 32767f));
}

static void WritePng(string path, byte[,,] image)
{
	int h = image.GetLength(0), w = image.GetLength(1);
	var raw = new MemoryStream();
	for (var y = 0; y < h; y++)
	{
		raw.WriteByte(0);
		for (var x = 0; x < w; x++) { raw.WriteByte(image[y, x, 0]); raw.WriteByte(image[y, x, 1]); raw.WriteByte(image[y, x, 2]); }
	}
	var z = new MemoryStream();
	using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) raw.WriteTo(zs);
	using var f = File.Create(path);
	f.Write([137, 80, 78, 71, 13, 10, 26, 10]);
	void Chunk(string type, byte[] data)
	{
		var len = BitConverter.GetBytes(data.Length); Array.Reverse(len); f.Write(len);
		var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
		f.Write(td);
		var crc = BitConverter.GetBytes(Crc(td)); Array.Reverse(crc); f.Write(crc);
	}
	var ihdr = new byte[13];
	void Be(int at, int v) { ihdr[at] = (byte)(v >> 24); ihdr[at + 1] = (byte)(v >> 16); ihdr[at + 2] = (byte)(v >> 8); ihdr[at + 3] = (byte)v; }
	Be(0, w); Be(4, h); ihdr[8] = 8; ihdr[9] = 2;
	Chunk("IHDR", ihdr);
	Chunk("IDAT", z.ToArray());
	Chunk("IEND", []);
}

static uint Crc(byte[] data)
{
	var c = 0xFFFFFFFFu;
	foreach (var b in data)
	{
		c ^= b;
		for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
	}
	return ~c;
}
