using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Godot;

public partial class PolyTouchControls : CanvasLayer
{
	// The native bridge lives in the app executable. NativeAOT cannot resolve
	// [DllImport("__Internal")] from inside Polytoria.dylib, which made the
	// Polytoria button fall back to Safari. Look the functions up by name instead.
	[DllImport("libSystem.dylib", EntryPoint = "dlsym")]
	private static extern IntPtr dlsym(IntPtr handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string symbol);

	private static IntPtr NativeSym(string name)
	{
		if (NativeLibrary.TryGetExport(NativeLibrary.GetMainProgramHandle(), name, out IntPtr address))
			return address;

		// Second try: search every loaded image (RTLD_DEFAULT is -2 on Apple platforms).
		IntPtr found = dlsym(new IntPtr(-2), name);
		if (found != IntPtr.Zero)
			return found;
		throw new EntryPointNotFoundException("native function not found: " + name);
	}

	private static unsafe void poly_show_polydroid_web()
	{
		((delegate* unmanaged<void>)NativeSym("poly_show_polydroid_web"))();
	}

	private static unsafe void poly_hide_polydroid_web()
	{
		((delegate* unmanaged<void>)NativeSym("poly_hide_polydroid_web"))();
	}

	private static unsafe IntPtr poly_pop_deeplink()
	{
		return ((delegate* unmanaged<IntPtr>)NativeSym("poly_pop_deeplink"))();
	}

	private static readonly Color Orange = new Color(1.0f, 0.55f, 0.10f, 1f);
	private static readonly Color OrangeDark = new Color(0.80f, 0.38f, 0.05f, 1f);

	// Bigger text and buttons for the launcher and settings screens.
	private static Theme BigTheme(int fontSize)
	{
		Theme theme = new Theme { DefaultFontSize = fontSize };
		foreach (string state in new[] { "normal", "hover", "pressed", "focus" })
		{
			StyleBoxFlat box = new StyleBoxFlat { BgColor = state == "pressed" ? OrangeDark : Orange };
			box.SetCornerRadiusAll(28);
			box.ContentMarginLeft = 24;
			box.ContentMarginRight = 24;
			box.ContentMarginTop = 14;
			box.ContentMarginBottom = 14;
			theme.SetStylebox(state, "Button", box);
		}
		theme.SetColor("font_color", "Button", new Color(0.12f, 0.06f, 0f, 1f));
		theme.SetColor("font_hover_color", "Button", new Color(0.12f, 0.06f, 0f, 1f));
		theme.SetColor("font_pressed_color", "Button", new Color(1f, 1f, 1f, 1f));
		theme.SetColor("font_color", "Label", new Color(0.95f, 0.95f, 0.97f, 1f));
		return theme;
	}

	private Control _root, _stickBase, _stickKnob;
	private CircleBtn _jumpBtn, _sprintBtn, _eBtn;
	private readonly List<CircleBtn> _customBtns = new();
	private readonly List<Key> _customKeys = new();
	private HBoxContainer _hotbarRow;
	private Button _menuBtn, _chatBtn;
	private Label _fpsLabel, _sensLabel;
	private PanelContainer _launcher, _settings;
	private HBoxContainer _menuBar;
	private PanelContainer _confirm;
	private bool _menuOpen;
	private VBoxContainer _clientBox, _controlsBox;

	private int _moveIdx = -1, _lookIdx = -1, _jumpIdx = -1, _eIdx = -1, _pinchIdx = -1;
	private readonly Dictionary<int, Vector2> _touchPos = new();
	private float _pinchLastDist, _pinchTarget;
	private const float PinchZoomPerPixel = 0.03f;
	private Vector2 _stickCenter, _knobOffset;
	private double _timer;
	private bool _sprint, _showStats;
	private float _camSens = 2.0f;

	private const float MaxR = 64f;
	private const float Dead = 0.18f;

