using BinaryVibrance.Vysara;
using BinaryVibrance.Vysara.Controls;
using BinaryVibrance.Vysara.Controls.Primitives;

namespace BinaryVibrance.LunelleStudio.App;

// The iPhone's and iPad's studio: music files alone in the app's Documents folder, as the browser's are in its storage,
// and nothing compiled. Its one project is saved as a .lunelle file and replaced by one, from two buttons at the
// transport's end, as the browser's is. The host shows no file picker: the Files app is how a file comes and goes, in
// Lunelle Studio there. Rendered exports go beside the music too.
public sealed partial class WorkbenchApp
{
	// Where the Files app shows what the app keeps
	private const string FilesApp = "the Files app, under On My iPhone (or iPad)";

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
			return Task.FromResult($"Saved {string.Join(", ", files.Select(f => f.Name))} in Lunelle Studio/Exports, which {FilesApp} shows.");
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return Task.FromResult($"The files couldn't be saved: {ex.Message}");
		}
	}

	partial void AddControls(WorkbenchView view)
	{
		var extras = view.TransportExtras;
		extras.Children.Add(Button("export", "Save this music as a .lunelle file in Lunelle Studio, where the Files app shows it", Export));
		Button? import = null;
		import = Button("import", "Open a .lunelle file from Lunelle Studio in place of this music", () => ShowImports(import!));
		extras.Children.Add(import);
	}

	// The music as a .lunelle file in Documents/Lunelle Studio, named for it: over the one exported before, if there is one
	private void Export()
	{
		var name = MusicArchive.FileName(_folder?.Current?.Name ?? Name);
		try
		{
			Directory.CreateDirectory(StudioHome.Folder);
			File.WriteAllBytes(Path.Combine(StudioHome.Folder, name), MusicArchive.Pack(_files, projectPath));
			_workbench.ReportStatus($"saved {name} in Lunelle Studio, which {FilesApp} shows");
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_workbench.ReportStatus($"{name} couldn't be saved: {ex.Message}");
		}
	}

	// The project's files the Files app has put where the studio looks: the app's Documents folder, and Lunelle Studio in it
	private static List<string> Archives()
	{
		string[] folders = [Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), StudioHome.Folder];
		return [.. folders.Where(Directory.Exists)
			.SelectMany(folder => Directory.EnumerateFiles(folder))
			.Where(file => Path.GetExtension(file).ToLowerInvariant() is MusicArchive.Extension or ".zip")
			.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)];
	}

	// The files there are to open, each in place of the music here at a second tap, as the browser asks before it does
	private void ShowImports(Button anchor)
	{
		var column = new StackPanel { Orientation = Orientation.Vertical };
		var flyout = new Flyout { Content = column, Placement = FlyoutPlacementMode.Bottom };
		var said = new TextBlock { FontSize = 11f, TextWrapping = TextWrapping.Wrap, Width = 260f };
		column.Children.Add(new TextBlock { Text = "Open a .lunelle file", FontSize = 12f, Margin = new Thickness(0f, 0f, 0f, 6f) });
		var archives = Archives();
		if (archives.Count == 0)
			said.Text = $"None here yet: put one in Lunelle Studio with {FilesApp}.";
		Button? armed = null;
		foreach (var path in archives)
		{
			var file = Path.GetFileName(path);
			var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 2f, 0f, 0f) };
			row.Children.Add(new TextBlock { Text = file, FontSize = 12f, Width = 190f, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
			Button? open = null;
			open = Button("open", $"Open {file} in place of this music", () =>
			{
				if (armed != open)
				{
					if (armed is not null)
						Label(armed, "open");
					armed = open;
					Label(open!, "replace");
					said.Text = $"Open {file} in place of the music here? Save and export this music first to keep it.";
					return;
				}
				flyout.Hide();
				Import(path);
			});
			row.Children.Add(open);
			column.Children.Add(row);
		}
		column.Children.Add(said);
		flyout.ShowAt(anchor);
	}

	// A button's text (Button), as a tap arms it
	private static void Label(Button button, string text) => ((TextBlock)button.Content!).Text = text;

	// The music here replaced by the file's (MusicArchive.Replace), as the browser's import replaces it, and the edits
	// since the last save dropped with it, so none stands over the new files
	private void Import(string path)
	{
		var file = Path.GetFileName(path);
		try
		{
			var count = MusicArchive.Replace(_files, projectPath, File.ReadAllBytes(path));
			_workbench.Revert();
			_workbench.ReportStatus($"opened {file}: {count} files");
		}
		catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
		{
			_workbench.ReportStatus($"{file} couldn't be opened: {ex.Message}");
		}
	}
}
