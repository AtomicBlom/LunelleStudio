namespace BinaryVibrance.LunelleStudio.Tests;

/// <summary>
/// The disk heard where there is no <see cref="FileSystemWatcher"/> (an iPhone's or iPad's app): a watch hears the writes
/// and removals made through the files under its folder, in its folders too, and nothing outside it or once it ends.
/// </summary>
public class DiskFilesTests
{
	[Test]
	public void Hearing_only_its_own_writes_a_watch_hears_those_under_its_folder_until_it_ends()
	{
		var home = Path.Combine(Path.GetTempPath(), "lunelle-studio-disk-" + Guid.NewGuid().ToString("N")[..8]);
		try
		{
			var files = new DiskFiles(hearsOwnWritesOnly: true);
			var project = Path.Combine(home, "Tunes");
			var heard = new List<string>();
			var watch = files.Watch(project, heard.Add);

			var song = Path.Combine(project, "Songs", "a.song.json");
			var sample = Path.Combine(project, "Kits", "drums", "kick.wav");
			files.WriteText(song, "{}");
			files.WriteBytes(sample, [1, 2, 3]);
			files.Delete(song);
			// Removing what isn't there changes nothing, and a folder whose name only begins the same is another's
			files.Delete(song);
			files.WriteText(Path.Combine(home, "Tunes (2)", "Songs", "b.song.json"), "{}");
			heard.ShouldBe([Path.GetFullPath(song), Path.GetFullPath(sample), Path.GetFullPath(song)]);

			watch.Dispose();
			files.WriteText(song, "{}");
			heard.Count.ShouldBe(3);
		}
		finally
		{
			if (Directory.Exists(home))
				Directory.Delete(home, true);
		}
	}
}
