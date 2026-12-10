using System;
using System.Collections.Generic;
using Godot;
using PixelPhysics.Sim;

namespace SandPort;

/// <summary>
/// HUD para escritorio y táctil. La barra de materiales va arriba; abajo hay controles
/// de movimiento/salto y explosión pensados para el pulgar. Los botones también funcionan con ratón.
/// </summary>
public partial class Hud : CanvasLayer
{
	private static readonly byte[] Tools =
	{
		Materials.Stone, Materials.Sand, Materials.Water, Materials.Wood,
		Materials.Fire, Materials.Steam, Materials.Ash,
	};

	public event Action<byte>? ToolSelected;
	public event Action<int>? BrushDelta;
	public event Action<bool>? EraseToggled;
	public event Action? ResetPressed;
	public event Action? ExplosionPressed;

	public bool TouchLeftHeld { get; private set; }
	public bool TouchRightHeld { get; private set; }
	public bool TouchJumpHeld { get; private set; }

	private bool _leftTap;
	private bool _rightTap;
	private bool _jumpTap;

	private readonly Dictionary<byte, Button> _toolButtons = new Dictionary<byte, Button>();
	private readonly List<Control> _blockers = new List<Control>();
	private Button _erase = null!;
	private Label _status = null!;

	public override void _Ready()
	{
		BuildToolbar();
		BuildTouchControls();

		_status = new Label
		{
			Position = new Vector2(6f, 48f),
			Size = new Vector2(720f, 54f),
			MouseFilter = Control.MouseFilterEnum.Ignore,
		};
		_status.AddThemeFontSizeOverride("font_size", 13);
		_status.AddThemeColorOverride("font_color", new Color(0.92f, 0.93f, 0.96f));
		_status.AddThemeColorOverride("font_outline_color", Colors.Black);
		_status.AddThemeConstantOverride("outline_size", 4);
		AddChild(_status);
	}

	public void SetStatus(string text) => _status.Text = text;

	/// <summary>Refleja una herramienta elegida por teclado (sin volver a disparar el evento).</summary>
	public void SelectTool(byte material)
	{
		if (_toolButtons.TryGetValue(material, out Button? button))
		{
			button.SetPressedNoSignal(true);
		}
	}

	public void SetErase(bool on) => _erase.SetPressedNoSignal(on);

	/// <summary>
	/// Un toque sobre un botón no debe pintar el mundo. Se comprueba el rectángulo real de cada
	/// control porque el evento táctil original también llega a _UnhandledInput.
	/// </summary>
	public bool BlocksPoint(Vector2 screenPoint)
	{
		foreach (Control control in _blockers)
		{
			if (control.IsVisibleInTree() && control.GetGlobalRect().HasPoint(screenPoint))
			{
				return true;
			}
		}
		return false;
	}

	public bool ConsumeLeftTap() => Take(ref _leftTap);
	public bool ConsumeRightTap() => Take(ref _rightTap);
	public bool ConsumeJumpTap() => Take(ref _jumpTap);

	private static bool Take(ref bool flag)
	{
		bool value = flag;
		flag = false;
		return value;
	}

	private void BuildToolbar()
	{
		var bar = new HBoxContainer { Position = new Vector2(6f, 6f) };
		bar.AddThemeConstantOverride("separation", 5);
		AddChild(bar);

		var group = new ButtonGroup();
		foreach (byte material in Tools)
		{
			Button swatch = MakeSwatch(material, group);
			byte tool = material;
			swatch.Pressed += () => ToolSelected?.Invoke(tool);
			bar.AddChild(swatch);
			_toolButtons[material] = swatch;
			_blockers.Add(swatch);
		}
		_toolButtons[Materials.Sand].SetPressedNoSignal(true);

		_erase = MakeTextButton("E", toggle: true, width: 34f);
		_erase.Toggled += on => EraseToggled?.Invoke(on);
		bar.AddChild(_erase);
		_blockers.Add(_erase);

		Button minus = MakeTextButton("-", toggle: false, width: 34f);
		minus.Pressed += () => BrushDelta?.Invoke(-1);
		bar.AddChild(minus);
		_blockers.Add(minus);

		Button plus = MakeTextButton("+", toggle: false, width: 34f);
		plus.Pressed += () => BrushDelta?.Invoke(1);
		bar.AddChild(plus);
		_blockers.Add(plus);

		Button reset = MakeTextButton("R", toggle: false, width: 34f);
		reset.Pressed += () => ResetPressed?.Invoke();
		bar.AddChild(reset);
		_blockers.Add(reset);
	}

