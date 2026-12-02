using System.ComponentModel;
using BinaryVibrance.Lunelle.Music;
using BinaryVibrance.Vysara;
using BinaryVibrance.Vysara.Controls;
using BinaryVibrance.Vysara.Controls.Primitives;
using BinaryVibrance.Vysara.Input;
using BinaryVibrance.Vysara.RoutedEvents;

namespace BinaryVibrance.LunelleStudio.Views;

/// <summary>
/// Where a track's lane crosses a section: each part it plays there as a clip, and the column tinted while its section
/// plays. A clip's row is a lamp lit while it plays, its name, its "plays when" chip (a gauge of the level it waits for,
/// the options it plays on, or held on or off), which opens the plays-when editor, and ⋯ for its menu (right-click opens
/// it too); under the row its passes across the section. A press anywhere on a clip chooses it; on its passes, it chooses
/// that bar of it, or its fill, for the roll; a press on the lane's empty ground chooses the track. A cell with no parts
/// has a slot to add the track's first part there. Nothing appears on hover; the bar under the pointer is outlined.
/// </summary>
internal sealed class LaneCell : ContentControl
{
	// The parts' clips sit this far in from the cell's edges
	internal const float Inset = 6f;
	private const float RowHeight = 22f;

	private static BinaryVibrance.Vysara.Media.SolidColorBrush Hover => Theme.Hover;

	private readonly Border _ground = new();

	// The parts' clips as built, to find the one a drop is over
	private readonly List<(Border Clip, PlacementViewModel Part)> _clips = [];

	public LaneCell()
	{
		IsTabStop = false;
		// The lane's spare ground is the track's: a press there chooses it
		_ground.AddHandler(PointerPressedEvent, (_, e) =>
		{
			if (e is PointerRoutedEventArgs p && p.Pointer.Buttons.HasFlag(PointerButtons.Left) && Track is { } track)
				track.Inspect();
		});
	}

	public TrackViewModel? Track { get; set { field = value; Build(); } }

	public LaneCellViewModel? Cell
	{
		get;
		set
		{
			if (field is not null)
				field.PropertyChanged -= OnChanged;
			field = value;
			if (value is not null)
				value.PropertyChanged += OnChanged;
			Build();
		}
	}

