using System.Text.Json.Nodes;
using BinaryVibrance.Sirrow;
using BinaryVibrance.Lunelle.Chip;
using BinaryVibrance.Lunelle.Music;
using BinaryVibrance.LunelleStudio;
using BinaryVibrance.LunelleStudio.Projects;

namespace BinaryVibrance.LunelleStudio.Tests;

/// <summary>
/// Editing as data: the roll's edits to a part's notation, and a workbench over a song file, an edit heard at the next
/// bar, written to the file, undone, and the file read again when something else changes it.
/// </summary>
public class RollTests
{
	private static readonly Cue Energy = new("energy");

	[Test]
	public void A_line_edited_a_step_at_a_time_keeps_its_bars()
	{
		var line = NotationText.Line("1 - 3 . | 5 . . .");
		// Placed where a note starts, a note joins it as a chord: to replace it, it goes first
		RollEdits.Delete(line, 2);
		RollEdits.Place(line, 2, 4);
		line.ToString().ShouldBe("1 - 5 . | 5 . . .");
		RollEdits.Resize(line, 2, 4);
		line.ToString().ShouldBe("1 - 5 - | - . . .");
		RollEdits.Move(line, 2, 5, 7);
		line.ToString().ShouldBe("1 - . . | . 1' - -");
		RollEdits.Change(line, 5, n => n with { Accidental = -1, Accent = true });
		line.ToString().ShouldBe("1 - . . | . ^b1' - -");
		RollEdits.NoteAt(line, 7).ShouldBe(5);
		RollEdits.Delete(line, 0);
		line.ToString().ShouldBe(". . . . | . ^b1' - -");
		// A note placed over the middle of another cuts it there, and what it covered of it is gone
		RollEdits.Place(line, 6, 0, 1);
		line.ToString().ShouldBe(". . . . | . ^b1' 1 .");
		line.Count.ShouldBe(8);
	}

	[Test]
	public void A_beat_and_a_strum_step_through_their_hits()
	{
		var hits = new[] { "." };
		foreach (var _ in Enumerable.Range(0, 4))
			hits = [.. hits, RollEdits.NextHit(hits[^1])];
		hits.ShouldBe([".", "x", "X", "o", "."]);
		RollEdits.NextStroke(".").ShouldBe("D");
		RollEdits.NextStroke("_").ShouldBe(".");
	}

	[Test]
	public void Notes_placed_where_others_start_make_a_chord_edited_a_note_at_a_time()
	{
		var line = NotationText.Line("1 - . . | . . . .");
		// Row 2 is the third, row 4 the fifth: they join the note starting at step 0, as long as it is
		RollEdits.Place(line, 0, 2);
		RollEdits.Place(line, 0, 4);
		line.ToString().ShouldBe("1/3/5 - . . | . . . .");
		RollEdits.NoteAt(line, 1, 2).ShouldBe(0);
		RollEdits.NoteAt(line, 1, 3).ShouldBe(-1);

		// A chord lengthens together; one of its notes changes, leaves or goes alone
		RollEdits.Resize(line, 0, 2);
		line.ToString().ShouldBe("1/3/5 - - . | . . . .");
		RollEdits.Change(line, 0, n => n with { Accidental = -1 }, row: 2);
		line.ToString().ShouldBe("1/b3/5 - - . | . . . .");
		RollEdits.Move(line, 0, 4, 4, from: 4);
		line.ToString().ShouldBe("1/b3 - - . | 5 - - .");
		RollEdits.Delete(line, 0, row: 0);
		line.ToString().ShouldBe("b3 - - . | 5 - - .");
		RollEdits.Delete(line, 0, row: 2);
		line.ToString().ShouldBe(". . . . | 5 - - .");

		// Moved whole, a chord keeps its shape
		RollEdits.Place(line, 4, 2);
		RollEdits.Move(line, 4, 0, 1);
		line.ToString().ShouldBe("2/4 - - . | . . . .");
	}

	[Test]
	public void The_roll_stacks_a_chord_and_deletes_one_of_its_notes()
	{
		using var rig = new Rig();
		var model = rig.Workbench.ViewModel;
		model.Tracks[0].Placements[0].SelectCommand.Execute(null);
		var roll = model.Roll;
		// "1 3 5 3": a click two rows above the first note (on its step) stacks a third onto it
		var first = roll.Notes[0];
		roll.Press(first.Step, first.Row - 2, secondary: false, twice: false);
		roll.Release();
		roll.Notes.Where(n => n.Step == 0).Select(n => n.Token).ShouldBe(["1", "3"], ignoreOrder: true);
		roll.IsSelected(0, first.Row - 2).ShouldBeTrue();

		// A right-click on the first note takes it alone out of the chord
		roll.Press(first.Step, first.Row, secondary: true, twice: false);
		roll.Notes.Where(n => n.Step == 0).Select(n => n.Token).ShouldBe(["3"]);
	}

	[Test]
	public void A_part_regridded_keeps_its_timing()
	{
		// Finer: a line's notes held on, its rests still rests; a strum's strokes ringing
		var line = RollEdits.Regrid(["1", "-", "3", "."], Ticks.Quarter, Ticks.Eighth, characters: false)!;
		line.ShouldBe(["1", "-", "-", "-", "3", "-", ".", "."]);
		RollEdits.Regrid(["D", "x"], Ticks.Quarter, Ticks.Eighth, characters: true).ShouldBe(["D", ".", "x", "."]);

		// Coarser: back again, a note that ran short filling its step; one starting between steps can't go
		RollEdits.Regrid(line, Ticks.Eighth, Ticks.Quarter, characters: false).ShouldBe(["1", "-", "3", "."]);
		RollEdits.Regrid(["1", ".", "3", "."], Ticks.Eighth, Ticks.Quarter, characters: false).ShouldBe(["1", "3"]);
		RollEdits.Regrid(["1", "3", ".", "."], Ticks.Eighth, Ticks.Quarter, characters: false).ShouldBeNull();
		RollEdits.Regrid(["D", ".", "D", "U"], Ticks.Eighth, Ticks.Quarter, characters: true).ShouldBeNull();
		// Triplets and eighths don't divide into each other
		RollEdits.Regrid(["1", ".", "."], Ticks.Triplet, Ticks.Eighth, characters: false).ShouldBeNull();
		// Thirty-seconds: a sixteenth's note held over two, and back
		RollEdits.Regrid(["1", "2"], Ticks.Sixteenth, Ticks.ThirtySecond, characters: false).ShouldBe(["1", "-", "2", "-"]);
		RollEdits.Regrid(["1", "-", "2", "-"], Ticks.ThirtySecond, Ticks.Sixteenth, characters: false).ShouldBe(["1", "2"]);
		RollEdits.Regrid(["1", "2", ".", "."], Ticks.ThirtySecond, Ticks.Sixteenth, characters: false).ShouldBeNull();

		RollEdits.Write(line, 4, 2, characters: false).ShouldBe("1 - - - | 3 - . .");
		RollEdits.Write(["x", ".", "x", ".", "X", ".", "o", "."], 8, 2, characters: true).ShouldBe("x. x. X. o.");
	}

	private sealed class Rig : IDisposable
	{
		public readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lunelle-studio-roll-" + Guid.NewGuid().ToString("N")[..8] + ".song.json");
		public readonly OfflineSession Session = new();
		public readonly Workbench Workbench;
		public readonly WorkbenchCatalog Catalog;

		// The song file written from code (Code() where none is given), or as `file` says, and the catalog's song built from
		// the code too
		public Rig(Func<Song>? code = null, string? file = null)
		{
			code ??= Code;
			File.WriteAllText(Path, file ?? SongFile.Write(code(), new SongNames { Patch = p => p.Name }));
			Catalog = new WorkbenchCatalog
			{
				Songs = [("first", code)],
				Patches = [("click", () => MusicRig.Click)],
				Cues = [Energy],
				SongSource = name => name == "first"
					? new SongSource(Path, new SongBindings { Patch = n => n == MusicRig.Click.Name ? MusicRig.Click : null, Cue = n => n == "energy" ? Energy : null })
					: null,
			};
			Workbench = new Workbench(Session.Engine, Session.Engine.Master, Catalog);
		}

