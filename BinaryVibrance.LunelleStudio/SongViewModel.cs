using BinaryVibrance.Lunelle.Music;

namespace BinaryVibrance.LunelleStudio;

/// <summary>The song itself, for the inspector: its tempo, and the key and scale it is written in.</summary>
public sealed class SongViewModel : ViewModel
{
	private readonly Workbench _workbench;

	internal SongViewModel(Workbench workbench, Song song)
	{
		_workbench = workbench;
		Name = song.Name;
		Tempo = song.Tempo;
		Root = SongFile.ScaleRoots[(((int)song.Scale.Root % 12) + 12) % 12];
		ScaleName = song.Scale.Name;
		Meter = song.Meter.ToString();
	}

	/// <summary>Its name.</summary>
	public string Name { get; }

	/// <summary>Its tempo, in beats a minute.</summary>
	public double Tempo { get; }

	/// <summary>Its key's root: "C", "F#".</summary>
	public string Root { get; }

	/// <summary>Its scale over that root: "major", "dorian".</summary>
	public string ScaleName { get; }

	/// <summary>Its time signature: "4/4".</summary>
	public string Meter { get; }

	/// <summary>Whether it is what the inspector shows.</summary>
	public bool IsInspected
	{
		get;
		internal set => Set(ref field, value);
	}

	/// <summary>Whether the song is a file the workbench edits, so its tempo and scale can be changed.</summary>
	public bool CanEdit => _workbench.CanEditSong;

	/// <summary>Its own patterns, which its parts, pieces, fills and lead-ins name.</summary>
	public IReadOnlyList<SongPatternInfo> Patterns => _workbench.SongPatterns();

	/// <summary>Renames one of its own patterns and every place that names it; why it can't be, or null.</summary>
	public string? RenamePattern(string name, string newName) => _workbench.RenameSongPattern(name, newName);

	/// <summary>Deletes one of its own patterns that nothing plays; why it can't be, or null.</summary>
	public string? DeletePattern(string name) => _workbench.DeleteSongPattern(name);

	/// <summary>Moves one of its own patterns out to the project's; why it can't be, or null.</summary>
	public string? MovePatternToProject(string name) => _workbench.MoveSongPatternToProject(name);

	/// <summary>Sets its tempo, in beats a minute.</summary>
	public void SetTempo(double bpm) => _workbench.SetTempo(bpm);

	/// <summary>Sets its key and scale: a root of <see cref="SongFile.ScaleRoots"/>, a scale of <see cref="SongFile.ScaleNames"/>.</summary>
	public void SetScale(string root, string scale) => _workbench.SetScale(root, scale);
}
