using System.Text.Json.Nodes;

using BinaryVibrance.Lunelle.Format;

namespace BinaryVibrance.LunelleStudio;

/// <summary>One of a song's own patterns (its <c>"patterns"</c>), as the song's inspector lists it.</summary>
/// <param name="Name">Its name, which a part, a <c>play</c> item, a fill or a lead-in names it by.</param>
/// <param name="Kind">What it is: <c>"line"</c>, <c>"beat"</c>, <c>"strum"</c>, <c>"play"</c> (a list of pieces) or <c>"pattern"</c> (another, transformed).</param>
/// <param name="Bars">How many bars one pass of it is.</param>
/// <param name="Uses">How many places in the song name it.</param>
public readonly record struct SongPatternInfo(string Name, string Kind, int Bars, int Uses);

// A song's own patterns (Lunelle's patterns.md §8): listed, renamed with every place that names them, deleted once nothing
// does, moved out to the project's, and one use of a shared one made a copy of its own. Each is one undoable step
public sealed partial class Workbench
{
	/// <summary>The song's own patterns, in the order its file has them; none for a song without a file.</summary>
	public IReadOnlyList<SongPatternInfo> SongPatterns()
	{
		if (_editor is null || JsonNode.Parse(_editor.Text) is not JsonObject root || root["patterns"] is not JsonObject patterns)
			return [];
		var list = new List<SongPatternInfo>();
		foreach (var (name, entry) in patterns)
			if (entry is JsonObject content)
				list.Add(new SongPatternInfo(name, KindOfContent(content), PieceBars(root, content, 0), SongPatternUses(root, name)));
		return list;
	}

	private static string KindOfContent(JsonObject content) =>
		content["line"] is not null ? "line"
		: content["beat"] is not null ? "beat"
		: content["strum"] is not null ? "strum"
		: content["play"] is not null ? "play"
		: content["pattern"] is not null ? "pattern"
		: "?";

	/// <summary>
	/// Renames the song's own pattern <paramref name="name"/>, and every place in the song that names it. One undoable
	/// step. Why it can't be, or null.
	/// </summary>
	public string? RenameSongPattern(string name, string newName)
	{
		newName = newName.Trim();
		if (_editor is null || JsonNode.Parse(_editor.Text) is not JsonObject root || root["patterns"] is not JsonObject patterns || !patterns.ContainsKey(name))
			return $"The song has no pattern {name}.";
		if (newName == name)
			return null;
		if (EntryIds.IdProblem(newName) is { } bad)
			return $"{bad}: use lowercase letters, digits and hyphens.";
		if (patterns.ContainsKey(newName))
			return $"The song has a pattern {newName} already.";
		if (ViewModel.LibraryPatterns.Any(p => p.Id == newName))
			return $"The project has a pattern {newName}: the song's own of that name would hide it here.";
		Seal();
		_editor.Edit(file =>
		{
			if (file["patterns"] is not JsonObject own)
				return;
			// Its key renamed where it stands, the others kept in their order
			var entries = own.ToList();
			own.Clear();
			foreach (var (key, value) in entries)
				own[key == name ? newName : key] = value;
			SongPatternReferences(file, name, newName);
		});
		Seal();
		Rebuild(swap: true);
		return null;
	}

	/// <summary>Deletes the song's own pattern <paramref name="name"/>, which nothing may name. One undoable step. Why it can't be, or null.</summary>
	public string? DeleteSongPattern(string name)
	{
		if (_editor is null || JsonNode.Parse(_editor.Text) is not JsonObject root || root["patterns"] is not JsonObject patterns || !patterns.ContainsKey(name))
			return $"The song has no pattern {name}.";
		if (SongPatternUses(root, name) is var uses and > 0)
			return $"{(uses == 1 ? "One place plays" : $"{uses} places play")} {name}: take it out of them first.";
		Seal();
		_editor.Edit(file =>
		{
			if (file["patterns"] is JsonObject own)
			{
				own.Remove(name);
				if (own.Count == 0)
					file.Remove("patterns");
			}
		});
		Seal();
		Rebuild(swap: true);
		return null;
	}

