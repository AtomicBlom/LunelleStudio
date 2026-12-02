using System.Text.Json.Nodes;

using BinaryVibrance.Lunelle.Format;
using BinaryVibrance.Lunelle.Music;

namespace BinaryVibrance.LunelleStudio;

// Patterns (docs/spec/ui-patterns.md, Lunelle's patterns.md): a part's notes extracted into a pattern of the project's,
// a pattern a part plays detached back into notes of its own, and a pattern from the library put into the part chosen.
// Each is one undoable step, and the part sounds the same before and after an extract or a detach
public sealed partial class Workbench
{
	// What a part's content is: its notation's keys, and the options a pattern carries
	private static readonly string[] ContentKeys = ["line", "beat", "strum", "notes", "rows", "sequence", "overChords", "octave", "voicing", "spread"];

	/// <summary>
	/// Makes a pattern of the part chosen (its notes, its step and its notation's options) at
	/// <c>Patterns/&lt;id&gt;.pattern.json</c>, and has the part play it in their place: its track, condition and placement
	/// stay. One undoable step. Why it can't be, or null.
	/// </summary>
	public string? ExtractSelected(string id)
	{
		id = id.Trim();
		if (_catalog.Root is not { } root)
			return "This project has no folder for patterns.";
		if (Chosen() is not { } chosen || _editor!.Part(chosen.Section, chosen.Index) is not { } part)
			return "Choose a part with notes of its own.";
		if (part["pattern"] is not null)
			return "This part plays a pattern already.";
		var kind = part["beat"] is not null ? "beat" : part["line"] is not null ? "line" : part["strum"] is not null ? "strum" : null;
		if (kind is null)
			return "This part's notes are a sequence of parts, which a pattern of one kind can't hold: make each its own pattern.";
		if (EntryIds.IdProblem(id) is { } bad)
			return $"{bad}: use lowercase letters, digits and hyphens, a '/' before a folder's name (drums/groove).";
		var path = Path.Combine(root, "Patterns", id.Replace('/', Path.DirectorySeparatorChar) + ".pattern.json");
		if (Files.Exists(path))
			return $"There is a pattern {id} already.";
		var pattern = new JObject()
			.Set("format", new JString("lunelle-pattern/1"))
			.Set("kind", new JString(kind))
			.Set("step", new JString(part[kind]!.GetValue<string>()));
		var meter = _editor.Text is { } text && JsonNode.Parse(text)?["meter"]?.GetValue<string>() is { } m ? m : null;
		if (meter is not null)
			pattern.Set("meter", new JString(meter));
		foreach (var key in new[] { "rows", "notes", "overChords", "octave", "voicing", "spread" })
			if (part[key] is { } value)
				pattern.Set(key, JReader.Parse(value.ToJsonString()));
		using (Document?.Transaction($"extract pattern {id}"))
		{
			Files.WriteText(path, JWriter.Write(pattern) + "\n");
			Seal();
		_editor.Edit(song =>
			{
				var edited = (JsonObject)song["sections"]![chosen.Section]!["parts"]![chosen.Index]!;
				foreach (var key in ContentKeys)
					edited.Remove(key);
				edited["pattern"] = id;
			});
			_editor.Save();
		}
		ViewModel.BuildText = $"Made the pattern {id}. The part plays it once the project is read again.";
		return null;
	}