	private void OnChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(LaneCellViewModel.IsCurrent) && Cell is { } cell)
			_ground.Background = Display.Column(cell.IsCurrent);
	}

	private void Build()
	{
		if (Track is not { } track || Cell is not { } cell)
		{
			Content = null;
			return;
		}
		Width = cell.Width;
		Height = track.Height;
		var column = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(Inset, Inset, Inset, 0f), VerticalAlignment = VerticalAlignment.Top };
		_clips.Clear();
		foreach (var part in cell.Placements)
		{
			var clip = PartClip(part, cell.Width - 2f * Inset);
			_clips.Add((clip, part));
			column.Children.Add(clip);
		}
		// The lead-ins into the next section, under the parts, over this section's last bar
		foreach (var lead in cell.LeadIns)
			column.Children.Add(LeadInClip(lead, cell.Bars, cell.Width - 2f * Inset));
		_ground.Background = Display.Column(cell.IsCurrent);
		_ground.BorderBrush = Theme.Line;
		_ground.BorderThickness = new Thickness(1f, 0f, 0f, 1f);
		ToolTipService.SetToolTip(_ground, $"{track.Name}: click to edit the track");
		var grid = new Grid();
		grid.Children.Add(_ground);
		grid.Children.Add(column);
		// Parts are added only to a song with a file to write them to
		if (track.CanEdit && cell.Placements.Count == 0)
			grid.Children.Add(AddSlot(track, cell.Section));
		Content = grid;
	}

	/// <summary>
	/// What a drop at a point (in an element's space) would land on in this cell: its track and section, and the part
	/// under the point, or none for the lane's ground; null off the cell.
	/// </summary>
	internal (TrackViewModel Track, int Section, PlacementViewModel? Part)? DropAt(Func<UIElement, System.Numerics.Vector2> at)
	{
		if (Track is not { } track || Cell is not { } cell || !Inside(this, at(this)))
			return null;
		foreach (var (clip, part) in _clips)
			if (Inside(clip, at(clip)))
				return (track, cell.Section, part);
		return (track, cell.Section, null);
	}

	private static bool Inside(FrameworkElement element, System.Numerics.Vector2 point) =>
		point.X >= 0f && point.Y >= 0f && point.X < element.LayoutRect.Width && point.Y < element.LayoutRect.Height;

	/// <summary>
	/// Shows a drag over the cell: the part it would land on, or its ground, lit in the accent where it fits and in the
	/// error's tint where it doesn't; <paramref name="over"/> false shows it as it was.
	/// </summary>
	internal void ShowDrop(bool over, PlacementViewModel? onto, bool fits)
	{
		var tint = fits ? Theme.AccentSoft : Theme.ErrorSoft;
		_ground.Background = over && onto is null ? tint : Display.Column(Cell?.IsCurrent ?? false);
		foreach (var (clip, part) in _clips)
			clip.Background = over && part == onto ? tint : part.IsSelected ? Theme.AccentSoft : Theme.Clear;
	}

	// In an empty cell: a slot that adds the track's first part in the section
	private static Button AddSlot(TrackViewModel track, int section)
	{
		var content = new StackPanel { Orientation = Orientation.Horizontal };
		content.Children.Add(Glyphs.Plus(10f, Theme.Faint));
		content.Children.Add(new TextBlock { Text = "Add part", FontSize = 11.5f, Foreground = Theme.Faint, Margin = new Thickness(6f, 0f, 0f, 0f) });
		var add = new Button
		{
			Content = content,
			Padding = new Thickness(10f, 4f, 12f, 5f),
			Margin = new Thickness(Inset, 18f, Inset, 0f),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Background = Theme.Clear,
			BorderBrush = Theme.Line,
			BorderThickness = new Thickness(1f),
		};
		ToolTipService.SetToolTip(add, Tip(track));
		add.Click += (_, _) => Ask(track, add, kind => track.AddPart(section, kind, 0));
		return add;
	}

	private static string Tip(TrackViewModel track) => track.IsKit
		? $"Add a beat for {track.Name} here"
		: $"Add a part for {track.Name} here: a melody, a bass line, chords or a strum";

	// What kind of part to add, asked at the anchor: a kit's track has only beats, so it adds one at once
	private static void Ask(TrackViewModel track, FrameworkElement anchor, Action<NewPartKind> add) => Ask(track.IsKit, anchor, add);

	private static void Ask(bool isKit, FrameworkElement anchor, Action<NewPartKind> add)
	{
		if (isKit)
		{
			add(NewPartKind.Melody);
			return;
		}
		var kinds = new MenuFlyout();
		foreach (var (text, kind) in new[] { ("Melody", NewPartKind.Melody), ("Bass line (follows chords)", NewPartKind.Bass), ("Chords (block chords, as on keys)", NewPartKind.Chords), ("Strum (chords, as on a guitar)", NewPartKind.Strum) })
		{
			var item = new MenuFlyoutItem { Text = text };
			item.Click += (_, _) => add(kind);
			kinds.Items.Add(item);
		}
		kinds.ShowAt(anchor);
	}

	// A part: its row (lamp, name, plays-when chip, ⋯) over its passes; pressed anywhere it is chosen, on a bar of its
	// passes at that bar
	private static Border PartClip(PlacementViewModel part, float width)
	{
		var row = new Grid { Height = RowHeight, Margin = new Thickness(0f, 0f, 0f, 3f) };
		row.ColumnDefinitions.Add(GridLength.Pixels(14f));
		row.ColumnDefinitions.Add(GridLength.Star);
		row.ColumnDefinitions.Add(GridLength.Auto);
		row.ColumnDefinitions.Add(GridLength.Auto);

		var lamp = new BinaryVibrance.Vysara.Shapes.Ellipse { Width = 7f, Height = 7f, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Fill = Lamp(part.IsActive) };
		ToolTipService.SetToolTip(lamp, "Lit while it plays");
		row.Children.Add(lamp);

		var name = new TextBlock { Text = part.Title, FontSize = 12f, Foreground = Theme.Ink, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3f, 0f, 4f, 1f) };
		Grid.SetColumn(name, 1);
		row.Children.Add(name);

		var chip = new Button { Padding = new Thickness(6f, 1f, 6f, 2f), Margin = new Thickness(0f, 0f, 2f, 0f), VerticalAlignment = VerticalAlignment.Center, MaxWidth = width * 0.42f };
		ShowChip(chip, part);
		chip.Click += (_, _) => OpenPlaysWhen(chip, part);
		Grid.SetColumn(chip, 2);
		row.Children.Add(chip);

		var more = new Button { Content = Glyphs.More(14f, Theme.Dim), Padding = new Thickness(5f, 4f, 5f, 4f), VerticalAlignment = VerticalAlignment.Center, Background = Theme.Clear };
		ToolTipService.SetToolTip(more, "More: add a part, a fill, a lead-in, duplicate, rename, delete");
		Grid.SetColumn(more, 3);
		row.Children.Add(more);

		// The passes, with the bar under the pointer outlined and the bar chosen edged in the accent
		var passes = new LanePasses { DrawWidth = width, Part = part };
		var marks = new Canvas { Width = width, Height = LanePasses.DrawnHeight, IsHitTestVisible = false };
		var hover = Mark(Theme.LineStrong, 1f);
		var chosen = Mark(Theme.Accent, 1.5f);
		marks.Children.Add(hover);
		marks.Children.Add(chosen);
		var strip = new Grid { Width = width, Height = LanePasses.DrawnHeight };
		strip.Children.Add(passes);
		strip.Children.Add(marks);
		// A bar's span on the passes, where the ruler has it (LanePasses.Across)
		var bars = Math.Max(1, part.Bars);
		void Place(Border mark, int bar)
		{
			mark.Visibility = bar < 0 ? Visibility.Collapsed : Visibility.Visible;
			if (bar < 0)
				return;
			var left = LanePasses.Across((float)bar / bars, width);
			mark.Width = MathF.Max(2f, LanePasses.Across((float)(bar + 1) / bars, width) - left);
			Canvas.SetLeft(mark, left);
		}
		Place(hover, -1);
		Place(chosen, part.IsSelected ? part.ChosenBar : -1);

		var column = new StackPanel { Orientation = Orientation.Vertical };
		column.Children.Add(row);
		column.Children.Add(strip);
		// Its track's hue along its top, in a theme that edges parts, over it rather than above it, so nothing moves
		var face = new Grid();
		face.Children.Add(column);
		face.Children.Add(new Border
		{
			Height = 2f,
			VerticalAlignment = VerticalAlignment.Top,
			CornerRadius = new CornerRadius(2f, 2f, 0f, 0f),
			Background = Theme.PartEdge(part.TrackIndex),
			IsHitTestVisible = false,
		});
		var clip = new Border
		{
			Height = ArrangeLayout.ClipHeight,
			CornerRadius = new CornerRadius(5f),
			Background = part.IsSelected ? Theme.AccentSoft : Theme.Clear,
			Child = face,
		};
		var tip = $"{part.Title}: click to edit it, or a bar of it to open the roll there. Right-click for more.";
		ToolTipService.SetToolTip(clip, tip);
		var menu = Menu(part, more, name);
		more.Click += (_, _) => menu.ShowAt(more);
		clip.ContextFlyout = menu;

		// The bar of the section under a point on the passes, or -1 off them
		int BarAt(RoutedEventArgs e)
		{
			if (e is not PointerRoutedEventArgs p || part.Bars <= 0)
				return -1;
			var at = p.GetCurrentPoint(strip).Position;
			return at.Y < 0f || at.Y > LanePasses.DrawnHeight || at.X < 0f || at.X >= width ? -1 : Math.Clamp((int)(LanePasses.ShareAt(at.X, width) * part.Bars), 0, part.Bars - 1);
		}
		var hovering = false;
		long lastPress = 0;
		clip.AddHandler(PointerPressedEvent, (_, e) =>
		{
			if (e is not PointerRoutedEventArgs p || !p.Pointer.Buttons.HasFlag(PointerButtons.Left))
				return;
			var now = Environment.TickCount64;
			var twice = now - lastPress < 400;
			lastPress = now;
			var bar = BarAt(e);
			if (bar >= 0)
				part.SelectBar(bar);
			else if (twice && part.CanEdit)
				Rename(part, name);
			else
				part.Select();
			e.Handled = true;
		});
		clip.AddHandler(PointerMovedEvent, (_, e) =>
		{
			var bar = BarAt(e);
			Place(hover, bar);
			ToolTipService.SetToolTip(clip, bar < 0 ? tip : part.HasFill && bar == part.Bars - 1 ? "The fill: click to edit it in the roll" : $"Bar {bar + 1}: click to edit the part from here");
		}, handledEventsToo: true);
		clip.PointerEntered += (_, _) =>
		{
			hovering = true;
			if (!part.IsSelected)
				clip.Background = Hover;
		};
		clip.PointerExited += (_, _) =>
		{
			hovering = false;
			Place(hover, -1);
			clip.Background = part.IsSelected ? Theme.AccentSoft : Theme.Clear;
		};

		part.PropertyChanged += (_, e) =>
		{
			switch (e.PropertyName)
			{
				case nameof(PlacementViewModel.IsActive):
					lamp.Fill = Lamp(part.IsActive);
					break;
				case nameof(PlacementViewModel.ConditionMet) or nameof(PlacementViewModel.LevelNow) or nameof(PlacementViewModel.State):
					ShowChip(chip, part);
					break;
				case nameof(PlacementViewModel.IsSelected) or nameof(PlacementViewModel.ChosenBar):
					clip.Background = part.IsSelected ? Theme.AccentSoft : hovering ? Hover : Theme.Clear;
					Place(chosen, part.IsSelected ? part.ChosenBar : -1);
					break;
			}
		};
		return clip;
	}

	private static BinaryVibrance.Vysara.Media.SolidColorBrush Lamp(bool on) => on ? Theme.Lamp : Theme.Off;

	private static readonly BinaryVibrance.Vysara.Media.DoubleCollection Dots = [3, 2];

	// A part's lead-in, in the section before the part's: a dotted bar over that section's last bar, ending on the bar line
	// into the part's, its notes in the track's hue, lit while it plays. Pressed, it opens in the roll; its menu edits or
	// removes it
	private static Border LeadInClip(PlacementViewModel part, int bars, float width)
	{
		bars = Math.Max(1, bars);
		var left = LanePasses.Across((float)(bars - 1) / bars, width);
		var barWidth = MathF.Max(8f, width - left);

		var label = new TextBlock
		{
			Text = $"{part.Title} · lead-in → {part.SectionName}" + (part.LeadInVaries ? $" · {part.When}" : ""),
			FontSize = 11f,
			Foreground = Theme.Dim,
			TextTrimming = TextTrimming.CharacterEllipsis,
			HorizontalAlignment = HorizontalAlignment.Right,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(0f, 0f, 2f, 1f),
		};
		var row = new Grid { Height = RowHeight, Margin = new Thickness(0f, 0f, 0f, 3f) };
		row.Children.Add(label);

		var strip = new Canvas { Width = width, Height = LanePasses.DrawnHeight };
		var ground = new Border { Width = barWidth, Height = LanePasses.DrawnHeight, CornerRadius = new CornerRadius(3f), Background = Theme.Clear };
		Canvas.SetLeft(ground, left);
		strip.Children.Add(ground);
		const float NoteInset = 3f;
		var ticks = Math.Max(1, part.TicksPerBar);
		var rowHeight = (LanePasses.DrawnHeight - 2f * NoteInset) / Math.Max(1, part.Rows);
		var hue = Theme.TrackHue(part.TrackIndex);
		foreach (var note in part.LeadInNotes)
		{
			var x = left + barWidth * Math.Clamp(note.Tick, 0, ticks) / ticks;
			var bar = new Border
			{
				Width = MathF.Max(1.5f, MathF.Min(barWidth * note.Length / ticks - 0.5f, left + barWidth - 1f - x)),
				Height = MathF.Max(1.5f, rowHeight - 1f),
				Background = hue,
				Opacity = 0.35f + 0.65f * note.Velocity,
				CornerRadius = new CornerRadius(1f),
			};
			Canvas.SetLeft(bar, x);
			Canvas.SetTop(bar, NoteInset + Math.Max(0, note.Row) * rowHeight);
			strip.Children.Add(bar);
		}
		var outline = new BinaryVibrance.Vysara.Shapes.Rectangle
		{
			Width = barWidth,
			Height = LanePasses.DrawnHeight,
			RadiusX = 3f,
			RadiusY = 3f,
			StrokeThickness = 1f,
			StrokeDashArray = Dots,
			IsHitTestVisible = false,
		};
		Canvas.SetLeft(outline, left);
		strip.Children.Add(outline);
		var playhead = new Border { Width = 2f, Height = LanePasses.DrawnHeight, Background = Theme.Playhead, IsHitTestVisible = false };
		strip.Children.Add(playhead);

		void Show()
		{
			var lit = part.LeadInTick >= 0;
			ground.Background = lit ? Theme.TrackHueSoft(part.TrackIndex) : part.IsLeadInChosen ? Theme.AccentSoft : Theme.Clear;
			outline.Stroke = part.IsLeadInChosen ? Theme.Accent : Theme.LineStrong;
			playhead.Visibility = lit ? Visibility.Visible : Visibility.Collapsed;
			if (lit)
				Canvas.SetLeft(playhead, left + barWidth * part.LeadInTick / ticks);
			strip.Opacity = part.ConditionMet ? 1f : 0.4f;
		}
		Show();

		var column = new StackPanel { Orientation = Orientation.Vertical };
		column.Children.Add(row);
		column.Children.Add(strip);
		var clip = new Border { Height = ArrangeLayout.ClipHeight, CornerRadius = new CornerRadius(5f), Background = Theme.Clear, Child = column };
		ToolTipService.SetToolTip(clip, $"{part.Title}'s lead-in, played on the way into {part.SectionName}: click to edit it in the roll. Right-click for more.");

		var menu = new MenuFlyout();
		var edit = new MenuFlyoutItem { Text = "Edit lead-in" };
		edit.Click += (_, _) => part.SelectLeadIn();
		menu.Items.Add(edit);
		var remove = new MenuFlyoutItem { Text = "Remove lead-in", IsEnabled = part.CanEdit && part.IsData };
		remove.Click += (_, _) => part.RemoveLeadIn();
		menu.Items.Add(remove);
		clip.ContextFlyout = menu;

		clip.AddHandler(PointerPressedEvent, (_, e) =>
		{
			if (e is not PointerRoutedEventArgs p || !p.Pointer.Buttons.HasFlag(PointerButtons.Left))
				return;
			part.SelectLeadIn();
			e.Handled = true;
		});
		clip.PointerEntered += (_, _) => clip.Background = Hover;
		clip.PointerExited += (_, _) => clip.Background = Theme.Clear;
		part.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName is nameof(PlacementViewModel.LeadInTick) or nameof(PlacementViewModel.IsLeadInChosen) or nameof(PlacementViewModel.ConditionMet))
				Show();
		};
		return clip;
	}

	private static Border Mark(BinaryVibrance.Vysara.Media.Brush brush, float thickness) => new()
	{
		Height = LanePasses.DrawnHeight,
		CornerRadius = new CornerRadius(3f),
		BorderBrush = brush,
		BorderThickness = new Thickness(thickness),
		IsHitTestVisible = false,
	};

	// The chip: held on or off; "always" in dim ink; a gauge of the level it waits for and the level; the options it plays on;
	// the pass; "if…" for a condition only text can hold. A "+" says there is more to it than it shows.
	private static void ShowChip(Button chip, PlacementViewModel part)
	{
		var shape = part.Shape;
		var met = part.ConditionMet;
		var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
		var ink = met ? Theme.Ink : Theme.Dim;
		chip.Background = Theme.Sunk;
		string tip;
		switch (part.State)
		{
			case PlacementState.On:
				content.Children.Add(ChipText("ON", Theme.AccentInk));
				chip.Background = Theme.Accent;
				tip = "Held on while you listen (not saved). Click to change.";
				break;
			case PlacementState.Off:
				content.Children.Add(ChipText("OFF", Theme.Error));
				chip.Background = Theme.ErrorSoft;
				tip = "Held off while you listen (not saved). Click to change.";
				break;
			default:
				var more = shape is { Count: > 1 } ? "+" : "";
				switch (shape?.First)
				{
					case null when shape is not null:
						content.Children.Add(ChipText("always", Theme.Dim));
						break;
					case null:
						content.Children.Add(ChipText("if…", ink));
						break;
					case LevelClause level:
						content.Children.Add(Gauge(level, part.LevelNow, met));
						content.Children.Add(ChipText(level.Rule switch
						{
							LevelRule.Above => "≥" + ConditionShape.Short(level.From),
							LevelRule.Below => "≤" + ConditionShape.Short(level.To),
							_ => $"{ConditionShape.Short(level.From)}–{ConditionShape.Short(level.To)}",
						} + more, ink));
						break;
					case ChoiceClause choice:
						var options = ConditionShape.Options(choice);
						content.Children.Add(ChipText((choice.Except ? "not " : "") + options[0] + (options.Count > 1 ? $" +{options.Count - 1}" : "") + more, ink));
						break;
					case PassRule rule:
						content.Children.Add(ChipText(rule switch
						{
							PassRule.First => "1st pass",
							PassRule.FromSecond => "from 2nd",
							_ => $"pass {shape!.OnlyPass}",
						}, ink));
						break;
				}
				tip = (shape?.Sentence() ?? $"Plays when {part.When}.") + " Click to change.";
				break;
		}
		chip.Content = content;
		ToolTipService.SetToolTip(chip, tip);
	}

	private static TextBlock ChipText(string text, BinaryVibrance.Vysara.Media.Brush brush) => new()
	{
		Text = text,
		FontSize = 10.5f,
		Foreground = brush,
		VerticalAlignment = VerticalAlignment.Center,
		TextTrimming = TextTrimming.CharacterEllipsis,
	};

	// A level cue's range drawn small: where the part plays on a rail, and a tick where the cue is now
	private static Canvas Gauge(LevelClause level, float now, bool met)
	{
		const float Width = 28f;
		const float Height = 6f;
		var canvas = new Canvas { Width = Width, Height = 12f, Margin = new Thickness(0f, 0f, 5f, 0f), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
		var rail = new Border { Width = Width, Height = Height, CornerRadius = new CornerRadius(3f), Background = Theme.Raised };
		Canvas.SetTop(rail, 3f);
		var low = level.Rule is LevelRule.Above or LevelRule.Between ? level.From : 0f;
		var high = level.Rule is LevelRule.Below or LevelRule.Between ? level.To : 1f;
		var range = new Border { Width = MathF.Max(2f, (high - low) * Width), Height = Height, CornerRadius = new CornerRadius(3f), Background = met ? Theme.Meter : Theme.Faint };
		Canvas.SetLeft(range, low * Width);
		Canvas.SetTop(range, 3f);
		var tick = new Border { Width = 2f, Height = 12f, CornerRadius = new CornerRadius(1f), Background = Theme.Ink };
		Canvas.SetLeft(tick, Math.Clamp(now, 0f, 1f) * Width - 1f);
		canvas.Children.Add(rail);
		canvas.Children.Add(range);
		canvas.Children.Add(tick);
		return canvas;
	}

	// The plays-when editor in a flyout under the chip, kept up to date each frame while it is open
	private static void OpenPlaysWhen(Button chip, PlacementViewModel part)
	{
		var editor = new PlaysWhenEditor(part);
		var flyout = new Flyout { Content = editor, Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
		var model = part.Workbench.ViewModel;
		model.Frame += editor.Refresh;
		flyout.Closed += (_, _) => model.Frame -= editor.Refresh;
		flyout.ShowAt(chip);
	}

	// A part's menu, from ⋯ or a right-click: parts beside it, its fill, a copy, its name, C#, deleting it
	private static MenuFlyout Menu(PlacementViewModel part, FrameworkElement anchor, FrameworkElement name)
	{
		var menu = new MenuFlyout();
		void Add(string text, Action act, bool enabled = true)
		{
			var item = new MenuFlyoutItem { Text = text, IsEnabled = enabled };
			item.Click += (_, _) => act();
			menu.Items.Add(item);
		}
		var edits = part.CanEdit;
		var isKit = part.Placement.Track.Kit is not null;
		Add(isKit ? "Add a beat above" : "Add part above…", () => Ask(isKit, anchor, kind => part.AddBeside(kind, below: false)), edits);
		Add(isKit ? "Add a beat below" : "Add part below…", () => Ask(isKit, anchor, kind => part.AddBeside(kind, below: true)), edits);
		if (part.HasFill)
		{
			Add("Edit fill", () => part.SelectBar(part.Bars - 1));
			Add("Remove fill", part.RemoveFill, edits && part.IsData);
		}
		else
			Add("Add fill (its last bar)", () => Say(part.AddFill()), edits && part.IsData);
		if (part.HasLeadIn)
		{
			Add("Edit lead-in", part.SelectLeadIn);
			Add("Remove lead-in", part.RemoveLeadIn, edits && part.IsData);
		}
		else
			Add("Add lead-in (the bar before)", () => Say(part.AddLeadIn()), edits && part.IsData);
		Add("Duplicate", part.Duplicate, edits);
		Add("Rename…", () => Rename(part, name), edits);
		if (part.CanConvert && part.IsData)
			Add("Convert to C#", part.ConvertToCode);
		Add("Delete", part.Delete, edits);
		return menu;
	}

	private static void Say(string? why)
	{
		if (why is not null)
			Console.WriteLine($"[workbench] {why}");
	}

	// A small flyout asking for the part's new name, Enter taking it; empty gives it its track's name again
	private static void Rename(PlacementViewModel part, FrameworkElement anchor)
	{
		var box = new TextBox { Text = part.Title, Width = 200f };
		var problem = new TextBlock { FontSize = 11f, Foreground = Theme.Error, Visibility = Visibility.Collapsed };
		var column = new StackPanel { Orientation = Orientation.Vertical };
		column.Children.Add(new TextBlock { Text = "Rename part", FontSize = 12f, Foreground = Theme.Dim, Margin = new Thickness(0f, 0f, 0f, 6f) });
		column.Children.Add(box);
		column.Children.Add(problem);
		var flyout = new Flyout { Content = column, Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
		box.AddHandler(KeyDownEvent, (_, e) =>
		{
			if (e is not KeyRoutedEventArgs { Key: VirtualKey.Enter })
				return;
			var why = part.Rename(box.Text);
			problem.Text = why ?? "";
			problem.Visibility = why is null ? Visibility.Collapsed : Visibility.Visible;
			if (why is null)
				flyout.Hide();
		});
		flyout.ShowAt(anchor);
	}
}
