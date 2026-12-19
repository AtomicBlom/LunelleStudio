using System.Globalization;
using System.Text.Json.Nodes;

using BinaryVibrance.Vysara;
using BinaryVibrance.Vysara.Controls;
using BinaryVibrance.Vysara.Input;
using BinaryVibrance.Vysara.RoutedEvents;

namespace BinaryVibrance.LunelleStudio.Views;

// A track's note effects in the inspector: each double, echo and humanise in the order they run, its settings edited where
// they are, moved up or down, taken out, and new ones added at the end
internal sealed partial class Inspector
{
	private Expander NoteEffectsGroup(TrackViewModel track)
	{
		var effects = track.NoteEffects;
		var problem = Problem();
		var rows = new List<UIElement>
		{
			Note("Copies of each note the track plays, and its looseness, run in order: each over what those before it made. Copies ring on past their part's end."),
		};

		// A change to the list: one that adds, moves or takes out shows the list again; one to a setting keeps what is
		// being typed in
		void Change(Action<JsonArray> change, bool redraw)
		{
			if (Track is not { } t)
				return;
			Say(problem, redraw ? t.EditNoteEffects(change) : Edit(() => t.EditNoteEffects(change)));
		}

		for (var i = 0; i < effects.Count; i++)
		{
			if (effects[i] is not JsonObject effect)
				continue;
			var at = i;
			var fx = effect["fx"]?.GetValue<string>();
			var isEcho = fx == "double" && effect["repeats"] is not null;
			var title = fx == "humanise" ? "Humanise" : isEcho ? "Echo" : fx == "double" ? "Double" : fx ?? "?";
			var card = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 2f, 0f, 8f) };
			var head = new Grid { Margin = new Thickness(0f, 0f, 0f, 4f) };
			head.ColumnDefinitions.Add(GridLength.Star);
			head.ColumnDefinitions.Add(GridLength.Auto);
			head.Children.Add(Small($"{i + 1}. {title}", Theme.Ink));
			var tools = new StackPanel { Orientation = Orientation.Horizontal };
			tools.Children.Add(TextTool("↑", "Run it earlier", at > 0, () => Change(list => Move(list, at, at - 1), true)));
			tools.Children.Add(TextTool("↓", "Run it later", at < effects.Count - 1, () => Change(list => Move(list, at, at + 1), true)));
			tools.Children.Add(TextTool("✕", "Take it out", true, () => Change(list => list.RemoveAt(at), true)));
			Grid.SetColumn(tools, 1);
			head.Children.Add(tools);
			card.Children.Add(head);