		// The song as code: what the file was written from, and what plays where the song has no file
		private static Song Code()
		{
			var song = new Song("first");
			var lead = song.Track("lead", MusicRig.Click);
			var verse = song.Section("verse", 1);
			verse.Play(lead, Line.Quarters("1 3 5 3")).Named("melody");
			verse.Play(lead, Line.Quarters("1 . . .")).When(Energy.Above(0.5f));
			return song;
		}

		public void Step(double seconds)
		{
			for (var done = 0.0; done < seconds; done += 256.0 / MusicRig.Rate)
			{
				Workbench.Update(256.0 / MusicRig.Rate);
				Session.Render(256);
			}
		}

		public void Dispose()
		{
			Workbench.Dispose();
			Session.Dispose();
			File.Delete(Path);
		}
	}

	[Test]
	public void An_edit_in_the_roll_is_heard_written_to_the_file_and_undone()
	{
		using var rig = new Rig();
		var model = rig.Workbench.ViewModel;
		rig.Workbench.Play();
		model.Tracks[0].Placements[0].SelectCommand.Execute(null);
		var roll = model.Roll;
		roll.Kind.ShouldBe(RollKind.Line);
		roll.Title.ShouldBe("melody · verse");
		roll.Notes.Select(n => n.Token).ShouldBe(["1", "3", "5", "3"]);

		// The second step's note, the third, moved up to the sixth: drag it from where it is
		var third = roll.Notes[1];
		roll.Press(third.Step, third.Row, secondary: false, twice: false);
		roll.DragTo(third.Step, third.Row - 3);
		roll.Release();
		roll.Notes.Select(n => n.Token).ShouldBe(["1", "6", "5", "3"]);
		rig.Workbench.Editor!.IsDirty.ShouldBeTrue();
		roll.Status.ShouldStartWith("Edited");
		roll.CanUndo.ShouldBeTrue();
		rig.Workbench.Player.Song!.Sections[0].Placements[0].Part.ShouldBeOfType<Line>().Text.ShouldBe("1 6 5 3");

		rig.Step(SongEditor.SaveAfterSeconds + 0.1);
		File.ReadAllText(rig.Path).ShouldContain("\"notes\": \"1 6 5 3\"");
		model.BuildText.ShouldStartWith("saved");

		// The drag was one edit, undone in one
		rig.Workbench.UndoEdit();
		roll.Notes.Select(n => n.Token).ShouldBe(["1", "3", "5", "3"]);
		roll.CanRedo.ShouldBeTrue();
		rig.Step(SongEditor.SaveAfterSeconds + 0.1);
		File.ReadAllText(rig.Path).ShouldContain("\"notes\": \"1 3 5 3\"");
		rig.Workbench.RedoEdit();
		roll.Notes.Select(n => n.Token).ShouldBe(["1", "6", "5", "3"]);
		rig.Workbench.RevertPart();
		roll.Notes.Select(n => n.Token).ShouldBe(["1", "3", "5", "3"]);
	}

	[Test]
	public void A_file_changed_by_something_else_is_read_again_and_its_undo_cleared()
	{
		using var rig = new Rig();
		var model = rig.Workbench.ViewModel;
		rig.Workbench.Play();
		model.Tracks[0].Placements[0].SelectCommand.Execute(null);
		model.Roll.Press(0, model.Roll.Notes[0].Row, secondary: true, twice: false);
		model.Roll.Notes.Count.ShouldBe(3);
		rig.Step(SongEditor.SaveAfterSeconds + 0.1);

		File.WriteAllText(rig.Path, File.ReadAllText(rig.Path).Replace(". 3 5 3", "8 8 8 8", StringComparison.Ordinal));
		rig.Workbench.UseCatalog(rig.Catalog);
		model.Roll.Notes.Select(n => n.Token).ShouldBe(["8", "8", "8", "8"]);
		model.Roll.CanUndo.ShouldBeFalse();
		model.BuildText.ShouldContain("changed on disk");
	}

	[Test]
	public void A_track_is_inspected_renamed_and_its_patch_edited_as_the_song_plays()
	{
		using var rig = new Rig();
		var model = rig.Workbench.ViewModel;
		rig.Workbench.Play();
		model.Tracks[0].Inspect();
		model.Inspected.ShouldBe(model.Tracks[0]);
		model.Tracks[0].IsInspected.ShouldBeTrue();

		// Renamed, the inspector follows it to its new name
		model.Tracks[0].Rename("hook").ShouldBeNull();
		model.Inspected.ShouldBeOfType<TrackViewModel>().Name.ShouldBe("hook");
		model.Tracks[0].IsInspected.ShouldBeTrue();

		// Its patch opened in the designer: an edit is heard in the song once the edits pause
		var before = rig.Workbench.Player.Song!.Tracks[0].Patch!.Operators.Length;
		model.Tracks[0].OpenInstrument();
		model.IsPatch.ShouldBeTrue();
		model.Designer.AddButtons[0].Command!.Execute(null);
		rig.Step(0.3);
		rig.Workbench.Player.Song!.Tracks[0].Patch!.Operators.Length.ShouldBe(before + 1);
	}

	[Test]
	public void The_roll_lights_each_chords_notes_and_a_line_can_follow_the_chords()
	{
		using var rig = new Rig();
		var model = rig.Workbench.ViewModel;
		rig.Workbench.Play();
		model.Sections[0].SetChords("I IV").ShouldBeNull();
		model.Tracks[0].Placements[0].SelectCommand.Execute(null);
		var roll = model.Roll;
		// The middle octave's rows lit at a step, or only the root's
		string[] Lit(int step, bool root) => [.. roll.ChordTones
			.Where(t => t.From <= step && step < t.To && (!root || t.Root))
			.Select(t => roll.Rows[t.Row]).Where(r => r.Length == 1).Order()];

		// "1 3 5 3" in C major: C under I, then F's chord under IV
		Lit(0, root: false).ShouldBe(["1", "3", "5"]);
		Lit(0, root: true).ShouldBe(["1"]);
		Lit(2, root: false).ShouldBe(["1", "4", "6"]);
		Lit(2, root: true).ShouldBe(["4"]);

		// Following the chords, 1 is each chord's root: under IV, 1 3 5 are its notes
		model.Tracks[0].Placements[0].IsOverChords.ShouldBeFalse();
		model.Tracks[0].Placements[0].SetOverChords(true);
		rig.Workbench.Player.Song!.Sections[0].Placements[0].Part.ShouldBeOfType<Line>().IsOverChords.ShouldBeTrue();
		model.Tracks[0].Placements[0].IsOverChords.ShouldBeTrue();
		Lit(2, root: false).ShouldBe(["1", "3", "5"]);
		Lit(2, root: true).ShouldBe(["1"]);
		rig.Step(SongEditor.SaveAfterSeconds + 0.1);
		File.ReadAllText(rig.Path).ShouldContain("\"overChords\": true");
	}

	[Test]
	public void A_part_is_added_as_a_melody_a_bass_line_over_the_chords_or_a_strum()
	{
		using var rig = new Rig();
		var model = rig.Workbench.ViewModel;
		rig.Workbench.Play();
		Part Added() => rig.Workbench.Player.Song!.Sections[0].Placements[^1].Part;

		model.Tracks[0].AddPart(0, NewPartKind.Bass);
		Added().ShouldBeOfType<Line>().ShouldSatisfyAllConditions(l => l.IsOverChords.ShouldBeTrue(), l => l.OctaveShift.ShouldBe(-1));
		model.Roll.Kind.ShouldBe(RollKind.Line);

		model.Tracks[0].AddPart(0, NewPartKind.Strum);
		Added().ShouldBeOfType<Strum>();
		model.Roll.Kind.ShouldBe(RollKind.Strum);

		model.Tracks[0].AddPart(0, NewPartKind.Melody);
		Added().ShouldBeOfType<Line>().IsOverChords.ShouldBeFalse();
	}

