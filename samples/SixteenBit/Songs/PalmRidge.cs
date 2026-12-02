using BinaryVibrance.Lunelle.Music;

namespace SixteenBit.Songs;

static partial class PalmRidge
{
	// The song file's "hooks": ["ConsoleOutput"], run once the rest is built: the console's output stage on its master
	static partial void ConsoleOutput(Song song, Section intro, Section cruise, Section hilltop, Section boost, Section dive, Section lagoon, Section surface) =>
		Catalog.UseConsoleOutput(song);
}
