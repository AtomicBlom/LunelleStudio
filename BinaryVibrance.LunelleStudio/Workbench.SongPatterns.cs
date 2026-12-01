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
	/// for other songs to play: the places that name it keep the name, which then finds the project's. A line, a beat or a
	/// strum only. One undoable step. Why it can't be, or null.
	/// </summary>
	public string? MoveSongPatternToProject(string name)
	{
		if (_catalog.Root is not { } projectRoot)
			return "This song isn't in a project with a folder for patterns.";
		if (_editor is null || JsonNode.Parse(_editor.Text) is not JsonObject root || root["patterns"]?[name] is not JsonObject content)
			return $"The song has no pattern {name}.";
		var kind = KindOfContent(content);
		if (kind is not ("line" or "beat" or "strum"))
			return $"{name} is a list of pieces or another pattern transformed: only a line, a beat or a strum moves to the project.";
		if (EntryIds.IdProblem(name) is { } bad)
			return $"{bad}: rename it first, with lowercase letters, digits and hyphens.";
		var path = Path.Combine(projectRoot, "Patterns", name.Replace('/', Path.DirectorySeparatorChar) + ".pattern.json");
		if (Files.Exists(path))
			return $"The project has a pattern {name} already.";
		var pattern = new JObject()
			.Set("format", new JString("lunelle-pattern/1"))
			.Set("kind", new JString(kind))
			.Set("step", new JString(content[kind]!.GetValue<string>()));
		if (root["meter"]?.GetValue<string>() is { } meter)
			pattern.Set("meter", new JString(meter));
		foreach (var key in new[] { "rows", "notes", "overChords", "octave", "voicing", "spread" })
			if (content[key] is { } value)
				pattern.Set(key, JReader.Parse(value.ToJsonString()));
		using (Document?.Transaction($"move pattern {name} to the project"))
		{
			Files.WriteText(path, JWriter.Write(pattern) + "\n");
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
			_editor.Save();
		}
		ViewModel.BuildText = $"Moved the pattern {name} to the project. The song plays it from there once the project is read again.";
		return null;
	}

	// The piece of a song's own pattern the roll shows: its part, and the path from the part to it through the pattern
	private (int Section, int Index, List<PieceStep> Path)? _rollPiece;

	/// <summary>
	/// Makes the place the piece in the roll is played from (a <c>play</c> item, a variation's option, a lead-in) play a
	/// copy of its song pattern written there, its own to change; the pattern's other uses keep it. One undoable step. Why
	/// it can't be, or null.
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
		if (used is JsonObject named && named.Count > 1)
			return $"This place plays {name} repeated or transformed, so it can't hold a copy of it: write the copy in by hand.";
		Seal();
		_editor.Edit(file =>
		{
			if (file["sections"]?[section]?["parts"]?[index] is not JsonObject part || Follow(file, part, path[..(last - 1)]) is not JsonObject at
				|| file["patterns"]?[name] is not JsonObject own)
				return;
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
