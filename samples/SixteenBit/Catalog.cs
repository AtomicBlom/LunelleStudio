using BinaryVibrance.Lunelle.Chip;
using BinaryVibrance.Lunelle.Music;

[assembly: MusicCatalog(typeof(SixteenBit.Catalog))]

namespace SixteenBit;

/// <summary>
/// What the workbench finds in this project: its songs, patches and kits, each a factory it calls again after every
/// save. A song or a patch is a file (Songs/, Patches/) the generator makes a member of: Songs.Ehz.Build, Patches.Files.
/// </summary>
public static class Catalog
{
	public static IReadOnlyList<(string Name, Func<Song> Build)> Songs { get; } =
		[("ehz", SixteenBit.Songs.Ehz.Build), ("ghz", SixteenBit.Songs.Ghz.Build),
		 ("meadow-run", SixteenBit.Songs.MeadowRun.Build), ("palm-ridge", SixteenBit.Songs.PalmRidge.Build),
		 ("jade-coast", SixteenBit.Songs.JadeCoast.Build), ("verdant-valley", SixteenBit.Songs.VerdantValley.Build),
		 ("hcz1", SixteenBit.Songs.Hcz1.Build), ("hcz2", SixteenBit.Songs.Hcz2.Build)];

	public static IReadOnlyList<(string Name, Func<Patch> Build)> Patches { get; } = SixteenBit.Patches.Files;

	public static IReadOnlyList<(string Name, Func<DrumKit> Build)> Kits { get; } =
		[("ehz-drums", () => SixteenBit.Kits.EhzDrums), ("ghz-drums", () => SixteenBit.Kits.GhzDrums), ("hcz1-drums", () => SixteenBit.Kits.Hcz1Drums), ("hcz2-drums", () => SixteenBit.Kits.Hcz2Drums), ("bonus-drums", () => SixteenBit.Kits.BonusDrums)];

	public static IReadOnlyList<CueBase> Cues { get; } = [];

	/// <summary>The effect a song's "ConsoleOutput" hook puts on its master, last.</summary>
	internal static void UseConsoleOutput(Song song) => song.MasterEffects = [.. song.MasterEffects, () => new ConsoleOutput()];
}