			JsonObject Effect(JsonArray list) => (JsonObject)list[at]!;
			switch (fx)
			{
				case "humanise":
					card.Children.Add(NumberField("Timing ms", effect["ms"], 0, 0, 50, 1, list => Effect(list), "ms", Change));
					card.Children.Add(NumberField("Velocity", effect["velocity"], 0, 0, 1, 0.01, list => Effect(list), "velocity", Change));
					break;
				case "double" when isEcho:
					card.Children.Add(TimeField(effect["time"], list => Effect(list), Change));
					card.Children.Add(NumberField("Repeats", effect["repeats"], 3, 1, 16, 1, list => Effect(list), "repeats", Change, whole: true));
					card.Children.Add(NumberField("Fade dB", effect["fade"], -6, -48, 0, 1, list => Effect(list), "fade", Change));
					card.Children.Add(PansField(effect["pan"] as JsonArray, list => Effect(list), Change));
					break;
				case "double":
					var copies = effect["copies"] as JsonArray ?? [];
					for (var j = 0; j < copies.Count; j++)
					{
						if (copies[j] is not JsonObject copy)
							continue;
						var c = j;
						JsonObject Copy(JsonArray list) => (JsonObject)((JsonArray)Effect(list)["copies"]!)[c]!;
						var copyHead = new Grid { Margin = new Thickness(8f, 2f, 0f, 2f) };
						copyHead.ColumnDefinitions.Add(GridLength.Star);
						copyHead.ColumnDefinitions.Add(GridLength.Auto);
						copyHead.Children.Add(Small($"Copy {j + 1}", Theme.Dim));
						var take = TextTool("✕", "Take this copy out", copies.Count > 1, () => Change(list => ((JsonArray)Effect(list)["copies"]!).RemoveAt(c), true));
						Grid.SetColumn(take, 1);
						copyHead.Children.Add(take);
						var fields = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(8f, 0f, 0f, 0f) };
						fields.Children.Add(TimeField(copy["time"], Copy, Change));
						fields.Children.Add(FollowingField(track, "Level dB", copy["level"], 0, -48, 12, 1, Copy, "level", Change));
						fields.Children.Add(NumberField("Velocity", copy["velocity"], 1, 0, 2, 0.05, Copy, "velocity", Change));
						fields.Children.Add(FollowingField(track, "Cents", copy["cents"], 0, -100, 100, 1, Copy, "cents", Change));
						fields.Children.Add(NumberField("Transpose", copy["transpose"], 0, -24, 24, 1, Copy, "transpose", Change, whole: true));
						fields.Children.Add(FollowingField(track, "Pan", copy["pan"], double.NaN, -1, 1, 0.1, Copy, "pan", Change));
						fields.Children.Add(ToField(track, copy["to"]?.GetValue<string>(), Copy, Change));
						card.Children.Add(copyHead);
						card.Children.Add(fields);
					}
					var add = SmallButton("Add copy", "Another copy of each note, a sixteenth later");
					add.Click += (_, _) => Change(list => ((JsonArray)Effect(list)["copies"]!).Add((JsonNode)new JsonObject { ["time"] = "1/16" }), true);
					add.Margin = new Thickness(8f, 0f, 0f, 0f);
					card.Children.Add(add);
					break;
			}
			rows.Add(card);
		}

		var adds = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 2f, 0f, 4f) };
		var addDouble = SmallButton("+ Double", "A copy of each note a 64th later, a few cents sharp, on the left: a doubled part");
		addDouble.Click += (_, _) => Change(list => list.Add((JsonNode)new JsonObject
		{
			["fx"] = "double",
			["copies"] = new JsonArray(new JsonObject { ["time"] = "1/64", ["cents"] = 4, ["pan"] = -0.6 }),
		}), true);
		var addEcho = SmallButton("+ Echo", "Three repeats an eighth apart, each 6 dB quieter, bouncing left and right");
		addEcho.Click += (_, _) => Change(list => list.Add((JsonNode)new JsonObject
		{
			["fx"] = "double",
			["time"] = "1/8",
			["repeats"] = 3,
			["fade"] = -6,
			["pan"] = new JsonArray(-0.6, 0.6),
		}), true);
		var addHumanise = SmallButton("+ Humanise", "A player's looseness in timing and velocity; first, copies echo it exactly, after a double each copy is loosened on its own");
		addHumanise.IsEnabled = !effects.Any(e => e?["fx"]?.GetValue<string>() == "humanise");
		addHumanise.Click += (_, _) => Change(list => list.Add((JsonNode)new JsonObject { ["fx"] = "humanise", ["ms"] = 6, ["velocity"] = 0.1 }), true);
		adds.Children.Add(addDouble);
		adds.Children.Add(addEcho);
		adds.Children.Add(addHumanise);
		rows.Add(adds);
		rows.Add(problem);
		return Group("Note effects", effects.Count > 0, [.. rows]);
	}

	private static void Move(JsonArray list, int from, int to)
	{
		var item = list[from];
		list.RemoveAt(from);
		list.Insert(to, item);
	}

	private static Button TextTool(string text, string tip, bool enabled, Action act)
	{
		var button = new Button { Content = new TextBlock { Text = text, FontSize = 11f }, Padding = new Thickness(6f, 1f, 6f, 2f), Margin = new Thickness(2f, 0f, 0f, 0f), IsEnabled = enabled };
		ToolTipService.SetToolTip(button, tip);
		button.Click += (_, _) => act();
		return button;
	}

	private static Button SmallButton(string text, string tip)
	{
		var button = new Button { Content = new TextBlock { Text = text, FontSize = 12f }, Padding = new Thickness(8f, 2f, 8f, 3f), Margin = new Thickness(0f, 0f, 6f, 0f), HorizontalAlignment = HorizontalAlignment.Left };
		ToolTipService.SetToolTip(button, tip);
		return button;
	}

	// A setting that is a number: edited in a box (empty, where `fallback` is NaN, takes the key out), or shown as the cue
	// it follows, which the song's file changes
	private static Grid NumberField(string label, JsonNode? value, double fallback, double min, double max, double step,
		Func<JsonArray, JsonObject> at, string key, Action<Action<JsonArray>, bool> change, bool whole = false)
	{
		if (value is JsonObject follows)
			return Field(label, Small($"follows {follows["follow"]} ({follows["from"]} to {follows["to"]})", Theme.Dim));
		var box = new NumberBox
		{
			Minimum = min,
			Maximum = max,
			SmallChange = step,
			LargeChange = step * 10,
			Value = value is JsonValue v && v.TryGetValue<double>(out var number) ? number : fallback,
			SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
			HorizontalAlignment = HorizontalAlignment.Stretch,
		};
		box.ValueChanged += (_, _) =>
		{
			var next = box.Value;
			change(list =>
			{
				var target = at(list);
				if (double.IsNaN(next))
					target.Remove(key);
				else if (whole)
					target[key] = (int)Math.Round(next);
				else
					target[key] = Math.Round(next, 3);
			}, false);
		};
		return Field(label, box);
	}

	// A copy's setting that can follow a level cue: a number as NumberField has it, or the cue it follows and the number
	// at the cue's 0 and its 1. Choosing "fixed" or a cue changes which, keeping the number it was
	private static StackPanel FollowingField(TrackViewModel track, string label, JsonNode? value, double fallback, double min, double max, double step,
		Func<JsonArray, JsonObject> at, string key, Action<Action<JsonArray>, bool> change)
	{
		var cues = track.LevelCues;
		var follows = value as JsonObject;
		var cue = follows?["follow"]?.GetValue<string>();
		double Number(JsonNode? node, double otherwise) => node is JsonValue v && v.TryGetValue<double>(out var n) ? n : otherwise;
		var panel = new StackPanel { Orientation = Orientation.Vertical };
		var mode = new ComboBox
		{
			ItemsSource = new List<object?> { "fixed" }.Concat(cues.Select(c => $"follows {c}")).ToList(),
			SelectedIndex = cue is null ? 0 : IndexOf(cues, cue) + 1,
			HorizontalAlignment = HorizontalAlignment.Stretch,
		};
		var shownChoice = mode.SelectedIndex;
		ToolTipService.SetToolTip(mode, $"Fixed, or following a cue: its {label.ToLowerInvariant()} moves from one number at the cue's 0 to another at its 1, as the cue moves");
		mode.SelectionChanged += (_, _) =>
		{
			var picked = mode.SelectedIndex;
			if (picked < 0 || picked == shownChoice)
				return;
			var from = follows is not null ? Number(follows["from"], 0) : Number(value, double.IsNaN(fallback) ? 0 : fallback);
			var to = follows is not null ? Number(follows["to"], from) : from;
			change(list =>
			{
				if (picked == 0)
					at(list)[key] = Math.Round(from, 3);
				else
					at(list)[key] = new JsonObject { ["follow"] = cues[picked - 1], ["from"] = Math.Round(from, 3), ["to"] = Math.Round(to, 3) };
			}, true);
		};
		if (cues.Count > 0)
			panel.Children.Add(Field(label, mode));
		if (follows is null)
		{
			// Fixed: the number, under the choice (or alone where there are no cues to follow)
			var number = NumberField(cues.Count > 0 ? "" : label, value, fallback, min, max, step, at, key, change);
			panel.Children.Add(number);
			return panel;
		}
		JsonObject Follows(JsonArray list) => (JsonObject)at(list)[key]!;
		panel.Children.Add(NumberField("at 0", follows["from"], 0, min, max, step, Follows, "from", change));
		panel.Children.Add(NumberField("at 1", follows["to"], 0, min, max, step, Follows, "to", change));
		return panel;
	}

	// A copy's or an echo's time, taken on Enter or leaving the box: "1/16", "1/8.", "1/8t", "25ms"
	private static Grid TimeField(JsonNode? value, Func<JsonArray, JsonObject> at, Action<Action<JsonArray>, bool> change)
	{
		var shown = value?.GetValue<string>() ?? "";
		var box = new TextBox { Text = shown };
		ToolTipService.SetToolTip(box, "How long after its note: a division of a note (1/16, 1/8. dotted, 1/8t a triplet), which follows the tempo, or a time (25ms, 0.1s). Enter to take it.");
		void Take()
		{
			if (box.Text.Trim() == shown)
				return;
			shown = box.Text.Trim();
			var text = shown;
			change(list => at(list)["time"] = text, false);
		}
		box.AddHandler(KeyDownEvent, (_, e) =>
		{
			if (e is KeyRoutedEventArgs { Key: VirtualKey.Enter })
				Take();
		});
		box.LostFocus += (_, _) => Take();
		return Field("Time", box);
	}

	// An echo's pans, in turn: "-0.6, 0.6"; empty leaves each where its note is
	private static Grid PansField(JsonArray? value, Func<JsonArray, JsonObject> at, Action<Action<JsonArray>, bool> change)
	{
		var shown = value is null ? "" : string.Join(", ", value.Select(p => p?.GetValue<double>().ToString(CultureInfo.InvariantCulture)));
		var box = new TextBox { Text = shown };
		ToolTipService.SetToolTip(box, "Where each repeat sits in turn, -1 left to 1 right: \"-0.6, 0.6\" bounces. Empty keeps each where its note is. Enter to take it.");
		void Take()
		{
			if (box.Text.Trim() == shown)
				return;
			shown = box.Text.Trim();
			var pans = new JsonArray();
			foreach (var part in shown.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
				if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var pan))
					pans.Add((JsonNode)Math.Clamp(pan, -1d, 1d));
			change(list =>
			{
				if (pans.Count == 0)
					at(list).Remove("pan");
				else
					at(list)["pan"] = pans.DeepClone();
			}, false);
		}
		box.AddHandler(KeyDownEvent, (_, e) =>
		{
			if (e is KeyRoutedEventArgs { Key: VirtualKey.Enter })
				Take();
		});
		box.LostFocus += (_, _) => Take();
		return Field("Pans", box);
	}

	// Which track plays a copy: this one, or another of the song's, on its patch and through its effects
	private static Grid ToField(TrackViewModel track, string? to, Func<JsonArray, JsonObject> at, Action<Action<JsonArray>, bool> change)
	{
		var others = track.OtherTracks;
		var choice = new ComboBox
		{
			ItemsSource = new List<object?> { "this track" }.Concat(others).ToList(),
			SelectedIndex = to is null ? 0 : IndexOf(others, to) + 1,
			HorizontalAlignment = HorizontalAlignment.Stretch,
		};
		ToolTipService.SetToolTip(choice, "The track that plays the copy: this one, or another on its own patch, level and effects");
		choice.SelectionChanged += (_, _) =>
		{
			var picked = choice.SelectedIndex;
			if (picked < 0)
				return;
			change(list =>
			{
				if (picked == 0)
					at(list).Remove("to");
				else
					at(list)["to"] = others[picked - 1];
			}, false);
		};
		return Field("Played by", choice);
	}
}
