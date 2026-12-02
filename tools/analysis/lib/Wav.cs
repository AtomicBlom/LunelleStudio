using System.Text;

namespace Analysis;

/// <summary>PCM WAV files: 8- or 16-bit in, mixed to mono; 16-bit mono out.</summary>
public static class Wav
{
	/// <summary>The file's samples, mono (the channels' mean), and its rate.</summary>
	public static (double[] Samples, int Rate) Read(string path)
	{
		var data = File.ReadAllBytes(path);
		if (data.Length < 12 || Encoding.ASCII.GetString(data, 0, 4) != "RIFF" || Encoding.ASCII.GetString(data, 8, 4) != "WAVE")
			throw new InvalidDataException($"{path} isn't a WAV file");
		int channels = 0, rate = 0, bits = 0;
		for (var at = 12; at + 8 <= data.Length;)
		{
			var id = Encoding.ASCII.GetString(data, at, 4);
			var size = BitConverter.ToInt32(data, at + 4);
			var body = at + 8;
			if (id == "fmt ")
			{
				channels = BitConverter.ToInt16(data, body + 2);
				rate = BitConverter.ToInt32(data, body + 4);
				bits = BitConverter.ToInt16(data, body + 14);
			}
			else if (id == "data")
			{
				if (bits != 8 && bits != 16)
					throw new InvalidDataException($"{path}: {bits}-bit samples (8 or 16 only)");
				var width = bits / 8;
				var frames = Math.Min(size, data.Length - body) / (width * channels);
				var mono = new double[frames];
				for (var f = 0; f < frames; f++)
				{
					var sum = 0.0;
					for (var c = 0; c < channels; c++)
					{
						var p = body + (f * channels + c) * width;
						sum += bits == 16 ? BitConverter.ToInt16(data, p) / 32768.0 : (data[p] - 128) / 128.0;
					}
					mono[f] = sum / channels;
				}
				return (mono, rate);
			}
			at = body + size + (size & 1);
		}
		throw new InvalidDataException($"{path} has no sample data");
	}

	/// <summary>16-bit mono at <paramref name="rate"/>, clipped to full scale.</summary>
	public static void Write(string path, ReadOnlySpan<double> samples, int rate = Dsp.Fs)
	{
		using var w = new BinaryWriter(File.Create(path));
		w.Write("RIFF"u8);
		w.Write(36 + samples.Length * 2);
		w.Write("WAVEfmt "u8);
		w.Write(16);
		w.Write((short)1);
		w.Write((short)1);
		w.Write(rate);
		w.Write(rate * 2);
		w.Write((short)2);
		w.Write((short)16);
		w.Write("data"u8);
		w.Write(samples.Length * 2);
		foreach (var s in samples)
			w.Write((short)Math.Clamp(Math.Round(s * 32767), -32768, 32767));
	}
}