	/// <summary>Extracts the part chosen as a pattern named for its track and section, the first such name free.</summary>
	public string? ExtractSelectedNamed()
	{
		if (_selected is not { } selected || FindPlacement(selected) is not { } placement || _catalog.Root is not { } root)
			return ExtractSelected("");
		string Slug(string text) => new([.. text.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')]);
		var stem = $"parts/{Slug(placement.Track.Name)}-{Slug(placement.Section.Name)}".Replace("--", "-", StringComparison.Ordinal).TrimEnd('-');
		var id = stem;
		for (var n = 2; Files.Exists(Path.Combine(root, "Patterns", id.Replace('/', Path.DirectorySeparatorChar) + ".pattern.json")); n++)
			id = $"{stem}-{n}";
		return ExtractSelected(id);
	}

	/// <summary>
	/// Writes the pattern the part chosen plays into the part, with its transforms (patterns.md §5), so its notes are its
	/// own to edit. One undoable step. Why it can't be, or null.
	/// </summary>
	public string? DetachSelected()
	{
		if (Chosen() is not { } chosen || _editor!.Part(chosen.Section, chosen.Index) is not { } part || part["pattern"] is null)
			return "Choose a part that plays a pattern.";
		if (_catalog.ResolveSong is not { } resolve || _catalog.Songs.Count <= _songIndex)
			return "This project can't resolve its songs here.";
		var (json, problem) = resolve(_catalog.Songs[_songIndex].Name, _editor.Text);
		if (problem is not null || json is null)
			return problem ?? "The song couldn't be resolved.";
		var resolvedParts = json["sections"]?.Items.ElementAtOrDefault(chosen.Section)?["parts"]?.Items;
		var rawParts = (JsonNode.Parse(_editor.Text)?["sections"]?[chosen.Section]?["parts"] as JsonArray)?.Count;
		if (resolvedParts is null || resolvedParts.Count != rawParts || resolvedParts[chosen.Index] is not JObject written)
			return "The part's pattern can't be written in: another part in its section can't be played.";
		var content = JsonNode.Parse(written.ToString())!.AsObject();
		Seal();
		_editor.Edit(song =>
		{
			var parts = (JsonArray)song["sections"]![chosen.Section]!["parts"]!;
			parts[chosen.Index] = content.DeepClone();
		});
		_editor.Save();
		Seal();
		Rebuild(swap: true);
		return null;
	}

	/// <summary>
	/// Has the part chosen play pattern <paramref name="reference"/> (<c>drums/groove</c>, <c>lunelle:…</c>) in place of
	/// its notes: its track, condition and placement stay. One undoable step. Why it can't be, or null.
	/// </summary>
	public string? UsePattern(string reference)
	{
		if (Chosen() is not { } chosen || _editor!.RawPart(chosen.Section, chosen.Index) is not { } part || part["code"] is not null)
			return "Choose a part, in a lane, to play the pattern.";
		Seal();
		_editor.Edit(song =>
		{
			var edited = (JsonObject)song["sections"]![chosen.Section]!["parts"]![chosen.Index]!;
			foreach (var key in ContentKeys.Append("part"))
				edited.Remove(key);
			edited["pattern"] = reference;
		});
		_editor.Save();
		Seal();
		Rebuild(swap: true);
		return null;
	}

	/// <summary>
	/// What kind of music a pattern of the project's is: <c>"beat"</c>, <c>"line"</c>, <c>"strum"</c> or
	/// <c>"sequence"</c>; null for one that can't be read.
	/// </summary>
	public string? PatternKind(string id)
	{
		if (_catalog.Root is not { } root)
			return null;
		try
		{
			var path = Path.Combine(root, "Patterns", id.Replace('/', Path.DirectorySeparatorChar) + ".pattern.json");
			if (!Files.Exists(path) || JReader.Parse(Files.ReadText(path)) is not JObject json)
				return null;
			return json["sequence"] is not null ? "sequence" : json["kind"]?.Str;
		}
		catch (Exception ex) when (ex is FormatError or IOException)
		{
			return null;
		}
	}

	/// <summary>
	/// Why pattern <paramref name="id"/> wouldn't fit a part of track <paramref name="track"/> (a beat over a patch, a
	/// line or a strum over a kit, patterns.md §6), or null where it would, or where its kind can't be told.
	/// </summary>
	public string? PatternMisfit(string id, string track)
	{
		if (_song?.Tracks.FirstOrDefault(t => t.Name == track) is not { } playing)
			return null;
		var isKit = playing.Kit is not null;
		return PatternKind(id) switch
		{
			"beat" when !isKit => $"{id} is a beat, for a kit's track; {track} plays a patch.",
			"line" or "strum" when isKit => $"{id} is a {PatternKind(id)}, for a patch's track; {track} plays a kit.",
			_ => null,
		};
	}

	/// <summary>
	/// A pattern dropped on Arrange (docs/spec/ui-patterns.md): onto <paramref name="onto"/>, a part of track
	/// <paramref name="track"/> in section <paramref name="section"/>, it plays the pattern in place of its notes; onto the
	/// lane's empty ground, a new part of the track plays it, after the track's others there. With
	/// <paramref name="inline"/> the pattern's content is written into the part instead, its own to edit. One undoable
	/// step. Why it can't be, or null.
	/// </summary>
	public string? DropPattern(string id, string track, int section, PlacementViewModel? onto, bool inline)
	{
		if (_editor is null)
			return "This song is code: drop a pattern on a song with a file.";
		if (PatternMisfit(id, track) is { } misfit)
			return misfit;
		using (Document?.Transaction(inline ? $"copy pattern {id}" : $"use pattern {id}"))
		{
			if (onto is not null)
			{
				SelectPlacement(onto);
				if (UsePattern(id) is { } why)
					return why;
			}
			else
			{
				Seal();
				AddPart(section, track, content: new JsonObject { ["track"] = track, ["pattern"] = id });
				_editor.Save();
				Seal();
			}
			return inline ? DetachSelected() : null;
		}
	}

	// The library's patterns dimmed where they wouldn't fit the part chosen, of the track named
	private void ShowPatternFits(string track)
	{
		foreach (var pattern in ViewModel.LibraryPatterns)
			pattern.Misfit = PatternMisfit(pattern.Id, track);
	}

	/// <summary>How many parts, in all the project's songs, play pattern <paramref name="id"/>.</summary>
	public int PatternUses(string id)
	{
		if (_catalog.Root is not { } root)
			return 0;
		var count = 0;
		foreach (var song in Files.List(Path.Combine(root, "Songs")).Where(f => f.EndsWith(".song.json", StringComparison.Ordinal)))
		{
			try
			{
				if (JReader.Parse(Files.ReadText(Path.Combine(root, "Songs", song))) is not JObject json)
					continue;
				foreach (var section in json["sections"]?.Items ?? [])
					foreach (var part in section["parts"]?.Items ?? [])
						count += (part["pattern"]?.Str == id ? 1 : 0) + (part["endWith"]?["pattern"]?.Str == id ? 1 : 0);
			}
			catch (Exception ex) when (ex is FormatError or IOException)
			{
			}
		}
		return count;
	}

	// The part chosen, by its section and its index in the file, while its song has a file
	private (int Section, int Index)? Chosen() =>
		_editor is not null && _selected is { } selected && FindPlacement(selected) is { } placement
			? (placement.Section.Index, IndexIn(placement))
			: null;

	// The roll, for a part that plays a pattern: which, and how many play it; or that a part of notes can be extracted
	private bool ShowPatternInRoll(JsonObject part, string label)
	{
		var roll = ViewModel.Roll;
		if (part["pattern"]?.GetValue<string>() is not { } pattern)
		{
			roll.ShowPattern(null, canExtract: _catalog.Root is not null && part["sequence"] is null);
			return false;
		}
		var uses = PatternUses(pattern);
		roll.ShowNone($"This part plays the pattern {pattern}{(uses > 1 ? $", which {uses} parts play" : "")}. Detach it to edit its notes here; edit the pattern's file to change them for every part.", label);
		roll.ShowPattern(pattern, canExtract: false);
		roll.ShowCode(false, false, "");
		return true;
	}

	// One step from a part to a piece of its "play" list: the list's item at Item, a variation item's option at Option, or
	// the song's own pattern called Pattern
	private readonly record struct PieceStep(int Item = -1, int Option = -1, string? Pattern = null, string? Key = null);

	// A piece of a part's "play" list found: where it is from the part, its bars in a pass of the part, and the song's own
	// pattern it is (null for one written where it plays) and the variation option it is (null for one every pass plays)
	private sealed record Piece(List<PieceStep> Path, int FirstBar, int Bars, string? Pattern, string? Option);

	// The roll, for a part that plays a "play" list: the piece at the bar chosen, as the clip chosen plays it (its option of a
	// variation item), edited where it is, in the part or among the song's own patterns. False when the piece can't be shown
	private bool ShowPieceInRoll(Placement placement, int section, int index)
	{
		var editor = _editor!;
		var roll = ViewModel.Roll;
		var label = $"{placement.Name} · {placement.Section.Name}";
		var root = JsonNode.Parse(editor.Text) as JsonObject;
		if (root?["sections"]?[section]?["parts"]?[index] is not JsonObject whole)
			return false;
		var total = PieceBars(root, whole, 0);
		if (total <= 0)
			return false;
		var bar = Math.Max(0, _rollBar) % total;
		if (FindPiece(root, whole, bar, [], 0, null, null, 0) is not { } piece || Follow(root, whole, piece.Path) is not JsonObject content)
		{
			roll.ShowNone("This bar of the part plays a pattern of the project's. Edit the pattern's file to change it.", label);
			roll.ShowPattern(null, canExtract: false);
			roll.ShowCode(false, false, "");
			return true;
		}
		var step = (content["line"] ?? content["beat"] ?? content["strum"])?.GetValue<string>() switch
		{
			"quarters" => Ticks.Quarter,
			"eighths" => Ticks.Eighth,
			"sixteenths" => Ticks.Sixteenth,
			"thirty-seconds" => Ticks.ThirtySecond,
			_ => Ticks.Triplet,
		};
		var ticksPerBar = placement.Section.Song.Meter.TicksPerBar;
		var uses = piece.Pattern is { } name ? SongPatternUses(root, name) : 0;
		var where = (piece.Option is { } option ? $" · {option}" : piece.Pattern is null ? " · every pass" : "")
			+ (piece.Pattern is { } pattern ? $" · pattern {pattern}{(uses > 1 ? $", {uses} uses" : "")}" : "");
		var bars = piece.Bars == 1 ? $"bar {piece.FirstBar + 1}" : $"bars {piece.FirstBar + 1}–{piece.FirstBar + piece.Bars}";
		var path = piece.Path;
		roll.ShowPattern(null, canExtract: false);
		_rollPiece = piece.Pattern is not null ? (section, index, path) : null;
		_rollNamable = piece.Pattern is null ? (section, index, path, $"{placement.Name}-{placement.Section.Name}-bar{piece.FirstBar + 1}") : null;
		roll.CanNamePiece = _rollNamable is not null;
		roll.CanMakeUnique = uses > 1;
		roll.KitPieces = placement.Track.Kit is { } kit ? [.. kit.Pieces.Select(p => p.Piece.Id)] : [];
		roll.Chords = ChordTones(placement, step, content["overChords"]?.GetValue<bool>() == true, piece.FirstBar * ticksPerBar);
		roll.CopyShifts = CopyShifts(placement.Track, placement.Section.Song.Tempo, step);
		roll.Show($"{label} · {bars}{where}", (JsonObject)content.DeepClone(), ticksPerBar / step, editor.IsEdited(section, index), editor.CanUndo, editor.CanRedo,
			change =>
			{
				editor.Edit(file =>
				{
					if (file["sections"]?[section]?["parts"]?[index] is JsonObject part && Follow(file, part, path) is JsonObject at)
						change(at);
				});
				Rebuild(swap: true);
			},
			gesture =>
			{
				if (gesture == 1)
					editor.BeginGesture();
				else
					editor.EndGesture();
			},
			_rollRefocus ? (bar - piece.FirstBar) * ticksPerBar / step : null);
		_rollRefocus = false;
		roll.ShowCode(false, false, "");
		return true;
	}

	// The roll, for a part's lead-in: its bar, as the clip chosen plays it, edited where it is (in the part, or the song's own
	// pattern it names); a project's pattern is only named
	private void ShowLeadInRoll(Placement placement, int section, int index)
	{
		var editor = _editor!;
		var roll = ViewModel.Roll;
		var label = $"{placement.Name} · lead-in into {placement.Section.Name}";
		var root = JsonNode.Parse(editor.Text) as JsonObject;
		string? pattern = null, option = null;
		List<PieceStep> path = [new PieceStep(Key: "leadIn")];
		JsonObject? content = null;
		if (root?["sections"]?[section]?["parts"]?[index] is JsonObject whole
			&& ItemContent(root, whole["leadIn"], path, ref pattern, ref option, 0) is { } found)
		{
			content = found;
			// A lead-in of pieces: its first, as the clip chosen plays it (its option of a variation item)
			if (found["play"] is not null)
			{
				content = null;
				if (FindPiece(root, found, 0, path, 0, pattern, option, 0) is { } piece && Follow(root, whole, piece.Path) is JsonObject inner)
				{
					content = inner;
					path = piece.Path;
					pattern = piece.Pattern;
					option = piece.Option;
				}
			}
		}
		if (content is null)
		{
			roll.ShowNone("This lead-in plays a pattern of the project's. Edit the pattern's file to change it.", label);
			roll.ShowPattern(null, canExtract: false);
			roll.ShowCode(false, false, "");
			return;
		}
		var step = (content["line"] ?? content["beat"] ?? content["strum"])?.GetValue<string>() switch
		{
			"quarters" => Ticks.Quarter,
			"eighths" => Ticks.Eighth,
			"sixteenths" => Ticks.Sixteenth,
			"thirty-seconds" => Ticks.ThirtySecond,
			_ => Ticks.Triplet,
		};
		var ticksPerBar = placement.Section.Song.Meter.TicksPerBar;
		var uses = pattern is { } name ? SongPatternUses(root!, name) : 0;
		var where = (option is { } picked ? $" · {picked}" : "") + (pattern is not null ? $" · pattern {pattern}{(uses > 1 ? $", {uses} uses" : "")}" : "");
		roll.ShowPattern(null, canExtract: false);
		_rollPiece = pattern is not null ? (section, index, path) : null;
		_rollNamable = pattern is null ? (section, index, path, $"{placement.Name}-{placement.Section.Name}-lead-in") : null;
		roll.CanNamePiece = _rollNamable is not null;
		roll.CanMakeUnique = uses > 1;
		roll.KitPieces = placement.Track.Kit is { } kit ? [.. kit.Pieces.Select(p => p.Piece.Id)] : [];
		// It plays over the section's first chord, as the player reads it
		roll.Chords = ChordTones(placement, step, content["overChords"]?.GetValue<bool>() == true);
		roll.CopyShifts = CopyShifts(placement.Track, placement.Section.Song.Tempo, step);
		roll.Show($"{label}{where}", (JsonObject)content.DeepClone(), ticksPerBar / step, editor.IsEdited(section, index), editor.CanUndo, editor.CanRedo,
			change =>
			{
				editor.Edit(file =>
				{
					if (file["sections"]?[section]?["parts"]?[index] is JsonObject part && Follow(file, part, path) is JsonObject at)
						change(at);
				});
				Rebuild(swap: true);
			},
			gesture =>
			{
				if (gesture == 1)
					editor.BeginGesture();
				else
					editor.EndGesture();
			},
			_rollRefocus ? 0 : null);
		_rollRefocus = false;
		roll.ShowCode(false, false, "");
	}

	// Where each piece of a part's "play" list gives way to the next, in ticks into a pass (its end left out): each item's
	// bars, as many times as it plays; a project's pattern as long as its file says
	private IReadOnlyList<int> PieceEdges(JsonObject? root, Placement placement)
	{
		if (root?["sections"]?[placement.Section.Index]?["parts"]?[IndexIn(placement)] is not JsonObject whole || whole["play"] is not JsonArray items)
			return [];
		var ticksPerBar = placement.Section.Song.Meter.TicksPerBar;
		var edges = new List<int>();
		var at = 0;
		foreach (var item in items)
		{
			string? pattern = null, option = null;
			var times = Math.Max(1, (item as JsonObject)?["times"]?.GetValue<int>() ?? 1);
			var bars = ItemContent(root, item, [], ref pattern, ref option, 1) is { } inner ? PieceBars(root, inner, 1) : ProjectPatternBars(item);
			for (var t = 0; t < times; t++)
			{
				at += Math.Max(1, bars);
				edges.Add(at * ticksPerBar);
			}
		}
		if (edges.Count > 0)
			edges.RemoveAt(edges.Count - 1);
		return edges;
	}

	// How many bars a project's pattern a "play" item names is, by its file; 1 where it can't be read
	private int ProjectPatternBars(JsonNode? item)
	{
		var id = item is JsonValue value && value.TryGetValue<string>(out var name) ? name : (item as JsonObject)?["pattern"]?.GetValue<string>();
		if (id is null || _catalog.Root is not { } projectRoot)
			return 1;
		try
		{
			var path = Path.Combine(projectRoot, "Patterns", id.Replace('/', Path.DirectorySeparatorChar) + ".pattern.json");
			return Files.Exists(path) && JsonNode.Parse(Files.ReadText(path)) is JsonObject pattern ? PieceBars(pattern, pattern, 1) : 1;
		}
		catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
		{
			return 1;
		}
	}

	// The node a path leads to from a part: through "play" items, variation options and the song's own patterns
	private static JsonNode? Follow(JsonObject root, JsonObject part, List<PieceStep> path)
	{
		JsonNode? at = part;
		foreach (var step in path)
			at = step.Key is { } key ? at?[key]
				: step.Pattern is { } name ? root["patterns"]?[name]
				: step.Option >= 0 ? at?["options"]?[step.Option]
				: at?["play"]?[step.Item];
		return at;
	}

	// The content an item stands for, the steps taken to it added to `path`: the song's own pattern it names (followed), the
	// option of a variation item the clip chosen plays (the first for another variation's), or itself; null for a project's
	// pattern, which isn't in the song
	private JsonObject? ItemContent(JsonObject root, JsonNode? item, List<PieceStep> path, ref string? pattern, ref string? option, int depth)
	{
		if (depth > Lunelle.Format.Resolver.MaxDepth)
			return null;
		if (item is JsonValue value && value.TryGetValue<string>(out var name))
		{
			if (root["patterns"]?[name] is not JsonObject own)
				return null;
			path.Add(new PieceStep(Pattern: name));
			pattern = name;
			return ItemContent(root, own, path, ref pattern, ref option, depth + 1);
		}
		if (item is not JsonObject obj)
			return null;
		if (obj["variation"]?.GetValue<string>() is { } variation && obj["options"] is JsonArray options && options.Count > 0)
		{
			var picked = _rollOption is { } chosen && chosen.Variation == variation ? Math.Clamp(chosen.Option - 1, 0, options.Count - 1) : 0;
			path.Add(new PieceStep(Option: picked));
			option = $"{variation} is {picked + 1}";
			return ItemContent(root, options[picked], path, ref pattern, ref option, depth + 1);
		}
		if (obj["pattern"] is JsonValue named && named.TryGetValue<string>(out var patternName))
		{
			if (root["patterns"]?[patternName] is not JsonObject own)
				return null;
			path.Add(new PieceStep(Pattern: patternName));
			pattern = patternName;
			return ItemContent(root, own, path, ref pattern, ref option, depth + 1);
		}
		return obj;
	}

	// How many bars one pass of a part's content is: a line's or a beat's bars, a "play" list's or a sequence's items' summed
	private int PieceBars(JsonObject root, JsonObject content, int depth)
	{
		if (depth > Lunelle.Format.Resolver.MaxDepth)
			return 0;
		if ((content["play"] ?? content["sequence"]) is JsonArray items)
		{
			var bars = 0;
			foreach (var item in items)
			{
				string? pattern = null, option = null;
				var times = (item as JsonObject)?["times"]?.GetValue<int>() ?? 1;
				bars += ItemContent(root, item, [], ref pattern, ref option, depth + 1) is { } inner ? PieceBars(root, inner, depth + 1) * times : 0;
			}
			return bars;
		}
		if (content["notes"]?.GetValue<string>() is { } notes)
			return notes.Split('|').Length;
		if (content["rows"] is JsonObject rows && rows.Select(r => r.Value?.GetValue<string>()).FirstOrDefault(r => r is not null) is { } row)
			return row.Split('|').Length;
		return 1;
	}

	// The piece of a "play" list at bar `bar` of one pass of it, as the clip chosen plays it
	private Piece? FindPiece(JsonObject root, JsonObject content, int bar, List<PieceStep> path, int firstBar, string? pattern, string? option, int depth)
	{
		if (depth > Lunelle.Format.Resolver.MaxDepth || content["play"] is not JsonArray items)
			return new Piece(path, firstBar, PieceBars(root, content, depth), pattern, option);
		var at = 0;
		for (var k = 0; k < items.Count; k++)
		{
			var itemPath = new List<PieceStep>(path) { new(Item: k) };
			string? itemPattern = pattern, itemOption = option;
			if (ItemContent(root, items[k], itemPath, ref itemPattern, ref itemOption, depth + 1) is not { } inner)
			{
				at += 1;
				if (bar < at)
					return null;
				continue;
			}
			var bars = PieceBars(root, inner, depth + 1);
			var times = (items[k] as JsonObject)?["times"]?.GetValue<int>() ?? 1;
			if (bar < at + bars * times)
				return FindPiece(root, inner, (bar - at) % Math.Max(1, bars), itemPath, firstBar + at + (bar - at) / Math.Max(1, bars) * bars, itemPattern, itemOption, depth + 1);
			at += bars * times;
		}
		return null;
	}
}