	public override void _Ready()
	{
		Layer = 1000;
		ProcessMode = ProcessModeEnum.Always;
		Input.MouseMode = Input.MouseModeEnum.Visible;

		_root = new Control();
		_root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_root.MouseFilter = Control.MouseFilterEnum.Ignore;
		AddChild(_root);

		_stickBase = new CircleDraw(MaxR, new Color(1, 1, 1, 0.15f), new Color(1, 1, 1, 0.45f));
		_stickBase.Visible = false;
		_stickBase.MouseFilter = Control.MouseFilterEnum.Ignore;
		_root.AddChild(_stickBase);

		_stickKnob = new CircleDraw(26f, new Color(1, 1, 1, 0.48f), new Color(1, 1, 1, 0.85f));
		_stickKnob.Visible = false;
		_stickKnob.MouseFilter = Control.MouseFilterEnum.Ignore;
		_root.AddChild(_stickKnob);

		_jumpBtn = new CircleBtn(46f, "↑", 26);
		_jumpBtn.MouseFilter = Control.MouseFilterEnum.Ignore;
		_root.AddChild(_jumpBtn);

		_sprintBtn = new CircleBtn(28f, "Sprint", 12);
		_sprintBtn.MouseFilter = Control.MouseFilterEnum.Ignore;
		_root.AddChild(_sprintBtn);

		_eBtn = new CircleBtn(24f, "E", 16);
		_eBtn.MouseFilter = Control.MouseFilterEnum.Ignore;
		_root.AddChild(_eBtn);


		// Top-left Menu and Chat buttons so they are always accessible on iOS
		// even if CoreUIRoot's own buttons are hidden or not yet active.
		_menuBtn = new Button { Text = "", TooltipText = "Menu", CustomMinimumSize = new Vector2(48f, 48f), FocusMode = Control.FocusModeEnum.None };
		StyleRoundButton(_menuBtn, new Color(0.16f, 0.62f, 0.93f, 1f));
		_menuBtn.Pressed += OnMenuPressed;
		_menuBtn.AddChild(new MenuPIcon());
		_root.AddChild(_menuBtn);

		_chatBtn = new Button
		{
			Text = "",
			TooltipText = "Chat",
			CustomMinimumSize = new Vector2(48f, 48f),
			FocusMode = Control.FocusModeEnum.None,
			ToggleMode = true
		};
		StyleRoundButton(_chatBtn, new Color(0.16f, 0.62f, 0.93f, 1f));
		_chatBtn.Pressed += OnChatPressed;
		_chatBtn.AddChild(new ChatBubbleIcon());
		_root.AddChild(_chatBtn);

		_fpsLabel = new Label { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
		_fpsLabel.AddThemeFontSizeOverride("font_size", 20);
		_fpsLabel.AddThemeColorOverride("font_color", new Color(0.55f, 0.95f, 0.65f, 1f));
		StyleBoxFlat fpsBox = new StyleBoxFlat { BgColor = new Color(0f, 0f, 0f, 0.6f) };
		fpsBox.SetCornerRadiusAll(8);
		fpsBox.ContentMarginLeft = 10f;
		fpsBox.ContentMarginRight = 10f;
		fpsBox.ContentMarginTop = 4f;
		fpsBox.ContentMarginBottom = 4f;
		_fpsLabel.AddThemeStyleboxOverride("normal", fpsBox);
		_root.AddChild(_fpsLabel);

		_hotbarRow = new HBoxContainer();
		_hotbarRow.AddThemeConstantOverride("separation", 6);
		_root.AddChild(_hotbarRow);

		for (int i = 1; i <= 3; i++)
		{
			Key key = (Key)((int)Key.Key1 + (i - 1));
			Button slot = new Button
			{
				Text = i.ToString(),
				CustomMinimumSize = new Vector2(44f, 44f)
			};
			slot.Pressed += () => SendKeyTap(key);
			_hotbarRow.AddChild(slot);
		}

		BuildLauncher();
		BuildSettings();
		BuildGameMenu();
		// Keep the Menu button on top so it can also close the menu.
		_root.MoveChild(_menuBtn, -1);
		// The FPS counter goes on top of everything, so it also shows on the launcher,
		// the Settings screen and the menu.
		_root.MoveChild(_fpsLabel, -1);
		LayoutHud();
		GetViewport().SizeChanged += LayoutHud;
	}

	// Round, dark buttons like the game's own Polytoria menu and Chat buttons
	// (48 x 48). The chat button turns blue while the chat is open, as in the game.
	// No Polytoria logo is drawn here; the game shows its own buttons when it runs.
	private static void StyleRoundButton(Button button, Color activeColor)
	{
		button.AddThemeFontSizeOverride("font_size", 13);
		button.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f, 1f));
		button.AddThemeColorOverride("font_hover_color", new Color(1f, 1f, 1f, 1f));
		button.AddThemeColorOverride("font_pressed_color", new Color(1f, 1f, 1f, 1f));

