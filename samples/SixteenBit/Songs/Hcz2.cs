using BinaryVibrance.Lunelle.Music;

namespace SixteenBit.Songs;

static partial class Hcz2
{
	// The song file's "hooks": ["ConsoleOutput"], run once the rest is built: the console's output stage on its master
	static partial void ConsoleOutput(Song song, Section intro, Section a, Section b, Section c) =>
		Catalog.UseConsoleOutput(song);
}
