using System.Text.Json.Nodes;

using BinaryVibrance.Lunelle.Music;

namespace BinaryVibrance.LunelleStudio;

// Ties written by dragging (Lunelle's synth.md, "Tied in"): a note held past its part's end in the roll slides out of it
// (5~, which the roll writes) and the part its track plays next carries it on (-5, and holds where that part rests), one
// note across the edge. What plays next is the part's own start where it repeats within its section, else the track's
// part in the section the song goes to next. The drag changes the tie as it moves and takes it out if it comes back
public sealed partial class Workbench
{
	// The parts a tie being dragged writes into, each with its notes before the drag and how many of its first steps the
	// tie wrote: put back as the drag changes the tie or takes it out
	private List<(int Section, int Index, string Notes, int Written)>? _tieTargets;

	// Ties `note` (held `over` steps past its part's end) into what the track plays next, or with `over` 0 takes the tie
	// out; why it can't, or null. A part that repeats within its section ties into its own start and, for its last pass,
	// into the next section's part; where only one of those can take it, it is tied there and the other is said
	private string? TieOut(Placement placement, NoteToken note, int over)
	{
		if (_editor is null)
			return "This song is code: its ties are written there.";
		if (over <= 0)
		{
			foreach (var undo in _tieTargets ?? [])
				EditTieNotes(undo.Section, undo.Index, text => Restore(text, undo));
			_tieTargets = null;
			return null;
		}
		if (placement.FillPart is not null)
			return "This part ends its section with a fill: tie from the fill's last note.";
		if (_tieTargets is null)
		{
			_tieTargets = [];
			foreach (var (section, index) in TieTargets(placement))
				if (_editor.Part(section, index)?["notes"]?.GetValue<string>() is { } notes)
					_tieTargets.Add((section, index, notes, 0));
			if (_tieTargets.Count == 0)
			{
				_tieTargets = null;
				return "Nothing plays next on this track that a note can be tied into: give the next section a line for it.";
			}
		}
		string? refused = null;
		var tied = 0;
		for (var t = 0; t < _tieTargets.Count; t++)
		{
			var tie = _tieTargets[t];
			if (TieInto(tie, note, over) is { } why)
			{
				refused ??= why;
				continue;
			}
			tied++;
		}
		if (tied == 0)
			return refused;
		if (refused is not null)
			ViewModel.Notice = $"Tied where it could be. {refused}";
		return null;

		// One target: into a rest, the note and its holds; into the same note, that note tied in, as long as it was
		string? TieInto((int Section, int Index, string Notes, int Written) tie, NoteToken note, int over)
		{
			var original = NotationText.Line(tie.Notes);
			if (original.Count == 0)
				return "The track's next part has no notes to tie into.";
			string first;
			var holds = 0;
			if (original[0] == ".")
			{
				first = (note with { Tie = true }).ToString();
				holds = over - 1;
			}
			else if (NoteToken.ParseStack(original[0]) is { Count: 1 } stack && stack[0].Row == note.Row && stack[0].Accidental == note.Accidental)
				first = (stack[0] with { Tie = true }).ToString();
			else
				return "The track's next part starts with another note: a tie carries a note into a rest or into the same note.";
			var written = 1;
			EditTieNotes(tie.Section, tie.Index, text =>
			{
				Restore(text, tie);
				text[0] = first;
				for (var s = 1; s <= holds && s < text.Count && original[s] == "."; s++)
				{
					text[s] = "-";
					written = s + 1;
				}
			});
			var at = _tieTargets!.IndexOf(tie);
			_tieTargets[at] = tie with { Written = written };
			return null;
		}
	}

	// The steps a tie wrote, as they were before the drag
	private static void Restore(NotationText text, (int Section, int Index, string Notes, int Written) tie)
	{
		var original = NotationText.Line(tie.Notes);
		for (var s = 0; s < tie.Written && s < text.Count && s < original.Count; s++)
			text[s] = original[s];
	}

	// A part's notes changed, without building the song again: the roll's own edit that follows does
	private void EditTieNotes(int section, int index, Action<NotationText> change) =>
		_editor!.Edit(file =>
		{
			if (file["sections"]?[section]?["parts"]?[index] is not JsonObject part || part["notes"]?.GetValue<string>() is not { } notes)
				return;
			var text = NotationText.Line(notes);
			change(text);
			part["notes"] = text.ToString();
		});

	// What the track plays after a pass of `placement` ends: its own start where it repeats within its section, and after
	// its last pass the first line the track plays in the section the song goes to next (its exit that always holds, its
	// first exit, or the section after it)
	private List<(int Section, int Index)> TieTargets(Placement placement)
	{
		var section = placement.Section;
		var targets = new List<(int Section, int Index)>();
		if (LoopTicksOf(placement) < section.Bars * section.Song.Meter.TicksPerBar)
			targets.Add((section.Index, IndexIn(placement)));
		if (NextPart(placement) is { } next && !targets.Contains(next))
			targets.Add(next);
		return targets;
	}

	private (int Section, int Index)? NextPart(Placement placement)
	{
		var section = placement.Section;
		var song = section.Song;
		var next = section.Exits.FirstOrDefault(e => e.When is null)?.To ?? section.Exits.FirstOrDefault()?.To
			?? song.Sections[(section.Index + 1) % song.Sections.Count];
		for (var i = 0; i < next.Placements.Count; i++)
			if (next.Placements[i].Track == placement.Track && _editor?.Part(next.Index, i)?["line"] is not null)
				return (next.Index, i);
		return null;
	}
}
