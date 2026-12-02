using System.Text.Json.Nodes;

using BinaryVibrance.Lunelle.Music;

namespace BinaryVibrance.LunelleStudio;

// A track's note effects (Lunelle's synth.md, "noteEffects"): its doubles, echoes and humanise, in the order they run, as
// the inspector edits them. A track's own "humanise" is the first of them, unless its list places one; an edit writes it
// into the list, so the list is all there is
public sealed partial class Workbench
{
	/// <summary>
	/// A track's note effects as its song's file has them, in order: each a <c>"double"</c> (its <c>"copies"</c>, or an
	/// echo's <c>"time"</c>, <c>"repeats"</c>, <c>"fade"</c> and <c>"pan"</c>) or a <c>"humanise"</c>. A copy, to read;
	/// empty for a track without, or a song without a file.
	/// </summary>
	public JsonArray TrackNoteEffects(string track) =>
		_editor is not null && JsonNode.Parse(_editor.Text) is JsonObject root && TrackJson(root, track) is { } json
			? NoteEffectsOf(json)
			: [];

	/// <summary>
	/// Changes a track's note effects: <paramref name="change"/> edits the list (as <see cref="TrackNoteEffects"/> gives
	/// it), which is checked before it is written. Heard from the next note. Why it can't be, or null.
	/// </summary>
	public string? EditNoteEffects(string track, Action<JsonArray> change)
	{
		if (_editor is null || JsonNode.Parse(_editor.Text) is not JsonObject root || TrackJson(root, track) is not { } json)
			return "This song is code: its tracks' note effects are written there.";
		var effects = NoteEffectsOf(json);
		change(effects);
		if (NoteEffectsProblem(effects, track, root) is { } problem)
			return problem;
		EditSong(file =>
		{
			if (TrackJson(file, track) is not { } edited)
				return;
			edited.Remove("humanise");
			if (effects.Count == 0)
				edited.Remove("noteEffects");
			else
				edited["noteEffects"] = effects.DeepClone();
		});
		return null;
	}

	private static JsonObject? TrackJson(JsonObject root, string track) =>
		(root["tracks"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(t => t["name"]?.GetValue<string>() == track);

	// The list, with the track's own humanise first where the list doesn't place one
	private static JsonArray NoteEffectsOf(JsonObject track)
	{
		var effects = track["noteEffects"]?.DeepClone() as JsonArray ?? [];
		if (track["humanise"] is JsonObject humanise && !effects.Any(e => FxOf(e) == "humanise"))
			effects.Insert(0, new JsonObject
			{
				["fx"] = "humanise",
				["ms"] = humanise["ms"]?.DeepClone() ?? 0,
				["velocity"] = humanise["velocity"]?.DeepClone() ?? 0,
			});
		return effects;
	}

	private static string? FxOf(JsonNode? effect) => effect?["fx"] is JsonValue fx && fx.TryGetValue<string>(out var name) ? name : null;

	// What the song would refuse in a list of note effects: a time that isn't one, a double without copies, an echo's
	// repeats out of 1 to 16, two humanises, a copy to a track that isn't one or is this
	private static string? NoteEffectsProblem(JsonArray effects, string track, JsonObject root)
	{
		string? Time(JsonNode? node)
		{
			if (node is not JsonValue value || !value.TryGetValue<string>(out var text))
				return "A copy has a time: \"1/16\", \"1/8.\", \"1/8t\" or \"25ms\".";
			try
			{
				NoteTime.Parse(text);
				return null;
			}
			catch (FormatException e)
			{
				return e.Message;
			}
		}
		var tracks = (root["tracks"] as JsonArray ?? []).OfType<JsonObject>().Select(t => t["name"]?.GetValue<string>()).ToHashSet();
		if (effects.Count(e => FxOf(e) == "humanise") > 1)
			return "A track humanises once.";
		foreach (var effect in effects)
		{
			if (FxOf(effect) != "double")
				continue;
			if (effect!["repeats"] is { } repeats)
			{
				if (Time(effect["time"]) is { } bad)
					return bad;
				if (repeats.GetValue<int>() is < 1 or > 16)
					return "An echo repeats 1 to 16 times.";
				continue;
			}
			if (effect["copies"] is not JsonArray { Count: > 0 } copies)
				return "A double has at least one copy.";
			foreach (var copy in copies)
			{
				if (Time(copy?["time"]) is { } bad)
					return bad;
				if (copy?["to"]?.GetValue<string>() is { } to && (to == track || !tracks.Contains(to)))
					return to == track ? "A copy goes to another track, or stays on this one without \"to\"." : $"There is no track {to}.";
			}
		}
		return null;
	}
}
