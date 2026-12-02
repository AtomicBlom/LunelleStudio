using BinaryVibrance.Lunelle.Music;

namespace SixteenBit.Songs;

static partial class JadeCoast
{
	// The song file's "hooks": ["ConsoleOutput"], run once the rest is built: the console's output stage on its master
	static partial void ConsoleOutput(Song song, Section intro, Section a, Section b, Section c, Section aAct2, Section bAct2, Section cAct2, Section lagoon) =>
		Catalog.UseConsoleOutput(song);
}
