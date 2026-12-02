using BinaryVibrance.Lunelle.Music;

namespace SixteenBit.Songs;

static partial class MeadowRun
{
	// The song file's "hooks": ["ConsoleOutput"], run once the rest is built: the console's output stage on its master
	static partial void ConsoleOutput(Song song, Section intro, Section stroll, Section run, Section bridge, Section sprint, Section dive, Section depths, Section surface) =>
		Catalog.UseConsoleOutput(song);
}
