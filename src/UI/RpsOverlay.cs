using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;

namespace RockPaperScissors.UI;

/// <summary>
/// The fight controls drawn over the treasure screen: rock/paper/scissors buttons and a status line
/// in the bottom-right corner (clear of the hands, which come in from the screen edges' centres),
/// and a timer bar across the bottom of the screen with the seconds left riding on its end.
/// Plain Godot nodes: the game doesn't register Godot scripts from mod assemblies.
/// </summary>
public sealed class RpsOverlay
{
	private const float BarHeight = 14f;

	private static readonly Color Gold = new Color(0.95f, 0.78f, 0.36f);

	private static readonly Color Cream = new Color(1f, 0.965f, 0.886f);

	private static readonly Color Urgent = new Color(0.9f, 0.25f, 0.2f);

	private static RpsOverlay? _current;

	private readonly Control _root;

	private readonly PanelContainer _panel;

	private readonly Label _title;

	private readonly Label _status;

	private readonly HBoxContainer _buttonRow;

	private readonly Label _keysHint;

	private readonly Dictionary<RelicPickingFightMove, Button> _buttons = new Dictionary<RelicPickingFightMove, Button>();

	private readonly ColorRect _barBack;

	private readonly ColorRect _bar;

	private readonly Label _seconds;

	private readonly Font? _font;

	private Action<RelicPickingFightMove>? _onPick;

	private StyleBoxFlat? _chosenStyle;

	/// <summary>True while the local player has buttons to click: the cursor must stay visible.</summary>
	public static bool WantsCursor => _current != null && _current.IsChoosing;

	public bool IsChoosing { get; private set; }

	/// <summary>True if <paramref name="control"/> is one of the overlay's buttons.</summary>
	public static bool Owns(Control? control)
	{
		return control != null && _current != null && GodotObject.IsInstanceValid(_current._root) && _current._root.IsAncestorOf(control);
	}