		foreach (string state in new[] { "normal", "hover", "pressed", "focus" })
		{
			StyleBoxFlat box = new StyleBoxFlat
			{
				BgColor = state == "pressed" ? activeColor : new Color(0.06f, 0.06f, 0.07f, 0.85f)
			};
			box.SetCornerRadiusAll(24);
			box.ContentMarginLeft = 2;
			box.ContentMarginRight = 2;
			button.AddThemeStyleboxOverride(state, box);
		}
	}

	private void OnMenuPressed()
	{
		if (_menuOpen)
			CloseMenu();
		else
			OpenMenu();
	}

	// The in-game menu: the Settings screen with a Leave button at the bottom.
	// Leave asks "Are you sure?" first.
	private void BuildGameMenu()
	{
		_menuBar = new HBoxContainer { Visible = false };
		_menuBar.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
		_menuBar.OffsetLeft = 60f;
		_menuBar.OffsetRight = -60f;
		_menuBar.OffsetTop = -140f;
		_menuBar.OffsetBottom = -40f;
		_menuBar.Theme = BigTheme(30);
		_menuBar.AddThemeConstantOverride("separation", 20);
		_menuBar.Alignment = BoxContainer.AlignmentMode.Center;
		_root.AddChild(_menuBar);

		// Only the Leave button sits in the bar (in the middle). The Settings screen
		// itself is the default screen of the menu, so it needs no button.
		Button leaveMenuButton = new Button
		{
			Text = "Leave",
			CustomMinimumSize = new Vector2(420f, 90f)
		};
		leaveMenuButton.Pressed += () => { _confirm.Visible = true; };
		_menuBar.AddChild(leaveMenuButton);

		_confirm = new PanelContainer { Visible = false };
		_confirm.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_confirm.MouseFilter = Control.MouseFilterEnum.Stop;
		_confirm.AddThemeStyleboxOverride(
			"panel",
			new StyleBoxFlat { BgColor = new Color(0f, 0f, 0f, 0.78f) }
		);
		_confirm.Theme = BigTheme(32);
		_root.AddChild(_confirm);

		CenterContainer confirmCenter = new CenterContainer();
		_confirm.AddChild(confirmCenter);

		PanelContainer card = new PanelContainer();
		StyleBoxFlat cardBox = new StyleBoxFlat { BgColor = new Color(0.071f, 0.075f, 0.094f, 1f) };
		cardBox.SetCornerRadiusAll(18);
		cardBox.SetContentMarginAll(36f);
		card.AddThemeStyleboxOverride("panel", cardBox);
		confirmCenter.AddChild(card);

		VBoxContainer cardBoxLayout = new VBoxContainer { CustomMinimumSize = new Vector2(760f, 0f) };
		cardBoxLayout.AddThemeConstantOverride("separation", 30);
		card.AddChild(cardBoxLayout);

		cardBoxLayout.AddChild(new Label
		{
			Text = "Are you sure you want to leave the game?",
			HorizontalAlignment = HorizontalAlignment.Center,
			AutowrapMode = TextServer.AutowrapMode.WordSmart
		});

		HBoxContainer answers = new HBoxContainer();
		answers.AddThemeConstantOverride("separation", 20);
		cardBoxLayout.AddChild(answers);

		Button leaveButton = new Button
		{
			Text = "Leave",
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			CustomMinimumSize = new Vector2(0f, 90f)
		};
		leaveButton.Pressed += LeaveGameToWebsite;
		answers.AddChild(leaveButton);

		Button stayButton = new Button
		{
			Text = "Don't leave",
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			CustomMinimumSize = new Vector2(0f, 90f)
		};
		stayButton.Pressed += CloseMenu;
		answers.AddChild(stayButton);

		// If the Settings screen is closed some other way (its back arrow), close
		// the whole menu with it.
		_settings.VisibilityChanged += () =>
		{
			if (!_settings.Visible && _menuOpen)
				CloseMenu();
		};
	}

	private void OpenMenu()
	{
		try
		{
			Polytoria.Client.UI.CoreUIRoot ui = Polytoria.Client.UI.CoreUIRoot.Singleton;
			if (ui != null && GodotObject.IsInstanceValid(ui) && ui.GameMenu != null
				&& GodotObject.IsInstanceValid(ui.GameMenu) && ui.GameMenu.IsShowing)
				ui.GameMenu.HideMenu();
		}
		catch (Exception)
		{
			// The game's own menu is not available; nothing to close.
		}

		_menuOpen = true;
		_confirm.Visible = false;
		_menuBar.Visible = true;
		_settings.Visible = true;
		Input.MouseMode = Input.MouseModeEnum.Visible;
	}

	private void CloseMenu()
	{
		_menuOpen = false;
		_confirm.Visible = false;
		_menuBar.Visible = false;
		_settings.Visible = false;
	}

	// Leave: stop the running game, then open Polytoria's website in the in-app
	// browser (with its Close, Back and Forward buttons). The game's own Leave
	// call would quit the whole app on iOS, so it is not used here.
	private void LeaveGameToWebsite()
	{
		CloseMenu();

		try
		{
			// Same call the app makes at startup: replace the running game with a
			// fresh client that is not started.
			Polytoria.Shared.Globals.Singleton.SwitchEntry(Polytoria.Shared.Globals.AppEntryEnum.Client);
		}
		catch (Exception e)
		{
			GD.PrintErr("polyiphone: leaving the game failed: " + e.Message);
		}

		_syncedService = null;
		_launcher.Visible = true;
		Input.MouseMode = Input.MouseModeEnum.Visible;
		OpenWeb();
	}

	private void OnChatPressed()
	{
		try
		{
			Polytoria.Client.UI.CoreUIRoot ui = Polytoria.Client.UI.CoreUIRoot.Singleton;
			if (ui != null && GodotObject.IsInstanceValid(ui) && ui.ChatButton != null && GodotObject.IsInstanceValid(ui.ChatButton))
			{
				if (ui.ChatButton.ButtonPressed)
				{
					// Close: the game's chat button toggles the chat panel off.
					ui.ChatButton.ButtonPressed = false;
				}
				else
				{
					// Open: same "chat" action the game uses for the "/" key. It opens
					// the panel and puts the cursor in the message box.
					Input.ParseInputEvent(new InputEventAction { Action = "chat", Pressed = true });
					Input.ParseInputEvent(new InputEventAction { Action = "chat", Pressed = false });
				}
			}
		}
		catch (Exception e)
		{
			GD.PrintErr("polyiphone: chat button failed: " + e.Message);
		}
	}

	// Our Menu button replaces the game's own menu button (the game's one is made
	// invisible and untouchable, but stays in place so the other buttons keep their
	// layout). Our Chat button is only a backup: it hides whenever the game shows
	// its own Chat button.
	private void SyncGameButtons()
	{
		bool gameChatShown = false;

		try
		{
			Polytoria.Client.UI.CoreUIRoot ui = Polytoria.Client.UI.CoreUIRoot.Singleton;
			if (ui != null && GodotObject.IsInstanceValid(ui))
			{
				if (ui.MenuButton != null && GodotObject.IsInstanceValid(ui.MenuButton))
				{
					ui.MenuButton.Modulate = new Color(1f, 1f, 1f, 0f);
					ui.MenuButton.MouseFilter = Control.MouseFilterEnum.Ignore;
				}

				gameChatShown = ui.ChatButton != null && GodotObject.IsInstanceValid(ui.ChatButton)
					&& ui.ChatButton.IsVisibleInTree();
			}
		}
		catch (Exception)
		{
			gameChatShown = false;
		}

		bool inGame = !_launcher.Visible;
		_menuBtn.Visible = inGame;
		_chatBtn.Visible = inGame && !gameChatShown;
	}

	private void BuildLauncher()
	{
		_launcher = new PanelContainer();
		_launcher.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_launcher.MouseFilter = Control.MouseFilterEnum.Stop;
		_launcher.AddThemeStyleboxOverride(
			"panel",
			new StyleBoxFlat { BgColor = new Color(0.071f, 0.075f, 0.094f, 1f) }
		);
		_launcher.Theme = BigTheme(40);
		_root.AddChild(_launcher);

		CenterContainer center = new CenterContainer();
		_launcher.AddChild(center);

		VBoxContainer stack = new VBoxContainer();
		stack.AddThemeConstantOverride("separation", 36);
		center.AddChild(stack);

		Button polyButton = new Button
		{
			Text = "Polytoria",
			CustomMinimumSize = new Vector2(620f, 130f)
		};
		polyButton.Pressed += OpenWeb;
		stack.AddChild(polyButton);

		Button settingsButton = new Button
		{
			Text = "⚙ Settings",
			CustomMinimumSize = new Vector2(620f, 130f)
		};
		settingsButton.Pressed += () => { _settings.Visible = true; };
		stack.AddChild(settingsButton);
	}

	private void BuildSettings()
	{
		_settings = new PanelContainer();
		_settings.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_settings.Visible = false;
		_settings.MouseFilter = Control.MouseFilterEnum.Stop;
		_settings.AddThemeStyleboxOverride(
			"panel",
			new StyleBoxFlat { BgColor = new Color(0.071f, 0.075f, 0.094f, 1f) }
		);
		_settings.Theme = BigTheme(22);
		_root.AddChild(_settings);

		CenterContainer center = new CenterContainer();
		_settings.AddChild(center);

		VBoxContainer box = new VBoxContainer
		{
			CustomMinimumSize = new Vector2(680f, 0f)
		};
		box.AddThemeConstantOverride("separation", 14);
		center.AddChild(box);

		Button backButton = new Button { Text = "← Settings" };
		backButton.AddThemeFontSizeOverride("font_size", 26);
		backButton.Pressed += () => { _settings.Visible = false; };
		box.AddChild(backButton);

		HBoxContainer tabs = new HBoxContainer();
		tabs.AddThemeConstantOverride("separation", 10);
		box.AddChild(tabs);

		Button clientTab = new Button
		{
			Text = "Client",
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		};
		clientTab.Pressed += () =>
		{
			_clientBox.Visible = true;
			_controlsBox.Visible = false;
		};
		tabs.AddChild(clientTab);

		Button controlsTab = new Button
		{
			Text = "Controls",
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		};
		controlsTab.Pressed += () =>
		{
			_clientBox.Visible = false;
			_controlsBox.Visible = true;
		};
		tabs.AddChild(controlsTab);

		_clientBox = new VBoxContainer();
		_clientBox.AddThemeConstantOverride("separation", 12);
		box.AddChild(_clientBox);

		// Picking a value only selects it. "Save changes" applies and stores it.
		HBoxContainer resolutionRow = new HBoxContainer();
		resolutionRow.AddThemeConstantOverride("separation", 12);
		_clientBox.AddChild(resolutionRow);
		resolutionRow.AddChild(new Label
		{
			Text = "3D resolution scale:",
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		});

		ButtonGroup resolutionGroup = new ButtonGroup();
		foreach (float scale in ResolutionScales)
		{
			Button resolutionButton = new Button
			{
				Text = ((int)Math.Round(scale * 100)) + "%",
				ToggleMode = true,
				ButtonGroup = resolutionGroup
			};
			float picked = scale;
			resolutionButton.Pressed += () => { _pendingScale = picked; };
			resolutionRow.AddChild(resolutionButton);
			_scaleButtons[scale] = resolutionButton;
		}

		_statsCheck = new CheckButton { Text = "Performance stats overlay" };
		_statsCheck.Toggled += (enabled) => { _pendingStats = enabled; };
		_clientBox.AddChild(_statsCheck);

		HBoxContainer fpsRow = new HBoxContainer();
		fpsRow.AddThemeConstantOverride("separation", 12);
		_clientBox.AddChild(fpsRow);
		fpsRow.AddChild(new Label
		{
			Text = "Max FPS:",
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
		});

		ButtonGroup fpsGroup = new ButtonGroup();
		foreach (int fps in FpsChoices)
		{
			Button fpsButton = new Button
			{
				Text = fps.ToString(),
				ToggleMode = true,
				ButtonGroup = fpsGroup
			};
			int picked = fps;
			fpsButton.Pressed += () => { _pendingFps = picked; };
			fpsRow.AddChild(fpsButton);
			_fpsButtons[fps] = fpsButton;
		}

		_controlsBox = new VBoxContainer { Visible = false };
		_controlsBox.AddThemeConstantOverride("separation", 12);
		box.AddChild(_controlsBox);

		_sensLabel = new Label { Text = "Camera sensitivity: 2.0x" };
		_controlsBox.AddChild(_sensLabel);

		_sensSlider = new HSlider
		{
			MinValue = 0.5,
			MaxValue = 5.0,
			Step = 0.1,
			Value = 2.0,
			CustomMinimumSize = new Vector2(0f, 40f)
		};
		_sensSlider.ValueChanged += (value) =>
		{
			_pendingSens = (float)value;
			_sensLabel.Text = "Camera sensitivity: " + _pendingSens.ToString("0.0") + "x";
		};
		_controlsBox.AddChild(_sensSlider);

		HBoxContainer addKeyRow = new HBoxContainer();
		addKeyRow.AddThemeConstantOverride("separation", 12);
		_controlsBox.AddChild(addKeyRow);

		foreach (Key key in new[] { Key.F, Key.Q, Key.R, Key.C })
		{
			Button addKeyButton = new Button
			{
				Text = "+ " + key,
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
			};
			addKeyButton.Pressed += () => AddCustomKeyButton(key);
			addKeyRow.AddChild(addKeyButton);
		}

		_saveStatus = new Label { Text = "" };
		_saveStatus.HorizontalAlignment = HorizontalAlignment.Center;
		box.AddChild(_saveStatus);

		Button saveButton = new Button
		{
			Text = "Save changes",
			CustomMinimumSize = new Vector2(0f, 64f)
		};
		saveButton.Pressed += SaveSettings;
		box.AddChild(saveButton);

		// Load what was saved last time, and keep the game's own settings in step
		// once the game has started (it applies its own values when it loads).
		Callable.From(LoadSettings).CallDeferred();
		Timer syncTimer = new Timer { WaitTime = 1.0, Autostart = true, ProcessMode = ProcessModeEnum.Always };
		syncTimer.Timeout += SyncGameSettings;
		AddChild(syncTimer);
	}

	// ---- Settings: values, saving and applying -------------------------------

	private const string SettingsFile = "user://polyiphone_settings.cfg";
	private static readonly float[] ResolutionScales = { 0.5f, 0.75f, 1.0f };
	private static readonly int[] FpsChoices = { 30, 60, 120, 144 };

	private readonly Dictionary<float, Button> _scaleButtons = new();
	private readonly Dictionary<int, Button> _fpsButtons = new();
	private CheckButton _statsCheck;
	private HSlider _sensSlider;
	private Label _saveStatus;

	private float _savedScale = 1.0f, _pendingScale = 1.0f;
	private int _savedFps = 60, _pendingFps = 60;
	private bool _pendingStats;
	private float _pendingSens = 2.0f;
	private object _syncedService;

	private void RefreshSettingsUi()
	{
		foreach (KeyValuePair<float, Button> pair in _scaleButtons)
			pair.Value.SetPressedNoSignal(Math.Abs(pair.Key - _pendingScale) < 0.001f);

		foreach (KeyValuePair<int, Button> pair in _fpsButtons)
			pair.Value.SetPressedNoSignal(pair.Key == _pendingFps);

		_statsCheck.SetPressedNoSignal(_pendingStats);
		_sensSlider.SetValueNoSignal(_pendingSens);
		_sensLabel.Text = "Camera sensitivity: " + _pendingSens.ToString("0.0") + "x";
	}

	private void LoadSettings()
	{
		ConfigFile file = new ConfigFile();
		if (file.Load(SettingsFile) == Error.Ok)
		{
			_pendingScale = (float)file.GetValue("client", "scale", 1.0f).AsDouble();
			_pendingFps = file.GetValue("client", "fps", 60).AsInt32();
			_pendingStats = file.GetValue("client", "stats", false).AsBool();
			_pendingSens = (float)file.GetValue("controls", "sensitivity", 2.0f).AsDouble();

			foreach (int code in file.GetValue("controls", "keys", new Godot.Collections.Array()).AsGodotArray())
				AddCustomKeyButton((Key)code);
		}

		ApplySettings();
		RefreshSettingsUi();
	}

	private void ApplySettings()
	{
		_savedScale = _pendingScale;
		_savedFps = _pendingFps;
		_showStats = _pendingStats;
		_camSens = _pendingSens;

		GetViewport().Scaling3DScale = _savedScale;
		Engine.MaxFps = _savedFps;
		_fpsLabel.Visible = _showStats;

		// Make the game use the same values the next time it reads its settings.
		_syncedService = null;
		SyncGameSettings();
	}

	private void SaveSettings()
	{
		try
		{
			ApplySettings();

			ConfigFile file = new ConfigFile();
			file.SetValue("client", "scale", _savedScale);
			file.SetValue("client", "fps", _savedFps);
			file.SetValue("client", "stats", _showStats);
			file.SetValue("controls", "sensitivity", _camSens);

			Godot.Collections.Array keys = new Godot.Collections.Array();
			foreach (Key key in _customKeys)
				keys.Add((int)key);
			file.SetValue("controls", "keys", keys);

			Error result = file.Save(SettingsFile);
			_saveStatus.Text = result == Error.Ok
				? "Saved: " + ((int)Math.Round(_savedScale * 100)) + "% scale, " + _savedFps + " FPS, sensitivity " + _camSens.ToString("0.0") + "x"
				: "Could not save (" + result + "), but the changes are applied for now";
		}
		catch (Exception e)
		{
			_saveStatus.Text = "Save failed: " + e.Message;
			GD.PrintErr("polyiphone: save settings failed: " + e);
		}
	}

	// The game (Polytoria client) applies its own render scale and FPS cap when it
	// starts, which would undo the values chosen here. Copy them into its settings.
	private void SyncGameSettings()
	{
		try
		{
			Polytoria.Client.Settings.ClientSettingsService service = Polytoria.Client.Settings.ClientSettingsService.Instance;
			if (service == null || ReferenceEquals(service, _syncedService))
				return;

			service.Set(Polytoria.Shared.Settings.SharedSettingKeys.Graphics.RenderScale, _savedScale);
			service.Set(Polytoria.Shared.Settings.SharedSettingKeys.Display.FpsPreset, Polytoria.Shared.Settings.FpsPreset.Custom);
			service.Set(Polytoria.Shared.Settings.SharedSettingKeys.Display.FpsCap, _savedFps);
			_syncedService = service;
		}
		catch (Exception e)
		{
			// The game's settings are not ready yet; try again on the next tick.
			GD.Print("polyiphone: game settings not ready: " + e.Message);
		}
	}

	private void AddCustomKeyButton(Key key)
	{
		if (_customKeys.Contains(key))
			return;

		CircleBtn button = new CircleBtn(24f, key.ToString(), 15);
		button.MouseFilter = Control.MouseFilterEnum.Ignore;
		_root.AddChild(button);
		_customBtns.Add(button);
		_customKeys.Add(key);
		LayoutHud();
	}

	private void OpenWeb()
	{
		if (OS.GetName() == "iOS")
		{
			try
			{
				poly_show_polydroid_web();
				return;
			}
			catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
			{
				// Native WKWebView bridge missing: fall back to Safari instead of crashing.
				GD.PrintErr("polyiphone: native web view unavailable: " + e.Message);
			}
		}

		OS.ShellOpen("https://polytoria.com");
	}

	private static void HideWeb()
	{
		if (OS.GetName() != "iOS")
			return;

		try
		{
			poly_hide_polydroid_web();
		}
		catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
		{
			// Nothing to hide when the native bridge is missing.
		}
	}

	public override void _Process(double delta)
	{
		if (_launcher.Visible || _settings.Visible)
			Input.MouseMode = Input.MouseModeEnum.Visible;

		if (_showStats && _fpsLabel.Visible)
			_fpsLabel.Text = "FPS: " + Engine.GetFramesPerSecond();

		SyncGameButtons();

		if ((_timer += delta) < 0.25 || OS.GetName() != "iOS")
			return;

		_timer = 0;

		try
		{
			IntPtr pointer = poly_pop_deeplink();
			if (pointer != IntPtr.Zero)
			{
				string uri = Marshal.PtrToStringUTF8(pointer) ?? "";
				Marshal.FreeHGlobal(pointer);

				if (!string.IsNullOrEmpty(uri))
					LaunchGame(uri);
			}
		}
		catch
		{
			// Native deeplink polling can fail when the iOS plugin is unavailable.
		}
	}

	private void LaunchGame(string uri)
	{
		string token = uri.Trim();

		if (token.StartsWith("polytoria://", StringComparison.OrdinalIgnoreCase))
			token = token.Substring(12).TrimStart('/');

		// Accept polytoria://client/<token>, polytoria://join/<token> and
		// ...?token=<token>.
		int queryAt = token.IndexOf('?');
		if (queryAt >= 0)
		{
			string query = token.Substring(queryAt + 1);
			token = token.Substring(0, queryAt);
			foreach (string pair in query.Split('&'))
			{
				if (pair.StartsWith("token=", StringComparison.OrdinalIgnoreCase))
					token = Uri.UnescapeDataString(pair.Substring(6));
			}
		}

		// Polytoria game links look like polytoria://<type>/<token>[/<map>]
		// (for example "client", "clientbeta"). The token is the second part.
		string[] parts = token.Split('/', StringSplitOptions.RemoveEmptyEntries);
		if (parts.Length >= 2)
			token = parts[1];
		else if (parts.Length == 1)
			token = parts[0];
		else
			token = "";

		// Look the game entry up first. Hiding the launcher/browser before this
		// would leave a blank screen if the entry cannot be found.
		Node entry = FindEntry(GetTree().Root);
		MethodInfo method = entry?.GetType().GetMethod(
			"Entry",
			BindingFlags.Instance | BindingFlags.Public
		);

		ParameterInfo[] parameters = method?.GetParameters();
		if (entry == null || method == null || parameters == null || parameters.Length != 1)
		{
			GD.PrintErr("polyiphone: ClientEntry.Entry(...) not found; keeping the launcher open.");
			return;
		}

		Type dataType = Nullable.GetUnderlyingType(parameters[0].ParameterType)
			?? parameters[0].ParameterType;

		object data = Activator.CreateInstance(dataType);
		dataType.GetField("Token")?.SetValue(data, token);
		dataType.GetProperty("Token")?.SetValue(data, token);

		_launcher.Visible = false;
		_settings.Visible = false;
		HideWeb();

		try
		{
			method.Invoke(entry, new[] { data });
		}
		catch (TargetInvocationException e)
		{
			GD.PrintErr("polyiphone: failed to start the game: " + e.InnerException?.Message);
			_launcher.Visible = true;
		}
	}

	private static Node FindEntry(Node node)
	{
		if (node.GetType().FullName == "Polytoria.Client.ClientEntry")
			return node;

		foreach (Node child in node.GetChildren())
		{
			Node found = FindEntry(child);
			if (found != null)
				return found;
		}

		return null;
	}

	// Safe-area insets (left, top, right, bottom) in viewport units, so the HUD
	// stays clear of the notch / Dynamic Island and the home indicator.
	private static Vector4 GetSafeInsets(Vector2 viewportSize)
	{
		if (OS.GetName() != "iOS")
			return Vector4.Zero;

		Vector2I windowSize = DisplayServer.WindowGetSize();
		Rect2I safe = DisplayServer.GetDisplaySafeArea();

		if (windowSize.X <= 0 || windowSize.Y <= 0 || safe.Size.X <= 0 || safe.Size.Y <= 0)
			return Vector4.Zero;

		float scaleX = viewportSize.X / windowSize.X;
		float scaleY = viewportSize.Y / windowSize.Y;

		return new Vector4(
			Mathf.Max(0, safe.Position.X) * scaleX,
			Mathf.Max(0, safe.Position.Y) * scaleY,
			Mathf.Max(0, windowSize.X - safe.End.X) * scaleX,
			Mathf.Max(0, windowSize.Y - safe.End.Y) * scaleY
		);
	}

	private void LayoutHud()
	{
		Vector2 viewportSize = GetViewport().GetVisibleRect().Size;
		Vector4 inset = GetSafeInsets(viewportSize);

		float left = inset.X;
		float top = inset.Y;
		float right = viewportSize.X - inset.Z;
		float bottom = viewportSize.Y - inset.W;

		_menuBtn.Position = new Vector2(left + 16f, top + 16f);
		_chatBtn.Position = new Vector2(left + 72f, top + 16f);
		_jumpBtn.Position = new Vector2(right - 96f, bottom - 96f);
		_sprintBtn.Position = new Vector2(right - 180f, bottom - 150f);
		_eBtn.Position = new Vector2(right - 96f, bottom - 190f);
		_fpsLabel.Position = new Vector2((viewportSize.X * 0.5f) - 55f, top + 12f);
		_hotbarRow.Position = new Vector2((viewportSize.X - 144f) * 0.5f, bottom - 62f);

		for (int i = 0; i < _customBtns.Count; i++)
		{
			_customBtns[i].Position = new Vector2(
				right - 180f - (i * 58f),
				bottom - 215f
			);
		}
	}

	public override void _Input(InputEvent e)
	{
		// Remember where every finger is, so two fingers can pinch to zoom.
		if (e is InputEventScreenTouch tracked)
		{
			if (tracked.Pressed)
				_touchPos[tracked.Index] = tracked.Position;
			else
				_touchPos.Remove(tracked.Index);
		}
		else if (e is InputEventScreenDrag trackedDrag && _touchPos.ContainsKey(trackedDrag.Index))
		{
			_touchPos[trackedDrag.Index] = trackedDrag.Position;
		}

		if (e is InputEventScreenTouch touch)
		{
			// Always process releases, even when a menu opened while a finger
			// was holding a control. This prevents stuck movement/jump actions.
			if (!touch.Pressed)
			{
				ReleaseTouch(touch.Index);
				return;
			}

			if (_launcher.Visible || _settings.Visible)
				return;

			// Taps on the game's own buttons, chat box and menu belong to the game.
			if (IsOverGameUi(touch.Position))
				return;

			Vector2 viewportSize = GetViewport().GetVisibleRect().Size;

			if (_jumpIdx == -1 && touch.Position.DistanceTo(_jumpBtn.Position) <= 58f)
			{
				_jumpIdx = touch.Index;
				_jumpBtn.Pressed = true;
				Act("jump", true, 1f);
				GetViewport().SetInputAsHandled();
				return;
			}

			if (touch.Position.DistanceTo(_sprintBtn.Position) <= 38f)
			{
				_sprint = !_sprint;
				_sprintBtn.Pressed = _sprint;
				Act("sprint", _sprint, 1f);
				GetViewport().SetInputAsHandled();
				return;
			}

			if (_eIdx == -1 && touch.Position.DistanceTo(_eBtn.Position) <= 34f)
			{
				_eIdx = touch.Index;
				_eBtn.Pressed = true;
				Act("interact", true, 1f);
				GetViewport().SetInputAsHandled();
				return;
			}

			for (int i = 0; i < _customBtns.Count; i++)
			{
				if (touch.Position.DistanceTo(_customBtns[i].Position) <= 34f)
				{
					_customBtns[i].Pressed = true;
					SendKeyTap(_customKeys[i]);
					GetViewport().SetInputAsHandled();
					return;
				}
			}

			// Let the HBoxContainer's buttons receive their own touch events.
			// Otherwise the same touch may be assigned to camera look/movement.
			if (_hotbarRow.GetGlobalRect().HasPoint(touch.Position))
				return;

			if (_moveIdx == -1 && touch.Position.X < viewportSize.X * 0.45f && touch.Position.Y > 64f)
			{
				_moveIdx = touch.Index;
				_stickCenter = touch.Position;
				_stickBase.Position = _stickKnob.Position = _stickCenter;
				_stickBase.Visible = _stickKnob.Visible = true;
				GetViewport().SetInputAsHandled();
				return;
			}

			// A second finger on the right side, while one finger is already turning the
			// camera, starts a pinch: spread the fingers to zoom in, pinch to zoom out.
			if (_lookIdx != -1 && _pinchIdx == -1 && _touchPos.ContainsKey(_lookIdx)
				&& touch.Position.X >= viewportSize.X * 0.45f && touch.Position.Y > 64f)
			{
				_pinchIdx = touch.Index;
				_pinchLastDist = _touchPos[_lookIdx].DistanceTo(touch.Position);
				_pinchTarget = GetCameraDistance();
				GetViewport().SetInputAsHandled();
				return;
			}

			if (_lookIdx == -1 && touch.Position.X >= viewportSize.X * 0.45f && touch.Position.Y > 64f)
			{
				_lookIdx = touch.Index;
				GetViewport().SetInputAsHandled();
			}
		}
		else if (e is InputEventScreenDrag drag)
		{
			if (_launcher.Visible || _settings.Visible)
				return;

			if (_pinchIdx != -1 && (drag.Index == _pinchIdx || drag.Index == _lookIdx))
			{
				UpdatePinch();
				GetViewport().SetInputAsHandled();
				return;
			}

			if (drag.Index == _moveIdx)
			{
				Vector2 delta = drag.Position - _stickCenter;
				_knobOffset = delta.Length() > MaxR ? delta.Normalized() * MaxR : delta;
				_stickKnob.Position = _stickCenter + _knobOffset;

				Vector2 normalized = _knobOffset / MaxR;
				Act("forward", normalized.Y < -Dead, -normalized.Y);
				Act("backward", normalized.Y > Dead, normalized.Y);
				Act("leftward", normalized.X < -Dead, -normalized.X);
				Act("rightward", normalized.X > Dead, normalized.X);

				GetViewport().SetInputAsHandled();
			}
			else if (drag.Index == _lookIdx)
			{
				Input.ParseInputEvent(new InputEventMouseMotion
				{
					Relative = drag.Relative * _camSens
				});
				GetViewport().SetInputAsHandled();
			}
		}
	}

	// True when a touch lands on the game's own interface (the Polytoria menu
	// button, Chat button, chat box, or the open game menu). Those taps must reach
	// the game, so the joystick and camera-look code skips them.
	private bool IsOverGameUi(Vector2 position)
	{
		if (_menuBtn != null && _menuBtn.IsVisibleInTree() && _menuBtn.GetGlobalRect().HasPoint(position))
			return true;

		if (_chatBtn != null && _chatBtn.IsVisibleInTree() && _chatBtn.GetGlobalRect().HasPoint(position))
			return true;

		try
		{
			Polytoria.Client.UI.CoreUIRoot ui = Polytoria.Client.UI.CoreUIRoot.Singleton;
			if (ui == null || !GodotObject.IsInstanceValid(ui))
				return false;

			if (ui.GameMenu != null && GodotObject.IsInstanceValid(ui.GameMenu) && ui.GameMenu.IsShowing)
				return true;

			// The chat box only counts while it is open.
			Control[] parts = { ui.MenuButton, ui.ChatButton, ui.Chat != null && ui.Chat.IsOn ? ui.Chat : null };
			foreach (Control part in parts)
			{
				if (part != null && GodotObject.IsInstanceValid(part)
					&& part.IsVisibleInTree() && part.GetGlobalRect().HasPoint(position))
					return true;
			}
		}
		catch (Exception)
		{
			// The game UI is not ready yet; treat the touch as a normal control touch.
		}

		return false;
	}

	// Pinch zoom: moving the two fingers apart zooms in, bringing them together
	// zooms out. Zooming all the way in gives first person, as in the game.
	private void UpdatePinch()
	{
		if (!_touchPos.TryGetValue(_lookIdx, out Vector2 a) || !_touchPos.TryGetValue(_pinchIdx, out Vector2 b))
			return;

		float dist = a.DistanceTo(b);
		_pinchTarget -= (dist - _pinchLastDist) * PinchZoomPerPixel;
		_pinchLastDist = dist;
		SetCameraDistance(_pinchTarget);
	}

	private static float GetCameraDistance()
	{
		try
		{
			Polytoria.Client.UI.CoreUIRoot ui = Polytoria.Client.UI.CoreUIRoot.Singleton;
			var cam = ui?.Root?.Environment?.CurrentCamera;
			if (cam != null)
				return cam.Distance;
		}
		catch (Exception)
		{
			// The game is not ready yet.
		}

		return 10f;
	}

	private void SetCameraDistance(float distance)
	{
		try
		{
			Polytoria.Client.UI.CoreUIRoot ui = Polytoria.Client.UI.CoreUIRoot.Singleton;
			var cam = ui?.Root?.Environment?.CurrentCamera;
			if (cam == null)
				return;

			_pinchTarget = Mathf.Clamp(distance, 0f, Mathf.Max(cam.MaxDistance, 1f));
			cam.Distance = _pinchTarget;
		}
		catch (Exception e)
		{
			GD.PrintErr("polyiphone: pinch zoom failed: " + e.Message);
		}
	}

	private void ReleaseTouch(int touchIndex)
	{
		if (touchIndex == _jumpIdx)
		{
			_jumpIdx = -1;
			_jumpBtn.Pressed = false;
			Act("jump", false, 0f);
		}

		if (touchIndex == _eIdx)
		{
			_eIdx = -1;
			_eBtn.Pressed = false;
			Act("interact", false, 0f);
		}

		if (touchIndex == _moveIdx)
		{
			_moveIdx = -1;
			_stickBase.Visible = false;
			_stickKnob.Visible = false;
			Act("forward", false, 0f);
			Act("backward", false, 0f);
			Act("leftward", false, 0f);
			Act("rightward", false, 0f);
		}

		if (touchIndex == _pinchIdx)
			_pinchIdx = -1;

		if (touchIndex == _lookIdx)
		{
			_lookIdx = -1;
			_pinchIdx = -1;
		}

		// Custom buttons send a tap immediately; this only resets their visual state.
		foreach (CircleBtn button in _customBtns)
			button.Pressed = false;
	}

	private static void SendKeyTap(Key key)
	{
		Input.ParseInputEvent(new InputEventKey { Keycode = key, Pressed = true });
		Input.ParseInputEvent(new InputEventKey { Keycode = key, Pressed = false });
	}

	private static void Act(string action, bool pressed, float strength)
	{
		if (action == "sprint")
			Input.ParseInputEvent(new InputEventKey { Keycode = Key.Shift, Pressed = pressed });

		if (action == "interact")
			Input.ParseInputEvent(new InputEventKey { Keycode = Key.E, Pressed = pressed });

		if (!InputMap.HasAction(action))
			return;

		if (pressed)
			Input.ActionPress(action, Mathf.Clamp(strength, 0f, 1f));
		else if (Input.IsActionPressed(action))
			Input.ActionRelease(action);
	}

	// Our own picture for the Menu button: the same bold letter P as the app icon,
	// with three small lines inside its round part. The picture is stored inside
	// the code as text, so no extra file is needed.
	private partial class MenuPIcon : TextureRect
	{
		private const string PngBase64 = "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";

		public MenuPIcon()
		{
			MouseFilter = Control.MouseFilterEnum.Ignore;
			SetAnchorsPreset(Control.LayoutPreset.FullRect);
			OffsetLeft = 4f;
			OffsetTop = 4f;
			OffsetRight = -4f;
			OffsetBottom = -4f;
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
			TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps;

			try
			{
				Image image = new Image();
				if (image.LoadPngFromBuffer(Convert.FromBase64String(PngBase64)) == Error.Ok)
					Texture = ImageTexture.CreateFromImage(image);
			}
			catch (Exception e)
			{
				GD.PrintErr("polyiphone: menu icon failed to load: " + e.Message);
			}
		}
	}

	// Our own speech-bubble picture for the Chat button, drawn in code (no image
	// file and no emoji): a white rounded bubble with a small tail and three dots.
	private partial class ChatBubbleIcon : Control
	{
		public ChatBubbleIcon()
		{
			MouseFilter = Control.MouseFilterEnum.Ignore;
			SetAnchorsPreset(Control.LayoutPreset.FullRect);
		}

		public override void _Draw()
		{
			Vector2 c = Size * 0.5f;
			float u = Mathf.Min(Size.X, Size.Y) / 48f;
			Color white = new Color(1f, 1f, 1f, 1f);
			Color dark = new Color(0.06f, 0.06f, 0.07f, 1f);

			StyleBoxFlat bubble = new StyleBoxFlat { BgColor = white };
			bubble.SetCornerRadiusAll((int)(9f * u));
			DrawStyleBox(bubble, new Rect2(c.X - (14f * u), c.Y - (13f * u), 28f * u, 21f * u));

			DrawColoredPolygon(
				new[]
				{
					new Vector2(c.X - (8f * u), c.Y + (6f * u)),
					new Vector2(c.X - (9f * u), c.Y + (15f * u)),
					new Vector2(c.X + (2f * u), c.Y + (6f * u))
				},
				white
			);

			for (int i = -1; i <= 1; i++)
				DrawCircle(new Vector2(c.X + (i * 7f * u), c.Y - (2.5f * u)), 2.4f * u, dark);
		}
	}

	private partial class CircleDraw : Control
	{
		private readonly float _radius;
		private readonly Color _fill;
		private readonly Color _stroke;

		public CircleDraw(float radius, Color fill, Color stroke)
		{
			_radius = radius;
			_fill = fill;
			_stroke = stroke;
		}

		public override void _Draw()
		{
			DrawCircle(Vector2.Zero, _radius, _fill);
			DrawArc(Vector2.Zero, _radius, 0, Mathf.Tau, 48, _stroke, 2.5f, true);
		}
	}

	private partial class CircleBtn : Control
	{
		private readonly float _radius;
		private readonly string _text;
		private readonly int _fontSize;
		private bool _pressed;

		public bool Pressed
		{
			get => _pressed;
			set
			{
				_pressed = value;
				QueueRedraw();
			}
		}

		public CircleBtn(float radius, string text, int fontSize)
		{
			_radius = radius;
			_text = text;
			_fontSize = fontSize;
		}

		public override void _Draw()
		{
			Color fill = _pressed
				? new Color(1, 1, 1, 0.42f)
				: new Color(0.15f, 0.16f, 0.20f, 0.55f);

			DrawCircle(Vector2.Zero, _radius, fill);
			DrawArc(Vector2.Zero, _radius, 0, Mathf.Tau, 48, new Color(1, 1, 1, 0.55f), 2.5f, true);

			Font font = ThemeDB.FallbackFont;
			Vector2 textSize = font.GetStringSize(
				_text,
				HorizontalAlignment.Center,
				-1,
				_fontSize
			);

			DrawString(
				font,
				new Vector2(-textSize.X * 0.5f, textSize.Y * 0.28f),
				_text,
				HorizontalAlignment.Center,
				-1,
				_fontSize,
				Colors.White
			);
		}
	}
}