	private void BuildTouchControls()
	{
		var left = MakeHoldButton("<", new Vector2(10f, 468f));
		left.ButtonDown += () => { TouchLeftHeld = true; _leftTap = true; };
		left.ButtonUp += () => TouchLeftHeld = false;
		AddChild(left);
		_blockers.Add(left);

		var right = MakeHoldButton(">", new Vector2(82f, 468f));
		right.ButtonDown += () => { TouchRightHeld = true; _rightTap = true; };
		right.ButtonUp += () => TouchRightHeld = false;
		AddChild(right);
		_blockers.Add(right);

		var jump = MakeHoldButton("SALTO", new Vector2(888f, 468f));
		jump.ButtonDown += () => { TouchJumpHeld = true; _jumpTap = true; };
		jump.ButtonUp += () => TouchJumpHeld = false;
		AddChild(jump);
		_blockers.Add(jump);

		var boom = MakeHoldButton("BOOM", new Vector2(816f, 468f), new Color(0.52f, 0.13f, 0.10f));
		boom.ButtonDown += () => ExplosionPressed?.Invoke();
		AddChild(boom);
		_blockers.Add(boom);
	}

	/// <summary>Al perder el foco pueden no llegar los ButtonUp: no dejar controles pegados.</summary>
	public void ReleaseTouchControls()
	{
		TouchLeftHeld = false;
		TouchRightHeld = false;
		TouchJumpHeld = false;
		_leftTap = false;
		_rightTap = false;
		_jumpTap = false;
	}

	private static Button MakeSwatch(byte material, ButtonGroup group)
	{
		Color fill = Palette.ToColor(material);
		var button = new Button
		{
			ToggleMode = true,
			ButtonGroup = group,
			FocusMode = Control.FocusModeEnum.None,
			CustomMinimumSize = new Vector2(40f, 34f),
			TooltipText = Materials.Name(material),
		};
		button.AddThemeStyleboxOverride("normal", Pad(fill, selected: false));
		button.AddThemeStyleboxOverride("hover", Pad(fill, selected: false));
		button.AddThemeStyleboxOverride("pressed", Pad(fill, selected: true));
		button.AddThemeStyleboxOverride("hover_pressed", Pad(fill, selected: true));
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
		return button;
	}

	private static Button MakeTextButton(string text, bool toggle, float width)
	{
		var fill = new Color(0.18f, 0.18f, 0.22f);
		var button = new Button
		{
			Text = text,
			ToggleMode = toggle,
			FocusMode = Control.FocusModeEnum.None,
			CustomMinimumSize = new Vector2(width, 34f),
		};
		button.AddThemeFontSizeOverride("font_size", 13);
		button.AddThemeStyleboxOverride("normal", Pad(fill, selected: false));
		button.AddThemeStyleboxOverride("hover", Pad(fill, selected: false));
		button.AddThemeStyleboxOverride("pressed", Pad(new Color(0.35f, 0.35f, 0.42f), selected: true));
		button.AddThemeStyleboxOverride("hover_pressed", Pad(new Color(0.35f, 0.35f, 0.42f), selected: true));
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
		return button;
	}

	private static Button MakeHoldButton(string text, Vector2 position, Color? fill = null)
	{
		var button = new Button
		{
			Text = text,
			Position = position,
			Size = new Vector2(62f, 62f),
			FocusMode = Control.FocusModeEnum.None,
			KeepPressedOutside = true,
			Modulate = new Color(1f, 1f, 1f, 0.88f),
		};
		button.AddThemeFontSizeOverride("font_size", text.Length > 1 ? 13 : 22);
		var color = fill ?? new Color(0.16f, 0.19f, 0.26f);
		button.AddThemeStyleboxOverride("normal", Pad(color, selected: false, radius: 8));
		button.AddThemeStyleboxOverride("hover", Pad(color.Lightened(0.08f), selected: false, radius: 8));
		button.AddThemeStyleboxOverride("pressed", Pad(color.Lightened(0.18f), selected: true, radius: 8));
		button.AddThemeStyleboxOverride("hover_pressed", Pad(color.Lightened(0.18f), selected: true, radius: 8));
		button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
		return button;
	}

	private static StyleBoxFlat Pad(Color fill, bool selected, int radius = 4)
	{
		var box = new StyleBoxFlat
		{
			BgColor = fill,
			BorderColor = selected ? Colors.White : new Color(0f, 0f, 0f, 0.55f),
			ContentMarginLeft = 2f,
			ContentMarginRight = 2f,
			ContentMarginTop = 1f,
			ContentMarginBottom = 1f,
		};
		box.SetBorderWidthAll(selected ? 2 : 1);
		box.SetCornerRadiusAll(radius);
		return box;
	}
}