	private RpsOverlay(Node parent, Player localPlayer)
	{
		_font = (parent.GetNodeOrNull("%FightLabel") as Control)?.GetThemeFont("font");
		_root = new Control
		{
			Name = "RockPaperScissorsOverlay",
			MouseFilter = Control.MouseFilterEnum.Ignore,
			ZIndex = 10
		};
		_root.SetAnchorsPreset(Control.LayoutPreset.FullRect);

		_barBack = new ColorRect
		{
			Color = new Color(0f, 0f, 0f, 0.6f),
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_barBack.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
		_barBack.OffsetTop = -BarHeight;
		_root.AddChild(_barBack);
		_bar = new ColorRect
		{
			Color = Gold,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_root.AddChild(_bar);
		_seconds = MakeLabel(44, Cream);
		_seconds.HorizontalAlignment = HorizontalAlignment.Center;
		_seconds.CustomMinimumSize = new Vector2(80f, 0f);
		_root.AddChild(_seconds);

		_panel = new PanelContainer
		{
			MouseFilter = Control.MouseFilterEnum.Ignore,
			GrowHorizontal = Control.GrowDirection.Begin,
			GrowVertical = Control.GrowDirection.Begin
		};
		_panel.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
		_panel.OffsetLeft = _panel.OffsetRight = -48f;
		_panel.OffsetTop = _panel.OffsetBottom = -BarHeight - 70f;
		_panel.AddThemeStyleboxOverride("panel", Box(new Color(0.06f, 0.05f, 0.05f, 0.88f), new Color(0.55f, 0.45f, 0.25f), 2, 16));
		_root.AddChild(_panel);
		VBoxContainer column = new VBoxContainer
		{
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		column.AddThemeConstantOverride("separation", 10);
		_panel.AddChild(column);
		_title = MakeLabel(34, Cream);
		_title.HorizontalAlignment = HorizontalAlignment.Center;
		column.AddChild(_title);
		_buttonRow = new HBoxContainer
		{
			MouseFilter = Control.MouseFilterEnum.Ignore,
			Alignment = BoxContainer.AlignmentMode.Center
		};
		_buttonRow.AddThemeConstantOverride("separation", 14);
		column.AddChild(_buttonRow);
		int keyIndex = 0;
		foreach (RelicPickingFightMove move in Core.RpsRules.AllMoves)
		{
			Button button = MakeButton(move, localPlayer, keyIndex++);
			_buttons[move] = button;
			_buttonRow.AddChild(button);
		}
		_keysHint = MakeLabel(18, new Color(0.75f, 0.72f, 0.66f));
		_keysHint.HorizontalAlignment = HorizontalAlignment.Center;
		_keysHint.Text = "Keys: 1 / 2 / 3";
		column.AddChild(_keysHint);
		_status = MakeLabel(24, new Color(0.85f, 0.82f, 0.75f));
		_status.HorizontalAlignment = HorizontalAlignment.Center;
		_status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_status.CustomMinimumSize = new Vector2(560f, 0f);
		column.AddChild(_status);

		parent.AddChildSafely(_root);
		Hide();
	}

	public static RpsOverlay Create(Node parent, Player localPlayer)
	{
		_current?.Free();
		_current = new RpsOverlay(parent, localPlayer);
		return _current;
	}

	/// <summary>Shows a round: buttons if the local player is choosing, otherwise just the status line.</summary>
	public void ShowRound(string title, string status, bool choosing, Action<RelicPickingFightMove> onPick)
	{
		_onPick = onPick;
		IsChoosing = choosing;
		_title.Text = title;
		_status.Text = status;
		_buttonRow.Visible = choosing;
		_keysHint.Visible = choosing;
		foreach (Button button in _buttons.Values)
		{
			button.Disabled = !choosing;
			button.RemoveThemeStyleboxOverride("disabled");
			button.Modulate = Colors.White;
		}
		_panel.Visible = true;
		SetTimerVisible(true);
		// Focus is only for controller/keyboard navigation. With the mouse, a focused button can be
		// pressed by a click elsewhere (the game maps the mouse button to "accept").
		if (choosing && MegaCrit.Sts2.Core.Nodes.CommonUi.NControllerManager.Instance?.IsUsingDirectionalNavigation == true)
		{
			_buttons[RelicPickingFightMove.Rock].GrabFocus();
		}
		else
		{
			_root.GetViewport()?.GuiReleaseFocus();
		}
	}

	/// <summary>Shows a message with no buttons and no timer (e.g. while random rounds play out).</summary>
	public void ShowMessage(string title, string status)
	{
		IsChoosing = false;
		_title.Text = title;
		_status.Text = status;
		_buttonRow.Visible = false;
		_keysHint.Visible = false;
		_panel.Visible = true;
		SetTimerVisible(false);
	}

	/// <summary>Locks in the local player's move: the chosen button stays lit, the others dim.</summary>
	public void MarkChosen(RelicPickingFightMove chosen, string status)
	{
		IsChoosing = false;
		_status.Text = status;
		_keysHint.Visible = false;
		foreach ((RelicPickingFightMove move, Button button) in _buttons)
		{
			button.Disabled = true;
			if (move == chosen)
			{
				_chosenStyle ??= Box(new Color(0.3f, 0.24f, 0.12f, 0.98f), Gold, 4, 8);
				button.AddThemeStyleboxOverride("disabled", _chosenStyle);
				button.Modulate = Colors.White;
			}
			else
			{
				button.Modulate = new Color(1f, 1f, 1f, 0.35f);
			}
		}
	}

	public void SetStatus(string status)
	{
		_status.Text = status;
	}

	/// <summary>Updates the timer bar and the seconds shown at its end.</summary>
	public void SetTime(double remaining, double total)
	{
		float fraction = total <= 0 ? 0f : (float)Math.Clamp(remaining / total, 0.0, 1.0);
		Vector2 size = _root.Size;
		float width = size.X * fraction;
		_bar.Position = new Vector2(0f, size.Y - BarHeight);
		_bar.Size = new Vector2(width, BarHeight);
		_bar.Color = remaining <= 1.5 ? Urgent : Gold;
		_seconds.Text = Math.Ceiling(Math.Max(remaining, 0.0)).ToString("0");
		_seconds.Modulate = remaining <= 1.5 ? new Color(1f, 0.6f, 0.55f) : Colors.White;
		float labelWidth = Math.Max(_seconds.Size.X, 80f);
		_seconds.Position = new Vector2(Math.Clamp(width - labelWidth * 0.5f, 0f, Math.Max(size.X - labelWidth, 0f)), size.Y - BarHeight - _seconds.Size.Y - 2f);
	}

	public void Hide()
	{
		IsChoosing = false;
		_panel.Visible = false;
		SetTimerVisible(false);
	}

	public void Free()
	{
		IsChoosing = false;
		if (GodotObject.IsInstanceValid(_root))
		{
			_root.QueueFreeSafely();
		}
		if (_current == this)
		{
			_current = null;
		}
	}

	private void SetTimerVisible(bool visible)
	{
		_barBack.Visible = visible;
		_bar.Visible = visible;
		_seconds.Visible = visible;
	}

	private Button MakeButton(RelicPickingFightMove move, Player localPlayer, int keyIndex)
	{
		Button button = new Button
		{
			Text = MoveName(move),
			CustomMinimumSize = new Vector2(176f, 200f),
			FocusMode = Control.FocusModeEnum.All,
			ExpandIcon = true,
			IconAlignment = HorizontalAlignment.Center,
			VerticalIconAlignment = VerticalAlignment.Top,
			ShortcutFeedback = false,
			ShortcutInTooltip = false,
			MouseDefaultCursorShape = Control.CursorShape.PointingHand
		};
		Texture2D? arm = move switch
		{
			RelicPickingFightMove.Rock => localPlayer.Character.ArmRockTexture,
			RelicPickingFightMove.Paper => localPlayer.Character.ArmPaperTexture,
			_ => localPlayer.Character.ArmScissorsTexture
		};
		if (arm != null)
		{
			// The arm textures are tall, with the hand at the top; show just the hand.
			Vector2 armSize = arm.GetSize();
			button.Icon = new AtlasTexture
			{
				Atlas = arm,
				Region = new Rect2(0f, 0f, armSize.X, Math.Min(armSize.X * 1.05f, armSize.Y))
			};
		}
		Shortcut shortcut = new Shortcut();
		Godot.Collections.Array events = new Godot.Collections.Array
		{
			new InputEventKey { Keycode = Key.Key1 + keyIndex },
			new InputEventKey { Keycode = Key.Kp1 + keyIndex }
		};
		shortcut.Events = events;
		button.Shortcut = shortcut;
		if (_font != null)
		{
			button.AddThemeFontOverride("font", _font);
		}
		button.AddThemeFontSizeOverride("font_size", 28);
		button.AddThemeColorOverride("font_color", Cream);
		button.AddThemeColorOverride("font_hover_color", Gold);
		button.AddThemeColorOverride("font_focus_color", Cream);
		button.AddThemeColorOverride("font_pressed_color", Gold);
		button.AddThemeColorOverride("font_disabled_color", Cream);
		button.AddThemeStyleboxOverride("normal", Box(new Color(0.14f, 0.12f, 0.1f, 0.95f), new Color(0.45f, 0.38f, 0.24f), 2, 8));
		button.AddThemeStyleboxOverride("hover", Box(new Color(0.22f, 0.18f, 0.12f, 0.98f), Gold, 3, 8));
		button.AddThemeStyleboxOverride("pressed", Box(new Color(0.3f, 0.24f, 0.12f, 0.98f), Gold, 4, 8));
		button.AddThemeStyleboxOverride("focus", Box(new Color(0f, 0f, 0f, 0f), new Color(1f, 1f, 1f, 0.85f), 2, 8));
		button.AddThemeStyleboxOverride("disabled", Box(new Color(0.1f, 0.09f, 0.08f, 0.9f), new Color(0.3f, 0.27f, 0.2f), 2, 8));
		button.Pressed += delegate
		{
			if (IsChoosing)
			{
				_onPick?.Invoke(move);
			}
		};
		return button;
	}

	private Label MakeLabel(int fontSize, Color color)
	{
		Label label = new Label
		{
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		if (_font != null)
		{
			label.AddThemeFontOverride("font", _font);
		}
		label.AddThemeFontSizeOverride("font_size", fontSize);
		label.AddThemeColorOverride("font_color", color);
		label.AddThemeColorOverride("font_outline_color", Colors.Black);
		label.AddThemeConstantOverride("outline_size", 6);
		return label;
	}

	private static StyleBoxFlat Box(Color background, Color border, int borderWidth, int padding)
	{
		StyleBoxFlat box = new StyleBoxFlat
		{
			BgColor = background,
			BorderColor = border
		};
		box.SetBorderWidthAll(borderWidth);
		box.SetCornerRadiusAll(10);
		box.SetContentMarginAll(padding);
		return box;
	}

	/// <summary>
	/// Test aid: a real left click at the centre of a move's button, fed through the engine's input
	/// pipeline (so it has to get past every other control, as a player's click would).
	/// </summary>
	public void InjectClick(RelicPickingFightMove move)
	{
		Button button = _buttons[move];
		Viewport viewport = button.GetViewport();
		Vector2 canvas = button.GetGlobalTransformWithCanvas() * (button.Size * 0.5f);
		Vector2 window = viewport.GetScreenTransform() * canvas;
		MegaCrit.Sts2.Core.Logging.Log.Info($"[RockPaperScissors] Test: clicking {move} at canvas {canvas}, window {window}; cursor {Input.MouseMode}");
		Input.ParseInputEvent(new InputEventMouseMotion { Position = window, GlobalPosition = window });
		foreach (bool pressed in new[] { true, false })
		{
			Input.ParseInputEvent(new InputEventMouseButton { Position = window, GlobalPosition = window, ButtonIndex = MouseButton.Left, Pressed = pressed, ButtonMask = pressed ? MouseButtonMask.Left : 0 });
		}
	}

	/// <summary>Test aid: a real key press of 1, 2 or 3.</summary>
	public static void InjectKey(int key)
	{
		MegaCrit.Sts2.Core.Logging.Log.Info($"[RockPaperScissors] Test: pressing key {key}");
		foreach (bool pressed in new[] { true, false })
		{
			Input.ParseInputEvent(new InputEventKey { Keycode = Key.Key0 + key, PhysicalKeycode = Key.Key0 + key, Pressed = pressed });
		}
	}

	public static string MoveName(RelicPickingFightMove move)
	{
		return move switch
		{
			RelicPickingFightMove.Rock => "Rock",
			RelicPickingFightMove.Paper => "Paper",
			_ => "Scissors"
		};
	}
}