	/// <summary>
	/// Moves the song's own pattern <paramref name="name"/> out to the project's, at <c>Patterns/&lt;name&gt;.pattern.json</c>,
	/// for other songs to play: the places that name it keep the name, which then finds the project's. A list of pieces
	/// moves as a <c>sequence</c>, with every song pattern it names (the project's can't see the song's); its pieces must
	/// each be named, not written in, and not chosen by a variation, which is the song's. One undoable step. Why it can't
	/// be, or null.
	/// </summary>
	public string? MoveSongPatternToProject(string name)
	{
		if (_catalog.Root is not { } projectRoot)
			return "This song isn't in a project with a folder for patterns.";
		if (_editor is null || JsonNode.Parse(_editor.Text) is not JsonObject root || root["patterns"] is not JsonObject own || own[name] is not JsonObject)
			return $"The song has no pattern {name}.";
		// The pattern and every song pattern it names, each made a pattern file
		var moving = new List<(string Name, string Path, JObject File)>();
		string? problem = null;
		void Gather(string at, int depth)
		{
			if (problem is not null || moving.Any(m => m.Name == at))
				return;
			if (depth > Lunelle.Format.Resolver.MaxDepth)
			{
				problem = $"{name} names patterns too deep to move.";
				return;
			}
			var content = (JsonObject)own[at]!;
			if (EntryIds.IdProblem(at) is { } bad)
			{
				problem = $"{at}: {bad}: rename it first, with lowercase letters, digits and hyphens.";
				return;
			}
			var path = Path.Combine(projectRoot, "Patterns", at.Replace('/', Path.DirectorySeparatorChar) + ".pattern.json");
			if (Files.Exists(path))
			{
				problem = $"The project has a pattern {at} already.";
				return;
			}
			var kind = KindOfContent(content);
			var file = new JObject().Set("format", new JString("lunelle-pattern/1"));
			if (kind is "line" or "beat" or "strum")
			{
				file.Set("kind", new JString(kind)).Set("step", new JString(content[kind]!.GetValue<string>()));
				if (root["meter"]?.GetValue<string>() is { } meter)
					file.Set("meter", new JString(meter));
				foreach (var key in new[] { "rows", "notes", "overChords", "octave", "voicing", "spread" })
					if (content[key] is { } value)
						file.Set(key, JReader.Parse(value.ToJsonString()));
				moving.Add((at, path, file));
				return;
			}
			// A list of pieces, or another pattern transformed: a sequence of references
			JsonNode[] items = kind == "play" ? [.. ((JsonArray)content["play"]!).OfType<JsonNode>()] : kind == "pattern" ? [content] : [];
			if (items.Length == 0)
			{
				problem = $"{at} has nothing a pattern file can hold.";
				return;
			}
			var sequence = new JArray();
			var leaf = (string?)null;
			moving.Add((at, path, file));
			foreach (var item in items)
			{
				var reference = item is JsonValue v && v.TryGetValue<string>(out var named) ? named : (item as JsonObject)?["pattern"]?.GetValue<string>();
				if (reference is null)
				{
					problem = item is JsonObject { } chosen && chosen["variation"] is not null
						? $"{at} has a piece a variation chooses, which only a song can: it stays the song's."
						: $"{at} has a piece written in where it plays: make it a song pattern first (Make song pattern, in the roll).";
					return;
				}
				var entry = item is JsonObject obj ? (JObject)JReader.Parse(obj.ToJsonString()) : new JObject().Set("pattern", new JString(reference));
				sequence.Values.Add(entry);
				if (own[reference] is JsonObject)
				{
					Gather(reference, depth + 1);
					leaf ??= LeafKind(reference, depth + 1);
				}
				else
					leaf ??= PatternKind(reference) is { } found and not "sequence" ? found : null;
			}
			if (leaf is null)
			{
				problem = $"{at}: its pieces' kind can't be told.";
				return;
			}
			file.Set("kind", new JString(leaf));
			if (root["meter"]?.GetValue<string>() is { } m)
				file.Set("meter", new JString(m));
			file.Set("sequence", sequence);
		}
		// What kind of music a song pattern plays at the bottom of its references
		string? LeafKind(string at, int depth)
		{
			if (depth > Lunelle.Format.Resolver.MaxDepth || own[at] is not JsonObject content)
				return PatternKind(at) is { } found and not "sequence" ? found : null;
			var kind = KindOfContent(content);
			if (kind is "line" or "beat" or "strum")
				return kind;
			var first = kind == "play" ? content["play"]?[0] : content;
			var reference = first is JsonValue v && v.TryGetValue<string>(out var named) ? named : (first as JsonObject)?["pattern"]?.GetValue<string>();
			return reference is null ? null : LeafKind(reference, depth + 1);
		}
		Gather(name, 0);
		if (problem is not null)
			return problem;
		using (Document?.Transaction($"move pattern {name} to the project"))
		{
			foreach (var (_, path, file) in moving)
				Files.WriteText(path, JWriter.Write(file) + "\n");
			Seal();
			_editor.Edit(file =>
			{
				if (file["patterns"] is not JsonObject patterns)
					return;
				foreach (var (moved, _, _) in moving)
					patterns.Remove(moved);
				if (patterns.Count == 0)
					file.Remove("patterns");
			});
			_editor.Save();
		}
		var also = moving.Count > 1 ? $", with {string.Join(", ", moving.Skip(1).Select(m => m.Name))}," : "";
		ViewModel.BuildText = $"Moved the pattern {name}{also} to the project. The song plays it from there once the project is read again.";
		return null;
	}

