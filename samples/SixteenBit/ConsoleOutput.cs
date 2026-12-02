using BinaryVibrance.Sirrow;

namespace SixteenBit;

/// <summary>
/// A 16-bit console's output stage, after its FM chip: the chip's DAC, coarse at 9 bits, with the gap a discrete YM2612
/// leaves either side of zero (the "ladder effect", which roughens quiet sounds most), then the console's own low-pass,
/// a single pole near 3.4 kHz on the first model. Put it last, over the whole song.
/// </summary>
/// <remarks>
/// The real chip has a DAC per channel and mixes them after; this quantises the song's mix, which is close for a quiet
/// part playing alone and gentler where many play at once.
/// </remarks>
public sealed class ConsoleOutput : AudioEffect
{
	private float _left, _right;

	/// <summary>The DAC's resolution in bits, sign included. Default 9, as the chip's; 16 or more is as good as off.</summary>
	public AudioParameter Bits { get; } = new(9f);

	/// <summary>
	/// The gap either side of zero, in the DAC's steps: each output is moved this far away from zero, so the smallest are a
	/// step and a half apart. Default 0.5; 0 for a clean DAC (the later consoles' integrated chip).
	/// </summary>
	public AudioParameter Ladder { get; } = new(0.5f);

	/// <summary>The low-pass's cutoff in hertz. Default 3390, the first model's; 0 for none.</summary>
	public AudioParameter CutoffHz { get; } = new(3390f);

	/// <inheritdoc/>
	public override void Process(Span<float> left, Span<float> right)
	{
		var levels = MathF.Pow(2f, Math.Clamp(Bits.Snap(), 2f, 24f) - 1f);
		var step = 1f / levels;
		var gap = Ladder.Snap() * step;
		var cutoff = CutoffHz.Snap();
		var pole = cutoff > 0f ? 1f - MathF.Exp(-2f * MathF.PI * MathF.Min(cutoff, SampleRate * 0.45f) / SampleRate) : 1f;
		Run(left, ref _left, step, gap, pole);
		Run(right, ref _right, step, gap, pole);
	}

	private static void Run(Span<float> samples, ref float state, float step, float gap, float pole)
	{
		var y = state;
		for (var s = 0; s < samples.Length; s++)
		{
			// The DAC: the nearest of its levels, moved away from zero by the gap (silence left silent, where the chip would
			// give the gap as a constant offset)
			var x = Math.Clamp(samples[s], -1f, 1f);
			var q = MathF.Round(x / step) * step;
			if (x != 0f)
				q += x > 0f ? gap : -gap;
			// The console's low-pass after it
			y += (q - y) * pole;
			samples[s] = y;
		}
		state = y;
	}
}
