namespace BinaryVibrance.LunelleStudio.App;

// The iPhone's and iPad's studio: music files alone in the app's Documents folder, as the browser's are in its storage,
// and nothing compiled. Rendered exports go beside the music there, where the Files app shows them.
public sealed partial class WorkbenchApp
{
	private partial bool ProjectHasMusic() => false;

	// Rendered files into Documents/Lunelle Studio/Exports, one each
	private partial Task<string> DeliverAsync(IReadOnlyList<(string Name, byte[] Bytes)> files)
	{
		var folder = Path.Combine(StudioHome.Folder, "Exports");
		try
		{
			Directory.CreateDirectory(folder);
			foreach (var (name, bytes) in files)
				File.WriteAllBytes(Path.Combine(folder, name), bytes);
			return Task.FromResult($"Saved {string.Join(", ", files.Select(f => f.Name))} in Lunelle Studio/Exports, which the Files app shows under On My iPhone (or iPad).");
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return Task.FromResult($"The files couldn't be saved: {ex.Message}");
		}
	}
}