	// The piece of a song's own pattern the roll shows: its part, and the path from the part to it through the pattern
	private (int Section, int Index, List<PieceStep> Path)? _rollPiece;

	// What the roll shows that is written where it plays, which can be made a song pattern: its part, the path to it (none
	// for the part's own notes), and a name to start from
	private (int Section, int Index, List<PieceStep> Path, string Name)? _rollNamable;

	/// <summary>
	/// Makes what the roll shows (a part's notes, or a piece of its <c>play</c> list or its lead-in written where it plays)
	/// one of the song's own patterns, named for where it was, which that place then plays by name: for other places to
	/// play too. A part's notes become its <c>play</c> list of one. One undoable step. Why it can't be, or null.
	/// </summary>
	public string? NameRollPiece()
	{
		if (_editor is null || _rollNamable is not { } namable || JsonNode.Parse(_editor.Text) is not JsonObject root)
			return "Open a part's notes, or a piece of one, in the roll.";
		var (section, index, path, stem) = namable;
		if (root["sections"]?[section]?["parts"]?[index] is not JsonObject whole || (path.Count == 0 ? whole : Follow(root, whole, path)) is not JsonObject content)
			return "This can't be made a pattern.";
		if (content["line"] is null && content["beat"] is null && content["strum"] is null && content["play"] is null)
			return "Only notes, hits, strums or a list of pieces can be made a pattern.";
		var name = FreeName(root, stem);
		Seal();
		_editor.Edit(file =>
		{
			if (file["sections"]?[section]?["parts"]?[index] is not JsonObject part)
				return;
			var own = file["patterns"] as JsonObject ?? [];
			file["patterns"] ??= own;
			if (path.Count == 0)
			{
				// The part's notes out to the pattern; the part plays it, keeping its track, name, condition and the rest
				var pattern = new JsonObject();
				foreach (var key in ContentKeys.Append("play"))
					if (part[key] is { } value)
					{
						pattern[key] = value.DeepClone();
						part.Remove(key);
					}
				own[name] = pattern;
				part["play"] = new JsonArray(JsonValue.Create(name));
				return;
			}
			if (Follow(file, part, path[..^1]) is not JsonObject holder)
				return;
			var slot = path[^1];
			JsonNode? Take(JsonNode? node)
			{
				own[name] = node?.DeepClone();
				return JsonValue.Create(name);
			}
			if (slot.Key is { } k)
				holder[k] = Take(holder[k]);
			else if (slot.Option >= 0 && holder["options"] is JsonArray options)
				options[slot.Option] = Take(options[slot.Option]);
			else if (holder["play"] is JsonArray items)
				items[slot.Item] = Take(items[slot.Item]);
		});
		Seal();
		Rebuild(swap: true);
		ViewModel.Notice = $"Made the song pattern {name}: rename it in the song's inspector.";
		return null;
	}