	[Test]
	public void A_part_and_a_track_go_in_where_the_line_was_shown()
	{
		using var rig = new Rig();
		var model = rig.Workbench.ViewModel;

		// Between the lead's two parts in the verse
		model.Tracks[0].AddPart(0, NewPartKind.Bass, 1);
		rig.Step(0.5);
		var parts = JsonNode.Parse(File.ReadAllText(rig.Path))!["sections"]![0]!["parts"]!.AsArray();
		parts.Count.ShouldBe(3);
		parts[0]!["notes"]!.GetValue<string>().ShouldBe("1 3 5 3");
		parts[1]!["overChords"]!.GetValue<bool>().ShouldBeTrue();
		parts[2]!["notes"]!.GetValue<string>().ShouldBe("1 . . .");

		// Above the lead, then below it
		model.Tracks[0].AddTrackBeside("click", isKit: false, below: false).ShouldBeNull();
		model.Tracks.Select(t => t.Name).ShouldBe(["click", "lead"]);
		model.Tracks[1].AddTrackBeside("click", isKit: false, below: true).ShouldBeNull();
		model.Tracks.Select(t => t.Name).ShouldBe(["click", "lead", "click 2"]);
		model.HasTracks.ShouldBeTrue();
	}

	[Test]
	public void A_patch_says_which_songs_use_it_and_a_track_gets_a_copy_of_its_own()
	{
		using var rig = new Rig();
		var model = rig.Workbench.ViewModel;
		var folder = Path.Combine(Path.GetTempPath(), "sirrow-patches-" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(folder);
		try
		{
			var click = Path.Combine(folder, "click.patch.json");
			File.WriteAllText(click, """{ "format": "lunelle-patch/2", "operators": [ { "name": "sine1", "kind": "sine", "envelope": "decay 0.01", "level": 0.5 } ], "out": [ { "op": "sine1" } ] }""");
			var other = Path.Combine(folder, "other.song.json");
			File.WriteAllText(other, """{ "format": "lunelle-song/3", "tempo": 100, "scale": "C major", "tracks": [ { "name": "bell", "patch": "click" } ], "sections": [ { "name": "a", "bars": 1, "parts": [] } ] }""");
			var copy = Path.Combine(folder, "click-first.patch.json");
			var bindings = new SongBindings { Patch = n => n.StartsWith("click", StringComparison.Ordinal) ? MusicRig.Click : null, Cue = n => n == "energy" ? Energy : null };
			var catalog = rig.Catalog with
			{
				Songs = [.. rig.Catalog.Songs, ("other", () => new Song("other"))],
				PatchFile = n => n == "click" ? click : n == "click-first" ? copy : null,
				SongSource = n => n == "other" ? new SongSource(other, bindings) : n == "first" ? new SongSource(rig.Path, bindings) : null,
			};
			rig.Workbench.UseCatalog(catalog);

			rig.Workbench.SongsUsing("click").ShouldBe(["first", "other"]);
			model.Tracks[0].PatchUsedElsewhere.ShouldBe(["other"]);
			rig.Workbench.SelectPatch(0);
			model.Designer.UsedBy.ShouldContain("first and other");

			model.Tracks[0].CopyPatchForSong().ShouldBeNull();
			File.Exists(copy).ShouldBeTrue();
			// A patch's id is its file's path, so the copy names nothing inside
			JsonNode.Parse(File.ReadAllText(copy))!["name"].ShouldBeNull();
			JsonNode.Parse(File.ReadAllText(copy))!["operators"].ShouldNotBeNull();

			// Once the project has built with the copy, the track plays it and the other song keeps the original
			rig.Workbench.UseCatalog(catalog with { Patches = [.. catalog.Patches, ("click-first", () => MusicRig.Click)] });
			rig.Step(0.5);
			JsonNode.Parse(File.ReadAllText(rig.Path))!["tracks"]![0]!["patch"]!.GetValue<string>().ShouldBe("click-first");
			JsonNode.Parse(File.ReadAllText(other))!["tracks"]![0]!["patch"]!.GetValue<string>().ShouldBe("click");
			model.SelectedPatch.ShouldBe(1);
			rig.Workbench.SongsUsing("click").ShouldBe(["other"]);
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[Test]
	public void A_new_song_opens_once_the_project_has_built_with_it()
	{
		using var rig = new Rig();
		var model = rig.Workbench.ViewModel;
		var stem = "fresh-" + Guid.NewGuid().ToString("N")[..6];
		var made = Path.Combine(Path.GetDirectoryName(rig.Path)!, stem + ".song.json");
		try
		{
			rig.Workbench.NewSong(stem).ShouldBeNull();
			File.Exists(made).ShouldBeTrue();
			model.BuildText.ShouldContain(stem);
			model.SongName.ShouldBe("first");

			rig.Workbench.UseCatalog(rig.Catalog with
			{
				Songs = [.. rig.Catalog.Songs, (stem, () =>
				{
					var song = new Song(stem);
					song.Section("a", 4);
					return song;
				})],
			});
			model.SelectedSong.ShouldBe(1);
			model.SongName.ShouldBe(stem);
			model.IsArrange.ShouldBeTrue();
		}
		finally
		{
			File.Delete(made);
		}
	}

	[Test]
	public void A_part_changes_grid_and_is_deleted()
	{
		using var rig = new Rig();
		var model = rig.Workbench.ViewModel;
		rig.Workbench.Play();
		var melody = model.Tracks[0].Placements[0];
		melody.GridChoice!.Value.Grid.ShouldBe("quarters");

		melody.SetGrid("eighths").ShouldBeNull();
		var line = rig.Workbench.Player.Song!.Sections[0].Placements[0].Part.ShouldBeOfType<Line>();
		line.Step.ShouldBe(Ticks.Eighth);
		line.Text.ShouldBe("1 - 3 - 5 - 3 -");

		// And back to quarters, as it was
		model.Tracks[0].Placements[0].SetGrid("quarters").ShouldBeNull();
		rig.Workbench.Player.Song!.Sections[0].Placements[0].Part.ShouldBeOfType<Line>().Text.ShouldBe("1 3 5 3");

		var count = rig.Workbench.Player.Song!.Sections[0].Placements.Count;
		model.Tracks[0].Placements[0].Select();
		model.Tracks[0].Placements[0].Delete();
		rig.Workbench.Player.Song!.Sections[0].Placements.Count.ShouldBe(count - 1);
		model.Inspected.ShouldBeNull();
		model.Roll.Kind.ShouldBe(RollKind.None);
	}

	[Test]
	public void The_songs_tempo_and_scale_are_set_from_the_inspector()
	{
		using var rig = new Rig();
		var model = rig.Workbench.ViewModel;
		rig.Workbench.Play();
		model.InspectSongCommand.Execute(null);
		model.Inspected.ShouldBeOfType<SongViewModel>().IsInspected.ShouldBeTrue();

		model.Song!.SetTempo(90);
		rig.Workbench.Player.Song!.Tempo.ShouldBe(90f);
		model.Song!.SetScale("D", "dorian");
		rig.Workbench.Player.Song!.Scale.Name.ShouldBe("dorian");
		rig.Workbench.Player.Song!.Scale.Root.ShouldBe(Note.D);
		// Still shown, as the song built again
		model.Inspected.ShouldBeOfType<SongViewModel>().ShouldSatisfyAllConditions(
			s => s.Tempo.ShouldBe(90),
			s => s.Root.ShouldBe("D"),
			s => s.ScaleName.ShouldBe("dorian"));
		Should.Throw<ArgumentException>(() => model.Song!.SetScale("H", "major"));
	}

	[Test]
	public void The_songs_settings_open_in_the_inspector_from_the_transport()
	{
		using var rig = new Rig();
		var host = new BinaryVibrance.Vysara.UIHost();
		var page = new WorkbenchView(rig.Workbench.ViewModel);
		host.CreateRoot(BinaryVibrance.Vysara.UILayer.Default).Root.Content = page;
		var surface = new System.Numerics.Vector2(1400f, 900f);
		host.Tick(0.016, 0f, surface);

		var songButtons = Find<BinaryVibrance.Vysara.Controls.Button>(page).Where(b => BinaryVibrance.Vysara.Controls.ToolTipService.GetToolTip(b) is "Song settings: tempo, key and scale").ToList();
		songButtons.Count.ShouldBe(2);
		songButtons[0].PerformClick();
		host.Tick(0.016, 0f, surface);

		rig.Workbench.ViewModel.Inspected.ShouldBeOfType<SongViewModel>();
		Find<BinaryVibrance.Vysara.Controls.TextBlock>(page).Select(t => t.Text).ShouldContain("Tempo");
	}

	// Every element of a kind in a tree
	private static List<T> Find<T>(BinaryVibrance.Vysara.UIElement top) where T : BinaryVibrance.Vysara.UIElement
	{
		var found = new List<T>();
		void Walk(BinaryVibrance.Vysara.UIElement element)
		{
			if (element is T t)
				found.Add(t);
			for (var i = 0; i < BinaryVibrance.Vysara.Media.VisualTreeHelper.GetChildrenCount(element); i++)
				Walk(BinaryVibrance.Vysara.Media.VisualTreeHelper.GetChild(element, i));
		}
		Walk(top);
		return found;
	}

	[Test]
	public void An_instrument_dropped_on_the_board_adds_a_track_named_for_it()
	{
		using var rig = new Rig();
		var model = rig.Workbench.ViewModel;
		rig.Workbench.AddTrackPlaying("click", isKit: false).ShouldBeNull();
		rig.Workbench.AddTrackPlaying("click", isKit: false).ShouldBeNull();
		model.Tracks.Select(t => t.Name).ShouldBe(["lead", "click", "click 2"]);
		model.Inspected.ShouldBeOfType<TrackViewModel>().Name.ShouldBe("click 2");
	}

	[Test]
	public void An_operator_is_moved_to_another_place_unless_it_would_pass_what_it_reads()
	{
		using var session = new OfflineSession();
		using var workbench = new Workbench(session.Engine, session.Engine.Master, new WorkbenchCatalog { Patches = [("click", () => MusicRig.Click)] });
		workbench.ChoosePatch(0);
		var designer = workbench.ViewModel.Designer;
		designer.AddButtons[0].Command!.Execute(null);
		designer.AddButtons[0].Command!.Execute(null);
		var names = designer.Names.ToList();
		names.Count.ShouldBe(3);

		designer.MoveTo(2, 0).ShouldBe(0);
		designer.Names.ShouldBe([names[2], names[0], names[1]]);
		designer.MoveTo(0, 2).ShouldBe(2);
		designer.Names.ShouldBe(names);

		// One that modulates another can't be moved past it
		designer.Spec.Operators[2] = designer.Spec.Operators[2] with { Modulators = [new Modulation(1, 1f)] };
		designer.MoveTo(1, 2).ShouldBe(1);
	}

	[Test]
	public void A_part_that_is_code_shows_why_it_is_not_edited_here()
	{
		using var rig = new Rig();
		var model = rig.Workbench.ViewModel;
		var text = File.ReadAllText(rig.Path);
		File.WriteAllText(rig.Path, text.Replace("\"line\": \"quarters\", \"notes\": \"1 . . .\"", "\"part\": { \"code\": \"Hit\" }", StringComparison.Ordinal));
		var withCode = rig.Catalog with
		{
			SongSource = name => new SongSource(rig.Path, new SongBindings
			{
				Patch = n => n == MusicRig.Click.Name ? MusicRig.Click : null,
				Cue = n => n == "energy" ? Energy : null,
				Part = n => n == "Hit" ? Line.Quarters("5 . . .") : null,
			}),
		};
		rig.Workbench.UseCatalog(withCode);
		model.Tracks[0].Placements[1].SelectCommand.Execute(null);
		model.Roll.Kind.ShouldBe(RollKind.None);
		model.Roll.Status.ShouldContain("C#");
	}

	[Test]
	public void The_patch_designer_writes_its_edits_to_the_patch_file_keeping_its_names()
	{
		var path = Path.Combine(Path.GetTempPath(), "sirrow-patch-" + Guid.NewGuid().ToString("N")[..8] + ".patch.json");
		var spec = PatchSpec.From(MusicRig.Click);
		spec.About = "A click, for the test";
		File.WriteAllText(path, PatchFile.Write(spec, ["blip"]));
		try
		{
			using var session = new OfflineSession();
			using var workbench = new Workbench(session.Engine, session.Engine.Master, new WorkbenchCatalog
			{
				Patches = [("click", () => MusicRig.Click)],
				PatchFile = name => name == "click" ? path : null,
			});
			workbench.ChoosePatch(0);
			workbench.PatchFilePath.ShouldBe(path);
			workbench.ViewModel.Designer.Names.ShouldBe(["blip"]);

			workbench.ViewModel.Designer.AddButtons[0].Command!.Execute(null);
			for (var seconds = 0.0; seconds < SongEditor.SaveAfterSeconds + 0.1; seconds += 256.0 / MusicRig.Rate)
			{
				workbench.Update(256.0 / MusicRig.Rate);
				session.Render(256);
			}
			var saved = PatchFile.Read(File.ReadAllText(path), out var names);
			saved.Operators.Count.ShouldBe(2);
			names[0].ShouldBe("blip");
			saved.About.ShouldBe("A click, for the test");
		}
		finally
		{
			File.Delete(path);
		}
	}

	[Test]
	public void A_member_is_added_to_a_types_own_half_in_its_indentation_and_taken_out_with_its_comment()
	{
		var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "lunelle-studio-code-" + Guid.NewGuid().ToString("N")[..8])).FullName;
		try
		{
			var own = Path.Combine(folder, "Tune.cs");
			File.WriteAllText(own, "namespace Tunes.Songs;\n\nstatic partial class Tune\n{\n    private static int Kept() => 1;\n}\n");
			File.WriteAllText(Path.Combine(folder, "Tune.g.cs"), "namespace Tunes.Songs;\n\nstatic partial class Tune\n{\n}\n");
			var code = new MusicCode(() => [own, Path.Combine(folder, "Tune.g.cs")]) { Types = ["Tunes.Songs.Tune"] };

			var (file, line) = code.AddMember("Tunes.Songs.Tune", folder, "// A riff\nprivate static partial Part Riff() =>\n\tLine.Eighths(\"1 3\");");
			file.ShouldBe(own);
			File.ReadAllText(own).ShouldBe("namespace Tunes.Songs;\n\nstatic partial class Tune\n{\n    private static int Kept() => 1;\n\n    // A riff\n    private static partial Part Riff() =>\n        Line.Eighths(\"1 3\");\n}\n");
			line.ShouldBe(7);
			code.Members("Tunes.Songs.Tune").ShouldBe(["Kept", "Riff"]);
			code.Find("Tunes.Songs.Tune", "Riff")!.Value.Line.ShouldBe(8);
			code.Files.ShouldBe([own]);
			code.Pieces(own).Select(p => p.Name).ShouldBe(["class Tune", "Kept", "Riff"]);

			code.RemoveMember("Tunes.Songs.Tune", "Riff").ShouldBe("// A riff\nprivate static partial Part Riff() =>\n    Line.Eighths(\"1 3\");");
			File.ReadAllText(own).ShouldBe("namespace Tunes.Songs;\n\nstatic partial class Tune\n{\n    private static int Kept() => 1;\n}\n");

			// A type with no half of its own gets one, beside the music
			var (made, _) = code.AddMember("Tunes.Songs.Other", folder, "static partial void OnBuilt(Song song) { }");
			made.ShouldBe(Path.Combine(folder, "Other.cs"));
			File.ReadAllText(made).ShouldContain("namespace Tunes.Songs;");
			File.ReadAllText(made).ShouldContain("static partial class Other\n{\n    static partial void OnBuilt(Song song) { }\n}");
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[Test]
	public void A_part_ejected_to_code_and_brought_back_leaves_the_song_file_and_its_code_as_they_were()
	{
		using var rig = new Rig();
		var folder = Path.GetDirectoryName(rig.Path)!;
		var own = Path.Combine(folder, "First" + Guid.NewGuid().ToString("N")[..6] + ".cs");
		var type = "Tunes." + Path.GetFileNameWithoutExtension(own);
		File.WriteAllText(own, $"namespace Tunes;\n\nstatic partial class {Path.GetFileNameWithoutExtension(own)}\n{{\n}}\n");
		try
		{
			var catalog = rig.Catalog with
			{
				SongSource = name => new SongSource(rig.Path, new SongBindings
				{
					Patch = n => n == MusicRig.Click.Name ? MusicRig.Click : null,
					Cue = n => n == "energy" ? Energy : null,
				}, type),
			};
			rig.Workbench.UseCatalog(catalog);
			rig.Workbench.Code = new MusicCode(() => [own]) { Types = [type] };
			var model = rig.Workbench.ViewModel;
			model.Tracks[0].Placements[0].SelectCommand.Execute(null);
			model.Roll.CanEject.ShouldBeTrue();
			var before = File.ReadAllText(rig.Path);

			model.Roll.EjectNotationCommand.Execute(null);
			File.ReadAllText(rig.Path).ShouldContain("\"part\": { \"code\": \"Melody\" }");
			File.ReadAllText(own).ShouldContain("private static partial Part Melody() =>");
			File.ReadAllText(own).ShouldContain("Line.Quarters(\"1 3 5 3\");");
			model.Roll.Kind.ShouldBe(RollKind.None);
			model.Roll.CanBringBack.ShouldBeTrue();
			model.Roll.CodeWhere.ShouldContain("Melody, in");

			// The project hasn't compiled the member, so what plays is still the data's: brought back, it is the data again
			model.Roll.BringBackCommand.Execute(null);
			File.ReadAllText(rig.Path).ShouldBe(before);
			File.ReadAllText(own).ShouldNotContain("Melody");
			model.Roll.Kind.ShouldBe(RollKind.Line);
		}
		finally
		{
			File.Delete(own);
		}
	}

	[Test]
	public void A_track_renamed_takes_its_parts_and_sweeps_with_it()
	{
		using var rig = new Rig(() =>
		{
			var song = new Song("first");
			var lead = song.Track("lead", MusicRig.Click);
			var verse = song.Section("verse", 1);
			verse.Play(lead, Line.Quarters("1 3 5 3")).Named("melody");
			verse.Sweep(lead, new Macro(0), 0f, 1f);
			return song;
		});
		var model = rig.Workbench.ViewModel;

		model.Tracks[0].Rename("bass").ShouldBeNull();
		rig.Step(SongEditor.SaveAfterSeconds + 0.1);

		var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(rig.Path))!;
		var section = json["sections"]![0]!;
		section["parts"]![0]!["track"]!.GetValue<string>().ShouldBe("bass");
		section["sweeps"]![0]!["track"]!.GetValue<string>().ShouldBe("bass");
		// The file still reads: a sweep left naming the old track would be refused
		var song = SongFile.Load(File.ReadAllText(rig.Path), new SongBindings { Patch = n => n == MusicRig.Click.Name ? MusicRig.Click : null });
		song.Sections[0].Sweeps.Single().Track.Name.ShouldBe("bass");
	}

	// A song of one track over a section of four bars: a two-bar part that repeats, and a beat of one bar
	private static Song FourBars()
	{
		var song = new Song("first");
		var lead = song.Track("lead", MusicRig.Click);
		var verse = song.Section("verse", 4);
		verse.Play(lead, Line.Quarters("1 3 5 3 | 5 4 3 2")).Named("melody");
		verse.Play(lead, Line.Quarters("1 . . .")).When(Energy.Above(0.5f));
		return song;
	}

	private static JsonArray PartsInFile(Rig rig)
	{
		rig.Step(SongEditor.SaveAfterSeconds + 0.1);
		return JsonNode.Parse(File.ReadAllText(rig.Path))!["sections"]![0]!["parts"]!.AsArray();
	}

	[Test]
	public void A_fill_is_the_parts_last_bar_copied_and_a_click_on_its_bar_opens_it_in_the_roll()
	{
		using var rig = new Rig(FourBars);
		var model = rig.Workbench.ViewModel;
		var melody = model.Tracks[0].Placements[0];
		melody.HasFill.ShouldBeFalse();
		melody.Bars.ShouldBe(4);

		melody.AddFill().ShouldBeNull();
		PartsInFile(rig)[0]!["endWith"]!["notes"]!.GetValue<string>().ShouldBe("5 4 3 2");
		var roll = model.Roll;
		roll.Title.ShouldBe("melody · fill · verse");
		roll.Notes.Select(n => n.Token).ShouldBe(["5", "4", "3", "2"]);
		model.Tracks[0].Placements[0].AddFill().ShouldNotBeNull();

		// The roll edits the fill: its notes change, the part's stay as they were
		var first = roll.Notes[0];
		roll.Press(first.Step, first.Row, secondary: true, twice: false);
		var parts = PartsInFile(rig);
		parts[0]!["endWith"]!["notes"]!.GetValue<string>().ShouldBe(". 4 3 2");
		parts[0]!["notes"]!.GetValue<string>().ShouldBe("1 3 5 3 | 5 4 3 2");

		// A click on another bar opens the part there: bar 3 of the section is the part's first bar again, on its second pass
		model.Tracks[0].Placements[0].SelectBar(2);
		roll.Title.ShouldBe("melody · verse");
		roll.FocusStep.ShouldBe(0);
		model.Tracks[0].Placements[0].SelectBar(1);
		roll.FocusStep.ShouldBe(4);
		model.Tracks[0].Placements[0].ChosenBar.ShouldBe(1);
		model.Tracks[0].Placements[0].SelectBar(3);
		roll.Title.ShouldBe("melody · fill · verse");

		model.Tracks[0].Placements[0].RemoveFill();
		PartsInFile(rig)[0]!["endWith"].ShouldBeNull();
	}

	[Test]
	public void A_part_is_duplicated_renamed_and_added_beside_another_from_its_menu()
	{
		using var rig = new Rig(FourBars);
		var model = rig.Workbench.ViewModel;

		model.Tracks[0].Placements[0].Duplicate();
		var parts = PartsInFile(rig);
		parts.Count.ShouldBe(3);
		parts[1]!["name"]!.GetValue<string>().ShouldBe("melody copy");
		model.Roll.Title.ShouldBe("melody copy · verse");

		model.Tracks[0].Placements[1].Rename("counter").ShouldBeNull();
		PartsInFile(rig)[1]!["name"]!.GetValue<string>().ShouldBe("counter");
		model.Tracks[0].Placements[1].Rename("").ShouldBeNull();
		PartsInFile(rig)[1]!["name"].ShouldBeNull();

		// Above the first part, then below the last
		model.Tracks[0].Placements[0].AddBeside(NewPartKind.Bass, below: false);
		model.Tracks[0].Placements[^1].AddBeside(NewPartKind.Strum, below: true);
		parts = PartsInFile(rig);
		parts.Count.ShouldBe(5);
		parts[0]!["overChords"]!.GetValue<bool>().ShouldBeTrue();
		parts[1]!["name"]!.GetValue<string>().ShouldBe("melody");
		parts[4]!["strum"].ShouldNotBeNull();
	}

	[Test]
	public void A_parts_condition_is_taken_apart_for_its_chip_and_a_part_held_on_shows_it_after_a_rebuild()
	{
		using var rig = new Rig(FourBars);
		var model = rig.Workbench.ViewModel;
		rig.Workbench.Play();
		var waits = model.Tracks[0].Placements[1];
		waits.Shape.ShouldNotBeNull().Level(Energy).ShouldNotBeNull().Rule.ShouldBe(LevelRule.Above);
		model.Tracks[0].Placements[0].Shape.ShouldNotBeNull().IsAlways.ShouldBeTrue();

		waits.State = PlacementState.On;
		waits.SetWhen("energy > 0.7").ShouldBeNull();
		var rebuilt = model.Tracks[0].Placements[1];
		rebuilt.ShouldNotBeSameAs(waits);
		rebuilt.State.ShouldBe(PlacementState.On);
		rebuilt.Shape!.Level(Energy)!.From.ShouldBe(0.7f);

		// Held off from the clip the board showed before the rebuild: the one it shows now follows
		waits.State = PlacementState.Off;
		rebuilt.State.ShouldBe(PlacementState.Off);
	}

	// A part of the song's own patterns: a, then "two" (a and b), then an ending a variation picks, e1 or e2
	private const string Pieces = """
		{
		  "format": "lunelle-song/3",
		  "tempo": 120,
		  "tracks": [{ "name": "lead", "patch": "click" }],
		  "variations": [{ "name": "end", "options": 2, "pick": "cycle" }],
		  "patterns": {
		    "a": { "line": "quarters", "notes": "1 3 5 3" },
		    "b": { "line": "quarters", "notes": "5 5 5 5" },
		    "e1": { "line": "quarters", "notes": "1 . . ." },
		    "e2": { "line": "quarters", "notes": "3 . . ." },
		    "two": { "play": ["a", "b"] }
		  },
		  "sections": [
		    { "name": "verse", "bars": 4, "parts": [{ "track": "lead", "name": "melody", "play": ["a", "two", { "variation": "end", "options": ["e1", "e2"] }] }],
		      "exits": [{ "then": "verse" }] }
		  ]
		}
		""";

	[Test]
	public void A_part_of_pieces_is_a_clip_an_option_and_the_roll_edits_the_piece_at_the_bar_chosen()
	{
		using var rig = new Rig(file: Pieces);
		var model = rig.Workbench.ViewModel;
		var clips = model.Tracks[0].Placements;
		clips.Count.ShouldBe(2);
		clips.Select(c => c.When).ShouldBe(["end is 1", "end is 2"]);
		// Its pieces' edges: a (1 bar), two (2), the ending (1)
		clips[0].PieceEdges.ShouldBe([Ticks.PerBeat * 4, Ticks.PerBeat * 12]);

		// Bar 3 is b, inside "two", the song's own pattern
		rig.Workbench.SelectPlacement(clips[0], 2);
		var roll = model.Roll;
		roll.Title.ShouldBe("melody · verse · bar 3 · pattern b");
		roll.Notes.Select(n => n.Token).ShouldBe(["5", "5", "5", "5"]);

		// Bar 4 of the second option's clip is e2, a used once (a is in two places)
		rig.Workbench.SelectPlacement(clips[1], 3);
		roll.Title.ShouldBe("melody · verse · bar 4 · end is 2 · pattern e2");
		roll.Notes.Select(n => n.Token).ShouldBe(["3"]);
		rig.Workbench.SelectPlacement(model.Tracks[0].Placements[0], 0);
		roll.Title.ShouldBe("melody · verse · bar 1 · pattern a, 2 uses");

		// An edit changes the pattern, where it is: the part's list is as it was
		var first = roll.Notes[0];
		roll.Press(first.Step, first.Row, secondary: false, twice: false);
		roll.DragTo(first.Step, first.Row - 2);
		roll.Release();
		var file = (JsonObject)JsonNode.Parse(rig.Workbench.Editor!.Text)!;
		file["patterns"]!["a"]!["notes"]!.GetValue<string>().ShouldNotBe("1 3 5 3");
		file["sections"]![0]!["parts"]![0]!["play"]![0]!.GetValue<string>().ShouldBe("a");
	}

	// A verse whose melody leads in from the intro with a pickup; the intro's part has none
	private const string LeadIns = """
		{
		  "format": "lunelle-song/3",
		  "tempo": 120,
		  "tracks": [{ "name": "lead", "patch": "click" }],
		  "sections": [
		    { "name": "intro", "bars": 2, "parts": [{ "track": "lead", "name": "pad", "line": "quarters", "notes": "1 . . . | 1 . . ." }] },
		    { "name": "verse", "bars": 2, "parts": [{ "track": "lead", "name": "melody", "line": "quarters", "notes": "1 3 5 3 | 5 . . .",
		        "leadIn": { "line": "quarters", "notes": ". . 5 6" } }],
		      "exits": [{ "then": "intro" }] }
		  ]
		}
		""";

	[Test]
	public void A_lead_in_is_drawn_over_the_end_of_the_section_before_and_the_roll_edits_adds_and_removes_it()
	{
		using var rig = new Rig(file: LeadIns);
		var model = rig.Workbench.ViewModel;
		var cells = model.Tracks[0].Cells;
		var melody = cells[1].Placements[0];
		melody.HasLeadIn.ShouldBeTrue();
		cells[0].LeadIns.ShouldBe([melody]);
		cells[1].LeadIns.ShouldBeEmpty();
		melody.LeadInNotes.Select(n => n.Tick).ShouldBe([2 * Ticks.Quarter, 3 * Ticks.Quarter]);

		// Chosen, the roll shows it; an edit goes to the part's lead-in
		melody.SelectLeadIn();
		var roll = model.Roll;
		roll.Title.ShouldBe("melody · lead-in into verse");
		roll.Notes.Select(n => n.Token).ShouldBe(["5", "6"]);
		model.Tracks[0].Cells[1].Placements[0].IsLeadInChosen.ShouldBeTrue();
		var first = roll.Notes[0];
		roll.Press(first.Step, first.Row, secondary: false, twice: false);
		roll.DragTo(first.Step, first.Row - 2);
		roll.Release();
		var part = (JsonObject)JsonNode.Parse(rig.Workbench.Editor!.Text)!["sections"]![1]!["parts"]![0]!;
		part["leadIn"]!["notes"]!.GetValue<string>().ShouldNotBe(". . 5 6");
		part["notes"]!.GetValue<string>().ShouldBe("1 3 5 3 | 5 . . .");

		// Removed, the roll goes back to the part; added to the intro's part, a bar of rests drawn after the verse
		model.Tracks[0].Cells[1].Placements[0].RemoveLeadIn();
		JsonNode.Parse(rig.Workbench.Editor!.Text)!["sections"]![1]!["parts"]![0]!["leadIn"].ShouldBeNull();
		model.Tracks[0].Cells[0].LeadIns.ShouldBeEmpty();
		model.Tracks[0].Cells[0].Placements[0].AddLeadIn().ShouldBeNull();
		JsonNode.Parse(rig.Workbench.Editor!.Text)!["sections"]![0]!["parts"]![0]!["leadIn"]!["notes"]!.GetValue<string>().ShouldBe(". . . .");
		model.Tracks[0].Cells[1].LeadIns.Select(c => c.Title).ShouldBe(["pad"]);
		model.Roll.Title.ShouldBe("pad · lead-in into intro");
	}

	[Test]
	public void A_songs_own_patterns_are_listed_renamed_everywhere_made_unique_in_one_place_and_deleted_once_unused()
	{
		using var rig = new Rig(file: Pieces);
		var bench = rig.Workbench;
		JsonObject File() => (JsonObject)JsonNode.Parse(bench.Editor!.Text)!;
		bench.SongPatterns().Select(p => (p.Name, p.Kind, p.Bars, p.Uses)).ShouldBe(
			[("a", "line", 1, 2), ("b", "line", 1, 1), ("e1", "line", 1, 1), ("e2", "line", 1, 1), ("two", "play", 2, 1)]);

		// Renamed, in its place among the others, and wherever it is named
		bench.RenameSongPattern("a", "b").ShouldNotBeNull();
		bench.RenameSongPattern("a", "Not A Name").ShouldNotBeNull();
		bench.RenameSongPattern("a", "opening").ShouldBeNull();
		var file = File();
		file["patterns"]!.AsObject().Select(p => p.Key).ShouldBe(["opening", "b", "e1", "e2", "two"]);
		file["sections"]![0]!["parts"]![0]!["play"]![0]!.GetValue<string>().ShouldBe("opening");
		file["patterns"]!["two"]!["play"]![0]!.GetValue<string>().ShouldBe("opening");

		// Bar 1 plays it, as does bar 2 inside "two": made unique there, bar 1 keeps the name
		var model = bench.ViewModel;
		bench.SelectPlacement(model.Tracks[0].Placements[0], 1);
		model.Roll.Title.ShouldBe("melody · verse · bar 2 · pattern opening, 2 uses");
		model.Roll.CanMakeUnique.ShouldBeTrue();
		bench.MakePieceUnique().ShouldBeNull();
		file = File();
		file["patterns"]!["two"]!["play"]![0]!["notes"]!.GetValue<string>().ShouldBe("1 3 5 3");
		file["sections"]![0]!["parts"]![0]!["play"]![0]!.GetValue<string>().ShouldBe("opening");
		model.Roll.Title.ShouldBe("melody · verse · bar 2 · pattern two");
		model.Roll.CanMakeUnique.ShouldBeFalse();

		// Deleted only once nothing plays it; a song with no project keeps its patterns
		bench.DeleteSongPattern("opening").ShouldNotBeNull();
		bench.MoveSongPatternToProject("b").ShouldNotBeNull();
		bench.SelectPlacement(model.Tracks[0].Placements[0], 0);
		model.Roll.Title.ShouldBe("melody · verse · bar 1 · pattern opening");
		bench.MakePieceUnique().ShouldBeNull();
		bench.SongPatterns().Single(p => p.Name == "opening").Uses.ShouldBe(0);
		bench.DeleteSongPattern("opening").ShouldBeNull();
		File()["patterns"]!.AsObject().Select(p => p.Key).ShouldBe(["b", "e1", "e2", "two"]);
	}

	[Test]
	public void A_tracks_note_effect_copies_are_drawn_beside_the_notes_they_copy_coming_round_past_the_end()
	{
		using var rig = new Rig(file: """
			{
			  "format": "lunelle-song/3",
			  "tempo": 120,
			  "tracks": [{ "name": "lead", "patch": "click",
			    "noteEffects": [{ "fx": "double", "copies": [{ "time": "1/8", "transpose": 12 }, { "time": "1/2", "to": "echo" }] }] },
			    { "name": "echo", "patch": "click" }],
			  "sections": [{ "name": "verse", "bars": 1, "parts": [{ "track": "lead", "name": "tune", "line": "quarters", "notes": "1 . . 3" }] }]
			}
			""");
		var model = rig.Workbench.ViewModel;
		model.Tracks[0].Placements[0].Select();
		var roll = model.Roll;
		var notes = roll.Notes;
		// An eighth after each quarter-note, an octave (7 degrees) up; the copy the echo track plays isn't this track's
		roll.Copies.ShouldBe([
			(0.5, 1d, notes[0].Row - 7),
			(3.5, 0.5, notes[1].Row - 7),
			(0d, 0.5, notes[1].Row - 7),
		]);
	}

	[Test]
	public void A_tracks_note_effects_are_edited_as_one_list_its_own_humanise_first_and_checked_before_they_are_written()
	{
		using var rig = new Rig(file: """
			{
			  "format": "lunelle-song/3",
			  "tempo": 120,
			  "tracks": [{ "name": "lead", "patch": "click", "humanise": { "ms": 5, "velocity": 0.1 } }, { "name": "echo", "patch": "click" }],
			  "sections": [{ "name": "verse", "bars": 1, "parts": [{ "track": "lead", "name": "tune", "line": "quarters", "notes": "1 . . 3" }] }]
			}
			""");
		var bench = rig.Workbench;
		JsonObject Lead() => (JsonObject)JsonNode.Parse(bench.Editor!.Text)!["tracks"]![0]!;
		var effects = bench.TrackNoteEffects("lead");
		effects.Count.ShouldBe(1);
		effects[0]!["fx"]!.GetValue<string>().ShouldBe("humanise");
		effects[0]!["ms"]!.GetValue<double>().ShouldBe(5);

		// Refused, and nothing written: a time that isn't one, a copy to itself, a second humanise
		var before = bench.Editor!.Text;
		bench.EditNoteEffects("lead", list => list.Add(new JsonObject { ["fx"] = "double", ["copies"] = new JsonArray(new JsonObject { ["time"] = "soon" }) })).ShouldNotBeNull();
		bench.EditNoteEffects("lead", list => list.Add(new JsonObject { ["fx"] = "double", ["copies"] = new JsonArray(new JsonObject { ["time"] = "1/8", ["to"] = "lead" }) })).ShouldNotBeNull();
		bench.EditNoteEffects("lead", list => list.Add(new JsonObject { ["fx"] = "humanise" })).ShouldNotBeNull();
		bench.Editor!.Text.ShouldBe(before);

		// A double added, then humanise moved after it: one list, the track's own humanise gone
		bench.EditNoteEffects("lead", list => list.Add(new JsonObject { ["fx"] = "double", ["copies"] = new JsonArray(new JsonObject { ["time"] = "1/8", ["transpose"] = 12 }) })).ShouldBeNull();
		bench.EditNoteEffects("lead", list =>
		{
			var humanise = list[0];
			list.RemoveAt(0);
			list.Add(humanise);
		}).ShouldBeNull();
		var lead = Lead();
		lead["humanise"].ShouldBeNull();
		lead["noteEffects"]!.AsArray().Select(e => e!["fx"]!.GetValue<string>()).ShouldBe(["double", "humanise"]);

		// The song plays it: the roll draws its copies (the last note's comes round to the start)
		var model = bench.ViewModel;
		model.Tracks[0].Placements[0].Select();
		model.Roll.Copies.Count.ShouldBe(3);

		// All taken out, the track has none
		bench.EditNoteEffects("lead", list => list.Clear()).ShouldBeNull();
		Lead()["noteEffects"].ShouldBeNull();
	}

	[Test]
	public void A_note_dragged_past_its_parts_end_is_tied_into_the_next_sections_part_and_untied_when_it_comes_back()
	{
		using var rig = new Rig(file: """
			{
			  "format": "lunelle-song/3",
			  "tempo": 120,
			  "tracks": [{ "name": "lead", "patch": "click" }],
			  "sections": [
			    { "name": "intro", "bars": 1, "parts": [{ "track": "lead", "name": "a", "line": "quarters", "notes": "1 . . 5" }], "exits": [{ "then": "verse" }] },
			    { "name": "verse", "bars": 1, "parts": [{ "track": "lead", "name": "b", "line": "quarters", "notes": ". . 3 ." }], "exits": [{ "then": "intro" }] }
			  ]
			}
			""");
		var bench = rig.Workbench;
		string Notes(int section) => JsonNode.Parse(bench.Editor!.Text)!["sections"]![section]!["parts"]![0]!["notes"]!.GetValue<string>();
		var model = bench.ViewModel;
		model.Tracks[0].Placements[0].Select();
		var roll = model.Roll;
		var five = roll.Notes.Single(n => n.Token == "5");

		// Its end dragged two steps past the part's: slides out, and the verse carries it on for those two
		roll.Press(five.Step, five.Row, secondary: false, twice: false);
		roll.DragTo(5, five.Row);
		Notes(0).ShouldBe("1 . . 5~");
		Notes(1).ShouldBe("-5 - 3 .");
		roll.DragTo(4, five.Row);
		Notes(1).ShouldBe("-5 . 3 .");
		// Back inside, the tie is gone
		roll.DragTo(3, five.Row);
		Notes(0).ShouldBe("1 . . 5");
		Notes(1).ShouldBe(". . 3 .");
		roll.DragTo(4, five.Row);
		roll.Release();
		Notes(0).ShouldBe("1 . . 5~");
		Notes(1).ShouldBe("-5 . 3 .");
		roll.Notes.Single(n => n.Token.StartsWith('5')).Token.ShouldBe("5~");

		// Into another note it won't go: held to the end, untied
		model.Tracks[0].Placements[0].Select();
		var one = roll.Notes.Single(n => n.Token == "1");
		roll.Press(one.Step, one.Row, secondary: false, twice: false);
		roll.DragTo(4, one.Row);
		roll.Release();
		Notes(0).ShouldBe("1 - - -");
		Notes(1).ShouldBe("-5 . 3 .");
	}

	[Test]
	public void A_note_tied_out_of_a_part_that_repeats_carries_into_its_own_start_and_into_the_next_section()
	{
		using var rig = new Rig(file: """
			{
			  "format": "lunelle-song/3",
			  "tempo": 120,
			  "tracks": [{ "name": "lead", "patch": "click" }],
			  "sections": [
			    { "name": "intro", "bars": 2, "parts": [{ "track": "lead", "name": "a", "line": "quarters", "notes": ". . . 5" }], "exits": [{ "then": "verse" }] },
			    { "name": "verse", "bars": 1, "parts": [{ "track": "lead", "name": "b", "line": "quarters", "notes": ". . 3 ." }], "exits": [{ "then": "intro" }] }
			  ]
			}
			""");
		var bench = rig.Workbench;
		string Notes(int section) => JsonNode.Parse(bench.Editor!.Text)!["sections"]![section]!["parts"]![0]!["notes"]!.GetValue<string>();
		var model = bench.ViewModel;
		model.Tracks[0].Placements[0].Select();
		var roll = model.Roll;
		var five = roll.Notes.Single(n => n.Token == "5");
		roll.Press(five.Step, five.Row, secondary: false, twice: false);
		roll.DragTo(4, five.Row);
		roll.Release();
		Notes(0).ShouldBe("-5 . . 5~");
		Notes(1).ShouldBe("-5 . 3 .");
	}

	[Test]
	public void A_parts_notes_or_a_piece_written_where_it_plays_is_made_a_song_pattern_played_there_by_name()
	{
		using var rig = new Rig(file: LeadIns);
		var bench = rig.Workbench;
		JsonObject File() => (JsonObject)JsonNode.Parse(bench.Editor!.Text)!;
		var model = bench.ViewModel;

		// The verse's melody: its notes out to a pattern, the part playing it, its lead-in kept
		model.Tracks[0].Cells[1].Placements[0].Select();
		model.Roll.CanNamePiece.ShouldBeTrue();
		bench.NameRollPiece().ShouldBeNull();
		var file = File();
		var part = file["sections"]![1]!["parts"]![0]!;
		part["play"]!.AsArray().Select(p => p!.GetValue<string>()).ShouldBe(["melody-verse"]);
		part["notes"].ShouldBeNull();
		part["leadIn"].ShouldNotBeNull();
		file["patterns"]!["melody-verse"]!["notes"]!.GetValue<string>().ShouldBe("1 3 5 3 | 5 . . .");
		// Now a piece of a pattern, which it can't be made again
		model.Roll.Title.ShouldBe("melody · verse · bars 1–2 · pattern melody-verse");
		model.Roll.CanNamePiece.ShouldBeFalse();

		// Its lead-in, written where it plays, named too
		model.Tracks[0].Cells[1].Placements[0].SelectLeadIn();
		bench.NameRollPiece().ShouldBeNull();
		file = File();
		file["sections"]![1]!["parts"]![0]!["leadIn"]!.GetValue<string>().ShouldBe("melody-verse-lead-in");
		file["patterns"]!["melody-verse-lead-in"]!["notes"]!.GetValue<string>().ShouldBe(". . 5 6");
		model.Roll.Title.ShouldBe("melody · lead-in into verse · pattern melody-verse-lead-in");

		// A part of pieces takes a new lead-in written like its first piece
		model.Tracks[0].Cells[1].Placements[0].RemoveLeadIn();
		model.Tracks[0].Cells[1].Placements[0].AddLeadIn().ShouldBeNull();
		var leadIn = File()["sections"]![1]!["parts"]![0]!["leadIn"]!;
		leadIn["line"]!.GetValue<string>().ShouldBe("quarters");
		leadIn["notes"]!.GetValue<string>().ShouldBe(". . . .");
	}

	[Test]
	public void A_place_that_repeats_a_shared_pattern_is_made_unique_with_a_copy_under_a_new_name_still_repeated()
	{
		using var rig = new Rig(file: """
			{
			  "format": "lunelle-song/3",
			  "tempo": 120,
			  "tracks": [{ "name": "lead", "patch": "click" }],
			  "patterns": { "a": { "line": "quarters", "notes": "1 3 5 3" } },
			  "sections": [
			    { "name": "verse", "bars": 3, "parts": [{ "track": "lead", "name": "melody", "play": ["a", { "pattern": "a", "times": 2 }] }] }
			  ]
			}
			""");
		var bench = rig.Workbench;
		var model = bench.ViewModel;
		bench.SelectPlacement(model.Tracks[0].Placements[0], 2);
		model.Roll.CanMakeUnique.ShouldBeTrue();
		bench.MakePieceUnique().ShouldBeNull();
		var file = (JsonObject)JsonNode.Parse(bench.Editor!.Text)!;
		var play = file["sections"]![0]!["parts"]![0]!["play"]!;
		play[0]!.GetValue<string>().ShouldBe("a");
		play[1]!["pattern"]!.GetValue<string>().ShouldBe("a-2");
		play[1]!["times"]!.GetValue<int>().ShouldBe(2);
		file["patterns"]!["a-2"]!["notes"]!.GetValue<string>().ShouldBe("1 3 5 3");
		model.Roll.Title.ShouldBe("melody · verse · bar 3 · pattern a-2");
	}

	[Test]
	public void A_lead_in_a_variation_chooses_is_drawn_for_each_option_and_opens_as_that_option_plays_it()
	{
		using var rig = new Rig(file: """
			{
			  "format": "lunelle-song/3",
			  "tempo": 120,
			  "tracks": [{ "name": "lead", "patch": "click" }],
			  "variations": [{ "name": "way", "options": 2, "pick": "cycle" }],
			  "sections": [
			    { "name": "intro", "bars": 1, "parts": [{ "track": "lead", "name": "pad", "line": "quarters", "notes": "1 . . ." }] },
			    { "name": "verse", "bars": 1, "parts": [{ "track": "lead", "name": "melody", "line": "quarters", "notes": "1 3 5 3",
			        "leadIn": { "play": [{ "variation": "way", "options": [{ "line": "quarters", "notes": ". . 5 6" }, { "line": "quarters", "notes": ". . . 7" }] }] } }],
			      "exits": [{ "then": "intro" }] }
			  ]
			}
			""");
		var model = rig.Workbench.ViewModel;
		var leadIns = model.Tracks[0].Cells[0].LeadIns;
		leadIns.Count.ShouldBe(2);
		leadIns.Select(c => c.LeadInNotes.Count).ShouldBe([2, 1]);
		leadIns[1].SelectLeadIn();
		model.Roll.Title.ShouldBe("melody · lead-in into verse · way is 2");
		model.Roll.Notes.Select(n => n.Token).ShouldBe(["7"]);
	}
}
