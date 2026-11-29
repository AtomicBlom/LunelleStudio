using BinaryVibrance.Lunelle.Format;

namespace BinaryVibrance.LunelleStudio;

// A library's sound tried as the project's own before it is: a draft, written as the entry it would be (based on the
// sound, overrides.md §2) so the designer and the song hear it as it changes, then kept, or discarded with everything it
// wrote put back
public sealed partial class Workbench
{
	// The draft: the sound, the entry written for it, the manifest as it was before (null for none), and the track of a
	// song that plays it while it is tried
	private sealed record DraftSound(Preset Sound, string Path, string Manifest, string? ManifestBefore, string? Song, string? Track);

	private DraftSound? _draft;

	/// <summary>
	/// Opens <paramref name="sound"/> from the library to change before the project has it: a draft, an entry of the
	/// project's based on it, heard on the keys (and, given <paramref name="track"/>, played by that track of the open
	/// song), which <see cref="KeepDraft"/> keeps and <see cref="DiscardDraft"/> takes out again with everything it
	/// changed. One the project has already opens as it is. A draft already open is kept. Why it can't be, or null.
	/// </summary>
	public string? DraftPreset(Preset sound, string? track = null)
	{
		ArgumentNullException.ThrowIfNull(sound);
		var song = track is not null && CanEditSong && _songIndex >= 0 ? _catalog.Songs[_songIndex].Name : null;
		if (sound.IsKit ? Index(_catalog.Kits, sound.Name) >= 0 : Index(_catalog.Patches, sound.Name) >= 0)
		{
			if (AddPreset(sound) is { } opened)
				return opened;
			if (song is not null)
				SetInstrument(track!, sound.Name, sound.IsKit);
			return null;
		}
		if (_catalog.Folder is not { } folder)
			return "Presets go into a project of music files alone, and this one's music is C#.";
		KeepDraft();
		var manifest = Path.Combine(folder, EntryIds.Manifest);
		var before = Files.Exists(manifest) ? Files.ReadText(manifest) : null;
		if (AddPreset(sound) is { } why)
			return why;
		var kind = sound.IsKit ? EntryKind.Kit : EntryKind.Patch;
		_draft = new DraftSound(sound, Path.Combine(folder, EntryIds.Folder(kind) + sound.Name + EntryIds.Suffix(kind)), manifest, before, song, song is null ? null : track);
		if (song is not null)
			_repoint = (song, track!, sound.Name, sound.IsKit);
		ViewModel.ShowDraft(sound.Name, sound.IsKit);
		ViewModel.BuildText = $"Trying {sound.Name} as the project's own. It opens once the project is read again; keep it, or discard it.";
		return null;
	}

	/// <summary>Keeps the draft (<see cref="DraftPreset"/>) as the project's: nothing more is written, and it is saved with the project.</summary>
	public void KeepDraft()
	{
		if (_draft is not { } draft)
			return;
		_draft = null;
		ViewModel.ShowDraft("", false);
		ViewModel.BuildText = $"{draft.Sound.Name} is the project's own now.";
	}

	/// <summary>
	/// Discards the draft (<see cref="DraftPreset"/>): its entry taken out, the manifest as it was, the track that played
	/// it given the library's sound again, and the library's sound back on the keys.
	/// </summary>
	public void DiscardDraft()
	{
		if (_draft is not { } draft)
			return;
		_draft = null;
		ViewModel.ShowDraft("", false);
		if (_repoint is { } repoint && repoint.Instrument == draft.Sound.Name)
			_repoint = null;
		if (_awaiting is { } awaited && awaited.Name == draft.Sound.Name)
			_awaiting = null;
		// The designer's edits, waiting to be written to the entry, written nowhere
		if (_patchFile is not null && Path.GetFullPath(_patchFile) == Path.GetFullPath(draft.Path))
			_patchSince = -1;
		if (draft.Track is { } track && _songIndex >= 0 && _catalog.Songs[_songIndex].Name == draft.Song && _song?.Tracks.Any(t => t.Name == track) == true)
			SetInstrument(track, draft.Sound.Reference, draft.Sound.IsKit);
		Files.Delete(draft.Path);
		if (draft.ManifestBefore is { } before)
			Files.WriteText(draft.Manifest, before);
		else
			Files.Delete(draft.Manifest);
		TryPreset(draft.Sound);
		ViewModel.BuildText = $"Discarded the draft of {draft.Sound.Name}: the project is as it was.";
	}
}
