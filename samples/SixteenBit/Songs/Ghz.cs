using BinaryVibrance.Lunelle.Music;

namespace SixteenBit.Songs;

static partial class Ghz
{
	// The song file's "hooks": ["ConsoleOutput"], run once the rest is built: the console's output stage on its master
	static partial void ConsoleOutput(Song song, Section intro1, Section intro2, Section a, Section b, Section c, Section a2, Section b2, Section c2) =>
		Catalog.UseConsoleOutput(song);
}