	// The first of `stem`, `stem-2`, … that neither the song's patterns nor the project's have, as a name a pattern can take
	private string FreeName(JsonObject root, string stem)
	{
		var slug = new string([.. stem.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')]);
		while (slug.Contains("--", StringComparison.Ordinal))
			slug = slug.Replace("--", "-", StringComparison.Ordinal);
		slug = slug.Trim('-');
		if (slug.Length == 0 || !char.IsAsciiLetter(slug[0]))
			slug = "piece-" + slug;
		var taken = (root["patterns"] as JsonObject)?.Select(p => p.Key).ToHashSet() ?? [];
		bool Free(string name) => !taken.Contains(name) && ViewModel.LibraryPatterns.All(p => p.Id != name);
		var found = slug;
		for (var n = 2; !Free(found); n++)
			found = $"{slug}-{n}";
		return found;
	}

	/// <summary>
	/// Makes the place the piece in the roll is played from (a <c>play</c> item, a variation's option, a lead-in) play a
	/// copy of its song pattern written there, its own to change; the pattern's other uses keep it. A place that repeats
	/// or transforms the pattern plays a copy of it under a new name instead, as it did. One undoable step. Why it can't
	/// be, or null.
	/// </summary>
	public string? MakePieceUnique()
	{
		if (_editor is null || _rollPiece is not { } piece)
			return "Open a piece of one of the song's own patterns in the roll.";
		var (section, index, path) = piece;
		var last = path.FindLastIndex(s => s.Pattern is not null);
		if (last < 1 || JsonNode.Parse(_editor.Text) is not JsonObject root
			|| root["sections"]?[section]?["parts"]?[index] is not JsonObject whole
			|| Follow(root, whole, path[..(last - 1)]) is not JsonObject holder)
			return "This piece isn't played from a place of its own.";
		var name = path[last].Pattern!;
		var slot = path[last - 1];
		var used = slot.Key is { } key ? holder[key] : slot.Option >= 0 ? holder["options"]?[slot.Option] : holder["play"]?[slot.Item];
		// A place that repeats or transforms it keeps doing so, over a copy of its own under a new name
		var renamed = used is JsonObject named && named.Count > 1 ? FreeName(root, name) : null;
		Seal();
		_editor.Edit(file =>
		{
			if (file["sections"]?[section]?["parts"]?[index] is not JsonObject part || Follow(file, part, path[..(last - 1)]) is not JsonObject at
				|| file["patterns"]?[name] is not JsonObject own)
				return;
			if (renamed is not null)
			{
				var patterns = (JsonObject)file["patterns"]!;
				patterns[renamed] = own.DeepClone();
				var place = slot.Key is { } key ? at[key] : slot.Option >= 0 ? at["options"]?[slot.Option] : at["play"]?[slot.Item];
				if (place is JsonObject repeated)
					repeated["pattern"] = renamed;
				return;
			}
			var copy = own.DeepClone();
			if (slot.Key is { } k)
				at[k] = copy;
			else if (slot.Option >= 0 && at["options"] is JsonArray options)
				options[slot.Option] = copy;
			else if (at["play"] is JsonArray items)
				items[slot.Item] = copy;
		});
		Seal();
		Rebuild(swap: true);
		return null;
	}

	// Each place in a song that names its own pattern `name` (a part's or an item's "pattern", a name in a "play",
	// "options" or "sequence" list, a fill or a lead-in given by name, in the sections and in the song's patterns), each
	// renamed to `renameTo` where it is given; how many there are
	private static int SongPatternReferences(JsonObject root, string name, string? renameTo = null)
	{
		var count = 0;
		// A name in a list or a key is replaced by what this returns, where it isn't null
		JsonNode? Visit(JsonNode? node)
		{
			switch (node)
			{
				case JsonValue value when value.TryGetValue<string>(out var text):
					if (text != name)
						return null;
					count++;
					return renameTo is null ? null : JsonValue.Create(renameTo);
				case JsonObject obj:
					if (obj["pattern"] is JsonValue p && p.TryGetValue<string>(out var named) && named == name)
					{
						count++;
						if (renameTo is not null)
							obj["pattern"] = renameTo;
					}
					foreach (var key in new[] { "play", "options", "sequence" })
						if (obj[key] is JsonArray list)
							for (var i = 0; i < list.Count; i++)
								if (Visit(list[i]) is { } renamed)
									list[i] = renamed;
					foreach (var key in new[] { "endWith", "leadIn" })
						if (Visit(obj[key]) is { } renamed)
							obj[key] = renamed;
					return null;
				default:
					return null;
			}
		}
		foreach (var section in root["sections"] as JsonArray ?? [])
			foreach (var part in section?["parts"] as JsonArray ?? [])
				Visit(part);
		foreach (var (_, entry) in root["patterns"] as JsonObject ?? [])
			Visit(entry);
		return count;
	}

	// How many places in the song play its own pattern `name`
	private static int SongPatternUses(JsonObject root, string name) => SongPatternReferences(root, name);
}
