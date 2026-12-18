namespace BinaryVibrance.LunelleStudio;

/// <summary>
/// Where the workbench reads and writes a project's files (its songs, patches and what it was doing): the disk on the
/// desktop (<see cref="DiskFiles"/>), or wherever a host keeps them, such as a browser's storage. Paths are as the catalog
/// gives them.
/// </summary>
public interface IMusicFiles
{
	/// <summary>Whether <paramref name="path"/> is a file there.</summary>
	bool Exists(string path);

	/// <summary>The file's text.</summary>
	/// <exception cref="IOException">It isn't there or can't be read.</exception>
	string ReadText(string path);

	/// <summary>The file's bytes.</summary>
	/// <exception cref="IOException">It isn't there or can't be read.</exception>
	byte[] ReadBytes(string path);

	/// <summary>Writes the file, making the folders it is in if need be.</summary>
	/// <exception cref="IOException">It can't be written.</exception>
	void WriteText(string path, string text);

	/// <summary>Writes the file's bytes (a kit's samples), making the folders it is in if need be.</summary>
	/// <exception cref="IOException">It can't be written.</exception>
	void WriteBytes(string path, byte[] bytes);

	/// <summary>
	/// Every file under <paramref name="folder"/>, in its folders too, as paths relative to it with <c>/</c> between
	/// folders; none when there is no such folder.
	/// </summary>
	IEnumerable<string> List(string folder);

	/// <summary>Removes the file at <paramref name="path"/>, if it is there.</summary>
	void Delete(string path);

	/// <summary>
	/// Calls <paramref name="changed"/> with a file's full path whenever a file under <paramref name="folder"/> is written,
	/// made, removed or renamed, until the result is disposed. Where the host can watch its files, that is by the
	/// workbench or anything else; where it can't (an iPhone's or iPad's app, the browser), by these files alone, and the
	/// host reads the folder again as it comes back on screen (<see cref="WorkbenchFolder.ReadAgain"/>). It may be called on
	/// any thread.
	/// </summary>
	IDisposable Watch(string folder, Action<string> changed);
}

/// <summary>The files on disk.</summary>
public sealed class DiskFiles : IMusicFiles
{
	/// <summary>The one there is.</summary>
	/// <remarks>
	/// It hears only its own writes where there is no <see cref="FileSystemWatcher"/>: an iPhone's or iPad's app, tvOS and
	/// the browser. A Mac Catalyst app, which says it is iOS too, has one.
	/// </remarks>
	public static DiskFiles Instance { get; } = new(hearsOwnWritesOnly: (OperatingSystem.IsIOS() && !OperatingSystem.IsMacCatalyst()) || OperatingSystem.IsTvOS() || OperatingSystem.IsBrowser());

	// The disk as the platform can watch it (Instance), or heard only through these files, as a test chooses
	internal DiskFiles(bool hearsOwnWritesOnly) => HearsOwnWritesOnly = hearsOwnWritesOnly;

	/// <inheritdoc/>
	public bool Exists(string path) => File.Exists(path);

	// Where there is no FileSystemWatcher, Watch hears the writes and removals made here, under these
	private bool HearsOwnWritesOnly { get; }

	private readonly Lock _gate = new();
	private readonly List<(string Folder, Action<string> Changed)> _watches = [];

	// A write or removal at `path`, told to the watches it is under, where Watch hears only these
	private void Heard(string path)
	{
		if (!HearsOwnWritesOnly)
			return;
		var full = Path.GetFullPath(path);
		(string Folder, Action<string> Changed)[] watches;
		lock (_gate)
			watches = [.. _watches];
		foreach (var (folder, changed) in watches)
		{
			if (full.StartsWith(folder, StringComparison.Ordinal))
				changed(full);
		}
	}

	private sealed class Unwatch(Action undo) : IDisposable
	{
		public void Dispose() => undo();
	}

	/// <inheritdoc/>
	public string ReadText(string path) => File.ReadAllText(path);

	/// <inheritdoc/>
	public byte[] ReadBytes(string path) => File.ReadAllBytes(path);

	/// <inheritdoc/>
	public void WriteText(string path, string text)
	{
		if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder)
			Directory.CreateDirectory(folder);
		File.WriteAllText(path, text);

		Heard(path);
	}

	/// <inheritdoc/>
	public void WriteBytes(string path, byte[] bytes)
	{
		if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder)
			Directory.CreateDirectory(folder);
		File.WriteAllBytes(path, bytes);

		Heard(path);
	}

	/// <inheritdoc/>
	public void Delete(string path)
	{
		if (!File.Exists(path))
			return;
		File.Delete(path);
		Heard(path);
	}

	/// <inheritdoc/>
	public IEnumerable<string> List(string folder)
	{
		var root = Path.GetFullPath(folder);
		return Directory.Exists(root)
			? Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
			: [];
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Where the platform can't watch the disk (an iPhone's or iPad's app, tvOS, the browser: no <see cref="FileSystemWatcher"/>),
	/// only the workbench's own writes and removals through these files are heard, as <c>BrowserFiles</c> hears them; a change
	/// another app makes to the folder is read as the studio comes back on screen (<see cref="WorkbenchFolder.ReadAgain"/>), or
	/// when the project next opens.
	/// </remarks>
	public IDisposable Watch(string folder, Action<string> changed)
	{
		if (HearsOwnWritesOnly)
		{
			var watch = (Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar, changed);
			lock (_gate)
				_watches.Add(watch);
			return new Unwatch(() =>
			{
				lock (_gate)
					_watches.Remove(watch);
			});
		}
		var watcher = new FileSystemWatcher(Path.GetFullPath(folder))
		{
			IncludeSubdirectories = true,
			NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName,
		};
		watcher.Changed += (_, e) => changed(e.FullPath);
		watcher.Created += (_, e) => changed(e.FullPath);
		watcher.Deleted += (_, e) => changed(e.FullPath);
		watcher.Renamed += (_, e) => changed(e.FullPath);
		watcher.EnableRaisingEvents = true;
		return watcher;
	}
}
