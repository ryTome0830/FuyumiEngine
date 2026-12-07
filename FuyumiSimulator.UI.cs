using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using FontStashSharp;
using FuyumiEngine.Physics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
#if ANDROID
using Microsoft.Xna.Framework.Input.Touch;
#endif
using FontSize = FuyumiEngine.Config.FontSize;


namespace FuyumiEngine;

public partial class FuyumiSimulator
{
    /// <summary>UI・ステージ・グラフのレイアウトパラメータ一括定義</summary>
    static class UiMetrics
    {
        // 全体余白・パネル幅
        public const int OuterMargin = 16;
        public const int PanelGap = 12;
        public const int LeftPanelWidth = 304;
        public const int LeftInnerPadding = 14;
        public const int TopBannerHeight = 88;

        // 右側グラフパネル幅
        public const float RightPanelWidthRatio = 0.255f;
        public const int RightPanelMinWidth = 360;
        public const int RightPanelMaxWidth = 450;
        public const int RightInnerPadding = 14;
        public const int RightHeaderHeight = 40;
        public const int GraphGap = 12;

        // シミュレーションステージの縮尺・原点配置
        public const float StageVisibleDistanceM = 0.60f;
        public const float StageZoomFactor = 0.90f;
        public const float StageMinPixelsPerMeter = 520f;
        public const float MouthOffsetX = 48f;
        public const float MouthHeightRatio = 0.60f;

        // 左パネル内のY座標・部品サイズ
        public const int TitleY = 24;
        public const int BreathSectionHeaderY = 54;
        public const int ExhaleButtonY = 76;
        public const int ExhaleButtonHeight = 38;
        public const int ModeButtonY = 120;
        public const int ModeButtonHeight = 42;
        public const int AutoButtonY = 168;
        public const int AutoButtonHeight = 32;
        public const int VelocitySliderY = 228;
        public const int DiameterSliderY = 274;

        public const int WeatherSectionHeaderY = 302;
        public const int PresetGridStartY = 324;
        public const int PresetButtonHeight = 42;
        public const int PresetButtonGapY = 6;
        public const int TempSliderY = 494;
        public const int HumSliderY = 540;

        public const int SliderHeight = 10;
        public const int ButtonGapX = 8;
        public const int FullScreenButtonHeight = 34;

        public const int CustomSectionHeaderY = 568;
        public const int CustomListStartY = 594;
        public const int CustomItemHeight = 44;
        public const int CustomItemGapY = 6;
        public const int CustomDeleteButtonWidth = 26;
        public const int CustomScrollbarWidth = 5;
    }

    readonly record struct UiLayout(
        Rectangle LeftPanelRect,
        Rectangle TopBannerRect,
        Rectangle RightPanelRect,
        Rectangle LwcGraphRect,
        Rectangle PsychroGraphRect,
        Rectangle StageRect,
        Rectangle CustomListRect,
        Vector2 MouthOrigin,
        float PixelsPerMeter,
        int LeftContentX,
        int LeftContentWidth);

    readonly record struct UiPointerState(
        int X,
        int Y,
        bool IsLeftDown,
        int ScrollWheelValue,
        bool IsTouch);

    readonly record struct WeatherPreset(
        string Name,
        string Summary,
        float AmbientTempC,
        float AmbientHumPct);

    readonly record struct CustomPreset(
        string Name,
        float AmbientTempC,
        float AmbientHumPct,
        float BreathVelocityMs,
        float MouthDiameterMm);

    sealed class UiSlider
    {
        public string Label { get; }
        public string Unit { get; }
        public string Format { get; }
        public float Min { get; }
        public float Max { get; }
        public Rectangle TrackRect { get; set; }
        public Rectangle ValueHitRect { get; set; }
        public Func<float> Getter { get; }
        public Action<float> Setter { get; }
        public bool IsDragging { get; set; }

        public UiSlider(string label, string unit, string format, float min, float max, Func<float> getter, Action<float> setter)
        {
            Label = label;
            Unit = unit;
            Format = format;
            Min = min;
            Max = max;
            Getter = getter;
            Setter = setter;
        }
    }

    sealed class UiButton
    {
        public string Label { get; }
        public string SubLabel { get; }
        public Rectangle Bounds { get; set; }
        public Func<bool> IsSelected { get; }
        public Action OnClick { get; }
        public bool IsHoldAction { get; }

        public UiButton(string label, string subLabel, Func<bool> isSelected, Action onClick, bool isHoldAction = false)
        {
            Label = label;
            SubLabel = subLabel;
            IsSelected = isSelected;
            OnClick = onClick;
            IsHoldAction = isHoldAction;
        }
    }

    FontSystem _fontSystem = null!;
    readonly List<WeatherPreset> _weatherPresets = new();
    readonly List<UiSlider> _sliders = new();
    readonly List<UiButton> _buttons = new();

    UiButton _exhaleHoldButton = null!;
    UiButton _haaButton = null!;
    UiButton _fuuButton = null!;
    UiButton _autoRepeatButton = null!;
    UiButton _fullScreenButton = null!;
    readonly List<UiButton> _weatherPresetButtons = new();
    readonly List<CustomPreset> _customPresets = new();
    string _activeCustomPresetName = string.Empty;
    float _customScrollOffset;
    float _leftPanelScrollOffset;
    bool _leftPanelTouchCandidate;
    bool _isScrollingLeftPanel;
    int _leftPanelTouchStartY;
    float _leftPanelScrollStartOffset;
    bool _customListTouchCandidate;
    bool _isScrollingCustomList;
    int _customListTouchStartY;
    float _customListScrollStartOffset;
    bool _ignoreNextTouchClick;

    UiButton _addPresetButton = null!;
    RasterizerState _scissorRasterizer = null!;

    // 名前入力ダイアログ状態
    bool _isNamingPreset;
    string _namingBuffer = string.Empty;
    Rectangle _modalSaveRect;
    Rectangle _modalCancelRect;

    UiSlider _editingSlider = null!;
    string _sliderInputBuffer = string.Empty;
    bool _sliderInputReplaceOnFirstChar;

    bool IsTextInputActive => _isNamingPreset || _editingSlider != null;

#if ANDROID
    public static float UiScale { get; set; } = 1f;
#else
    const float UiScale = 1f;
#endif

    public Action<string, bool, Action<string>, Action> RequestMobileTextInput { get; set; } =
        static (_, _, _, _) => { };

    static string CustomPresetFilePath =>
#if ANDROID
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "fuyumi_custom_presets.json");
#else
        Path.Combine(AppContext.BaseDirectory, "fuyumi_custom_presets.json");
#endif

    UiPointerState GetPointerInputState()
    {
#if ANDROID
        TouchCollection touches = TouchPanel.GetState();
        foreach (TouchLocation touch in touches)
        {
            if (touch.State is TouchLocationState.Pressed or TouchLocationState.Moved)
            {
                return new(
                    (int)(touch.Position.X / UiScale),
                    (int)(touch.Position.Y / UiScale),
                    true,
                    0,
                    true);
            }
        }

        foreach (TouchLocation touch in touches)
        {
            if (touch.State == TouchLocationState.Released)
            {
                return new(
                    (int)(touch.Position.X / UiScale),
                    (int)(touch.Position.Y / UiScale),
                    false,
                    0,
                    true);
            }
        }

        return new(_prevPointerState.X, _prevPointerState.Y, false, 0, true);
#else
        MouseState mouse = Mouse.GetState();
        return new(mouse.X, mouse.Y, mouse.LeftButton == ButtonState.Pressed, mouse.ScrollWheelValue, false);
#endif
    }

    UiSlider _velocitySlider = null!;
    UiSlider _diameterSlider = null!;
    UiSlider _tempSlider = null!;
    UiSlider _humSlider = null!;

    void CancelUiInteractions()
    {
        foreach (UiSlider slider in _sliders)
        {
            slider.IsDragging = false;
        }
        _editingSlider = null;
    }

    void BeginEditSlider(UiSlider slider)
    {
        _editingSlider = slider;
        _sliderInputBuffer = slider.Getter().ToString(slider.Format, CultureInfo.InvariantCulture);
        _sliderInputReplaceOnFirstChar = true;
        foreach (UiSlider s in _sliders)
        {
            s.IsDragging = false;
        }
#if ANDROID
        RequestMobileSliderInput();
#endif
    }

#if ANDROID
    void RequestMobileSliderInput()
    {
        RequestMobileTextInput(
            _sliderInputBuffer,
            true,
            value => PostToGameThread(() =>
            {
                if (_editingSlider == null)
                {
                    return;
                }

                _sliderInputBuffer = value;
                _sliderInputReplaceOnFirstChar = false;
                if (!CommitSliderInput())
                {
                    RequestMobileSliderInput();
                }
            }),
            () => PostToGameThread(() => _editingSlider = null));
    }
#endif

    bool CommitSliderInput()
    {
        if (_editingSlider == null)
        {
            return true;
        }

        if (!float.TryParse(_sliderInputBuffer, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) ||
            !float.IsFinite(parsed))
        {
            return false;
        }

        float clamped = Math.Clamp(parsed, _editingSlider.Min, _editingSlider.Max);
        _editingSlider.Setter(clamped);
        _activeCustomPresetName = string.Empty;
        _editingSlider = null;
        return true;
    }

    UiLayout ComputeUiLayout(int screenW, int screenH)
    {
        int leftPanelWidth;
        int rightPanelWidth;
#if ANDROID
        leftPanelWidth = Math.Clamp((int)(screenW * 0.28f), 220, UiMetrics.LeftPanelWidth);
        rightPanelWidth = Math.Clamp((int)(screenW * 0.30f), 220, UiMetrics.RightPanelMaxWidth);
#else
        leftPanelWidth = UiMetrics.LeftPanelWidth;
        rightPanelWidth = Math.Clamp(
            (int)(screenW * UiMetrics.RightPanelWidthRatio),
            UiMetrics.RightPanelMinWidth,
            UiMetrics.RightPanelMaxWidth);
#endif

        Rectangle leftPanel = new(
            UiMetrics.OuterMargin,
            UiMetrics.OuterMargin,
            leftPanelWidth,
            screenH - UiMetrics.OuterMargin * 2);

        Rectangle rightPanel = new(
            screenW - UiMetrics.OuterMargin - rightPanelWidth,
            UiMetrics.OuterMargin,
            rightPanelWidth,
            screenH - UiMetrics.OuterMargin * 2);

        int centerLeft = leftPanel.Right + UiMetrics.PanelGap;
        int centerRight = rightPanel.Left - UiMetrics.PanelGap;
#if ANDROID
        int centerW = Math.Max(180, centerRight - centerLeft);
#else
        int centerW = Math.Max(220, centerRight - centerLeft);
#endif

        Rectangle topBanner = new(
            centerLeft,
            UiMetrics.OuterMargin,
            centerW,
            UiMetrics.TopBannerHeight);

        int stageTop = topBanner.Bottom + UiMetrics.PanelGap;
        int stageBottom = screenH - UiMetrics.OuterMargin;
        Rectangle stageRect = new(
            centerLeft,
            stageTop,
            centerW,
            Math.Max(200, stageBottom - stageTop));

        int graphX = rightPanel.X + UiMetrics.RightInnerPadding;
        int graphW = rightPanel.Width - UiMetrics.RightInnerPadding * 2;
        int graphStartY = rightPanel.Y + UiMetrics.RightHeaderHeight;
        int graphTotalH = rightPanel.Bottom - UiMetrics.RightInnerPadding - graphStartY;
        int graphH = Math.Max(120, (graphTotalH - UiMetrics.GraphGap) / 2);

        Rectangle lwcGraph = new(graphX, graphStartY, graphW, graphH);
        Rectangle psychroGraph = new(graphX, graphStartY + graphH + UiMetrics.GraphGap, graphW, graphH);

        float usableStageW = MathF.Max(180f, stageRect.Width - UiMetrics.MouthOffsetX - 24f);
        float rawPixelsPerMeter = usableStageW / UiMetrics.StageVisibleDistanceM;
        float pixelsPerMeter = MathF.Max(UiMetrics.StageMinPixelsPerMeter, rawPixelsPerMeter) * UiMetrics.StageZoomFactor;

        Vector2 mouthOrigin = new(
            stageRect.X + UiMetrics.MouthOffsetX,
            stageRect.Y + stageRect.Height * UiMetrics.MouthHeightRatio);

        int leftContentX = leftPanel.X + UiMetrics.LeftInnerPadding;
        int leftContentW = leftPanel.Width - UiMetrics.LeftInnerPadding * 2;

        int fullScreenY = leftPanel.Bottom - UiMetrics.LeftInnerPadding - UiMetrics.FullScreenButtonHeight;
        int customListH = Math.Max(52, fullScreenY - 8 - UiMetrics.CustomListStartY);
        Rectangle customListRect = new(
            leftContentX,
            UiMetrics.CustomListStartY - (int)_leftPanelScrollOffset,
            leftContentW,
            customListH);

        return new UiLayout(
            leftPanel,
            topBanner,
            rightPanel,
            lwcGraph,
            psychroGraph,
            stageRect,
            customListRect,
            mouthOrigin,
            pixelsPerMeter,
            leftContentX,
            leftContentW);
    }

    void InitializeJapaneseFont()
    {
        _fontSystem = new();

        string localFontDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft",
            "Windows",
            "Fonts");

        string[] fontCandidates =
        [
            @"C:\Windows\Fonts\BIZ-UDGothicR.ttf",
            @"C:\Windows\Fonts\UDDigiKyokashoN-R.ttf",
            @"C:\Windows\Fonts\yumin.ttf",
            Path.Combine(localFontDir, "NotoSansJP-Regular.ttf"),
            Path.Combine(localFontDir, "BIZ-UDGothicR.ttf"),
            "/System/Library/Fonts/Supplemental/Arial Unicode.ttf",
            "/usr/share/fonts/opentype/noto/NotoSansJP-Regular.ttf",
            "/usr/share/fonts/truetype/noto/NotoSansJP-Regular.ttf"
#if ANDROID
            , "/system/fonts/NotoSansCJK-Regular.ttc"
            , "/system/fonts/NotoSansJP-Regular.otf"
#endif
        ];

        foreach (string path in fontCandidates)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                _fontSystem.AddFont(File.ReadAllBytes(path));
                return;
            }
            catch
            {
                // 未対応フォーマットの場合は次の候補へフォールバック
            }
        }

        throw new FileNotFoundException("対応する日本語 .ttf フォントが見つかりませんでした。");
    }

    void InitializeUiControls()
    {
        _weatherPresets.Clear();
        _weatherPresets.Add(new("真冬の朝", "-3℃ / 75%", -3.0f, 75.0f));
        _weatherPresets.Add(new("冬の通学路", "5℃ / 65%", 5.0f, 65.0f));
        _weatherPresets.Add(new("初冬の夕方", "9℃ / 60%", 9.0f, 60.0f));
        _weatherPresets.Add(new("雨上がりの夜", "11℃ / 88%", 11.0f, 88.0f));
        _weatherPresets.Add(new("乾燥した冬晴れ", "3℃ / 25%", 3.0f, 25.0f));
        _weatherPresets.Add(new("春の陽気", "18℃ / 50%", 18.0f, 50.0f));

        _buttons.Clear();
        _weatherPresetButtons.Clear();

        _exhaleHoldButton = new(
            "息を吐く（長押し）",
            string.Empty,
            () => _isExhaling,
            () => { },
            isHoldAction: true);
        _buttons.Add(_exhaleHoldButton);

        _haaButton = new(
            "はー",
            "1.0m/s ・ 35mm",
            () => _activeBreathPresetName == "はー",
            () => ApplyBreathPreset(isFuu: false));
        _buttons.Add(_haaButton);

        _fuuButton = new(
            "ふー",
            "6.5m/s ・ 12mm",
            () => _activeBreathPresetName == "ふー",
            () => ApplyBreathPreset(isFuu: true));
        _buttons.Add(_fuuButton);

        _autoRepeatButton = new(
            "自動リピート",
            string.Empty,
            () => _autoRepeat,
            () =>
            {
                _autoRepeat = !_autoRepeat;
                _autoLoopTimer = 0f;
            });
        _buttons.Add(_autoRepeatButton);

        foreach (WeatherPreset preset in _weatherPresets)
        {
            WeatherPreset captured = preset;
            UiButton btn = new(
                captured.Name,
                captured.Summary,
                () => _activeWeatherPresetName == captured.Name,
                () => ApplyWeatherPreset(captured));

            _weatherPresetButtons.Add(btn);
            _buttons.Add(btn);
        }

        _fullScreenButton = new(
            "全画面切替 (F11)",
            string.Empty,
            () => _graphics.IsFullScreen,
            ToggleFullScreen);
#if !ANDROID
        _buttons.Add(_fullScreenButton);
#endif

        _sliders.Clear();

        _velocitySlider = new("吐出速度 v0", "m/s", "F1", 0.2f, 25.0f, () => _breathVelocityMs, v =>
        {
            _breathVelocityMs = v;
            _activeBreathPresetName = "カスタム";
        });
        _sliders.Add(_velocitySlider);

        _diameterSlider = new("口の直径 d", "mm", "F0", 5f, 60f, () => _mouthDiameterMm, v =>
        {
            _mouthDiameterMm = v;
            _activeBreathPresetName = "カスタム";
        });
        _sliders.Add(_diameterSlider);

        _tempSlider = new("外気温 Ta", "℃", "F1", -50f, 55f, () => _ambientTempC, v =>
        {
            _ambientTempC = v;
            _activeWeatherPresetName = "カスタム";
        });
        _sliders.Add(_tempSlider);

        _humSlider = new("外気湿度 Ha", "%", "F0", 0f, 100f, () => _ambientHumPct, v =>
        {
            _ambientHumPct = v;
            _activeWeatherPresetName = "カスタム";
        });
        _sliders.Add(_humSlider);

        _addPresetButton = new(
            "+",
            string.Empty,
            () => _isNamingPreset,
            OpenPresetNamingDialog);
        _buttons.Add(_addPresetButton);

        _scissorRasterizer = new RasterizerState { ScissorTestEnable = true };
        LoadCustomPresetsFromDisk();

        UiLayout initialLayout = ComputeUiLayout(
            (int)(GraphicsDevice.Viewport.Width / UiScale),
            (int)(GraphicsDevice.Viewport.Height / UiScale));
        ApplyUiLayout(in initialLayout);
    }

    void ApplyUiLayout(in UiLayout layout)
    {
        int x = layout.LeftContentX;
        int fullW = layout.LeftContentWidth;
        int gapX = UiMetrics.ButtonGapX;
        int halfW = (fullW - gapX) / 2;
        int scrollY = -(int)_leftPanelScrollOffset;

        _exhaleHoldButton.Bounds = new Rectangle(x, UiMetrics.ExhaleButtonY + scrollY, fullW, UiMetrics.ExhaleButtonHeight);
        _haaButton.Bounds = new Rectangle(x, UiMetrics.ModeButtonY + scrollY, halfW, UiMetrics.ModeButtonHeight);
        _fuuButton.Bounds = new Rectangle(x + halfW + gapX, UiMetrics.ModeButtonY + scrollY, halfW, UiMetrics.ModeButtonHeight);
        _autoRepeatButton.Bounds = new Rectangle(x, UiMetrics.AutoButtonY + scrollY, fullW, UiMetrics.AutoButtonHeight);
        _addPresetButton.Bounds = new Rectangle(x + fullW - 34, UiMetrics.CustomSectionHeaderY - 3 + scrollY, 34, 22);

        _velocitySlider.TrackRect = new Rectangle(x, UiMetrics.VelocitySliderY + scrollY, fullW, UiMetrics.SliderHeight);
        _diameterSlider.TrackRect = new Rectangle(x, UiMetrics.DiameterSliderY + scrollY, fullW, UiMetrics.SliderHeight);

        for (int i = 0; i < _weatherPresetButtons.Count; i++)
        {
            int col = i % 2;
            int row = i / 2;
            _weatherPresetButtons[i].Bounds = new Rectangle(
                x + col * (halfW + gapX),
                UiMetrics.PresetGridStartY + row * (UiMetrics.PresetButtonHeight + UiMetrics.PresetButtonGapY) + scrollY,
                halfW,
                UiMetrics.PresetButtonHeight);
        }

        _tempSlider.TrackRect = new Rectangle(x, UiMetrics.TempSliderY + scrollY, fullW, UiMetrics.SliderHeight);
        _humSlider.TrackRect = new Rectangle(x, UiMetrics.HumSliderY + scrollY, fullW, UiMetrics.SliderHeight);

        foreach (UiSlider slider in _sliders)
        {
            const int valueBoxW = 88;
            slider.ValueHitRect = new Rectangle(
                slider.TrackRect.Right - valueBoxW,
                slider.TrackRect.Y - 23,
                valueBoxW,
                20);
        }

#if ANDROID
        _fullScreenButton.Bounds = Rectangle.Empty;
#else
        int fullScreenY = layout.LeftPanelRect.Bottom - UiMetrics.LeftInnerPadding - UiMetrics.FullScreenButtonHeight;
        _fullScreenButton.Bounds = new Rectangle(x, fullScreenY, fullW, UiMetrics.FullScreenButtonHeight);
#endif
    }

    void ApplyWeatherPreset(WeatherPreset preset)
    {
        _ambientTempC = preset.AmbientTempC;
        _ambientHumPct = preset.AmbientHumPct;
        _activeWeatherPresetName = preset.Name;
    }

    void OpenPresetNamingDialog()
    {
        _isNamingPreset = true;
        _namingBuffer = string.Empty;
        _isMouseExhaling = false;
        CancelUiInteractions();
#if ANDROID
        RequestMobileTextInput(
            string.Empty,
            false,
            name => PostToGameThread(() =>
            {
                _namingBuffer = name;
                ConfirmSaveCustomPreset();
            }),
            () => PostToGameThread(() => _isNamingPreset = false));
#endif
    }

    void OnWindowTextInput(object sender, TextInputEventArgs e)
    {
        if (_isNamingPreset)
        {
            if (e.Character == '\b')
            {
                if (_namingBuffer.Length > 0)
                {
                    _namingBuffer = _namingBuffer[..^1];
                }
            }
            else if (e.Character == '\r' || e.Character == '\n')
            {
                ConfirmSaveCustomPreset();
            }
            else if (e.Character == '\x1b')
            {
                _isNamingPreset = false;
            }
            else if (!char.IsControl(e.Character) && _namingBuffer.Length < 24)
            {
                _namingBuffer += e.Character;
            }
            return;
        }

        if (_editingSlider == null)
        {
            return;
        }

        char ch = e.Character;
        if (ch == '\b')
        {
            if (_sliderInputReplaceOnFirstChar)
            {
                _sliderInputBuffer = string.Empty;
                _sliderInputReplaceOnFirstChar = false;
                return;
            }
            _sliderInputReplaceOnFirstChar = false;
            if (_sliderInputBuffer.Length > 0)
            {
                _sliderInputBuffer = _sliderInputBuffer[..^1];
            }
        }
        else if (ch == '\r' || ch == '\n')
        {
            CommitSliderInput();
        }
        else if (ch == '\x1b')
        {
            _editingSlider = null;
        }
        else if (ch is >= '0' and <= '9')
        {
            if (_sliderInputReplaceOnFirstChar)
            {
                _sliderInputBuffer = string.Empty;
                _sliderInputReplaceOnFirstChar = false;
            }
            if (_sliderInputBuffer.Length < 10)
            {
                _sliderInputBuffer += ch;
            }
        }
        else if (ch == '.')
        {
            if (_sliderInputReplaceOnFirstChar)
            {
                _sliderInputBuffer = "0";
                _sliderInputReplaceOnFirstChar = false;
            }
            if (!_sliderInputBuffer.Contains('.') && _sliderInputBuffer.Length < 10)
            {
                _sliderInputBuffer = string.IsNullOrEmpty(_sliderInputBuffer) ? "0." : _sliderInputBuffer + ".";
            }
        }
        else if (ch == '-' && _editingSlider.Min < 0f)
        {
            if (_sliderInputReplaceOnFirstChar)
            {
                _sliderInputBuffer = "-";
                _sliderInputReplaceOnFirstChar = false;
            }
            else if (_sliderInputBuffer.Length == 0)
            {
                _sliderInputBuffer = "-";
            }
        }
    }

    void ConfirmSaveCustomPreset()
    {
        string name = _namingBuffer.Trim();
        if (string.IsNullOrEmpty(name))
        {
            name = $"カスタム {_customPresets.Count + 1}";
        }

        CustomPreset preset = new(
            name,
            _ambientTempC,
            _ambientHumPct,
            _breathVelocityMs,
            _mouthDiameterMm);

        _customPresets.Add(preset);
        _activeCustomPresetName = name;
        _activeWeatherPresetName = name;
        _activeBreathPresetName = name;
        _isNamingPreset = false;

        SaveCustomPresetsToDisk();

        // 追加した末尾が見えるよう一番下へスクロール
        _customScrollOffset = float.MaxValue;
    }

    void ApplyCustomPreset(CustomPreset preset)
    {
        _ambientTempC = preset.AmbientTempC;
        _ambientHumPct = preset.AmbientHumPct;
        _breathVelocityMs = preset.BreathVelocityMs;
        _mouthDiameterMm = preset.MouthDiameterMm;

        _activeCustomPresetName = preset.Name;
        _activeWeatherPresetName = preset.Name;
        _activeBreathPresetName = preset.Name;
    }

    void DeleteCustomPreset(int index)
    {
        if (index < 0 || index >= _customPresets.Count)
        {
            return;
        }

        if (_activeCustomPresetName == _customPresets[index].Name)
        {
            _activeCustomPresetName = string.Empty;
        }

        _customPresets.RemoveAt(index);
        SaveCustomPresetsToDisk();
    }

    void SaveCustomPresetsToDisk()
    {
        try
        {
            JsonSerializerOptions options = new() { WriteIndented = true };
            string json = JsonSerializer.Serialize(_customPresets, options);
            File.WriteAllText(CustomPresetFilePath, json);
        }
        catch
        {
            // 書き込み権限がない環境でもアプリ自体は継続動作させる
        }
    }

    void LoadCustomPresetsFromDisk()
    {
        _customPresets.Clear();
        try
        {
            if (!File.Exists(CustomPresetFilePath))
            {
                return;
            }

            string json = File.ReadAllText(CustomPresetFilePath);
            List<CustomPreset> loaded = JsonSerializer.Deserialize<List<CustomPreset>>(json);
            if (loaded != null)
            {
                _customPresets.AddRange(loaded);
            }
        }
        catch
        {
            // 破損時は空リストから開始
        }
    }

    float GetCustomListMaxScroll(int visibleHeight)
    {
        if (_customPresets.Count == 0)
        {
            return 0f;
        }

        float totalHeight = _customPresets.Count * (UiMetrics.CustomItemHeight + UiMetrics.CustomItemGapY) - UiMetrics.CustomItemGapY;
        return MathF.Max(0f, totalHeight - visibleHeight);
    }

    static int GetLeftPanelMaxScroll(in UiLayout layout)
    {
        int contentBottom = UiMetrics.CustomListStartY + layout.CustomListRect.Height;
        int visibleBottom = layout.LeftPanelRect.Bottom - UiMetrics.LeftInnerPadding;
        return Math.Max(0, contentBottom - visibleBottom);
    }

    void UpdateUiControls(UiPointerState pointer, in UiLayout layout)
    {
        bool leftPressed = pointer.IsLeftDown && !_prevPointerState.IsLeftDown;
        bool leftReleased = !pointer.IsLeftDown && _prevPointerState.IsLeftDown;
        bool leftDown = pointer.IsLeftDown;
        Point cursor = new(pointer.X, pointer.Y);

        // 名前入力ダイアログ表示中はダイアログ操作のみ受け付ける
        if (_isNamingPreset)
        {
            _isMouseExhaling = false;
            if (!pointer.IsTouch && leftPressed)
            {
                if (_modalSaveRect.Contains(cursor))
                {
                    ConfirmSaveCustomPreset();
                }
                else if (_modalCancelRect.Contains(cursor))
                {
                    _isNamingPreset = false;
                }
            }
            return;
        }

        Rectangle listRect = layout.CustomListRect;
        Rectangle visibleListRect = Rectangle.Intersect(listRect, layout.LeftPanelRect);
        float maxScroll = GetCustomListMaxScroll(listRect.Height);
        _customScrollOffset = Math.Clamp(_customScrollOffset, 0f, maxScroll);
        int maxPanelScroll = GetLeftPanelMaxScroll(in layout);
        _leftPanelScrollOffset = Math.Clamp(_leftPanelScrollOffset, 0f, maxPanelScroll);

        if (pointer.IsTouch && leftPressed)
        {
            _ignoreNextTouchClick = false;
            _leftPanelTouchCandidate = false;
            _customListTouchCandidate = false;
            _isScrollingLeftPanel = false;
            _isScrollingCustomList = false;

            if (visibleListRect.Contains(cursor))
            {
                _customListTouchCandidate = true;
                _customListTouchStartY = pointer.Y;
                _customListScrollStartOffset = _customScrollOffset;
            }
            else if (layout.LeftPanelRect.Contains(cursor))
            {
                bool onSlider = false;
                foreach (UiSlider slider in _sliders)
                {
                    Rectangle hitArea = new(
                        slider.TrackRect.X - 8,
                        slider.TrackRect.Y - 6,
                        slider.TrackRect.Width + 16,
                        slider.TrackRect.Height + 16);
                    if (slider.ValueHitRect.Contains(cursor) || hitArea.Contains(cursor))
                    {
                        onSlider = true;
                        break;
                    }
                }

                if (!onSlider)
                {
                    _leftPanelTouchCandidate = true;
                    _leftPanelTouchStartY = pointer.Y;
                    _leftPanelScrollStartOffset = _leftPanelScrollOffset;
                }
            }
        }

        if (pointer.IsTouch && leftDown)
        {
            if (_leftPanelTouchCandidate)
            {
                int dragDistance = pointer.Y - _leftPanelTouchStartY;
                if (!_isScrollingLeftPanel && Math.Abs(dragDistance) >= 8)
                {
                    _isScrollingLeftPanel = true;
                    _ignoreNextTouchClick = true;
                }
                if (_isScrollingLeftPanel)
                {
                    _leftPanelScrollOffset = Math.Clamp(_leftPanelScrollStartOffset - dragDistance, 0f, maxPanelScroll);
                }
            }
            else if (_customListTouchCandidate)
            {
                int dragDistance = pointer.Y - _customListTouchStartY;
                if (!_isScrollingCustomList && Math.Abs(dragDistance) >= 8)
                {
                    _isScrollingCustomList = true;
                    _ignoreNextTouchClick = true;
                }
                if (_isScrollingCustomList)
                {
                    _customScrollOffset = Math.Clamp(_customListScrollStartOffset - dragDistance, 0f, maxScroll);
                }
            }
        }

        bool click = pointer.IsTouch ? leftReleased : leftPressed;
        if (pointer.IsTouch && click && _ignoreNextTouchClick)
        {
            click = false;
            _ignoreNextTouchClick = false;
        }

        if (leftPressed && _editingSlider != null && !_editingSlider.ValueHitRect.Contains(cursor) && !CommitSliderInput())
        {
            return;
        }

        bool holdingExhaleBtn = leftDown && _exhaleHoldButton.Bounds.Contains(cursor);
        bool holdingStage = leftDown && layout.StageRect.Contains(cursor);
        _isMouseExhaling = holdingExhaleBtn || holdingStage;

        if (click)
        {
            foreach (UiButton btn in _buttons)
            {
                if (!btn.IsHoldAction && btn.Bounds.Contains(cursor))
                {
                    btn.OnClick();
                    break;
                }
            }
        }

        foreach (UiSlider slider in _sliders)
        {
            if (leftPressed && slider.ValueHitRect.Contains(cursor))
            {
                BeginEditSlider(slider);
                continue;
            }

            Rectangle hitArea = new(
                slider.TrackRect.X - 8,
                slider.TrackRect.Y - 6,
                slider.TrackRect.Width + 16,
                slider.TrackRect.Height + 16);

            if (leftPressed && hitArea.Contains(cursor))
            {
                slider.IsDragging = true;
            }

            if (!leftDown)
            {
                slider.IsDragging = false;
            }

            if (slider.IsDragging)
            {
                float ratio = Math.Clamp((pointer.X - slider.TrackRect.X) / (float)slider.TrackRect.Width, 0f, 1f);
                float newVal = MathHelper.Lerp(slider.Min, slider.Max, ratio);
                slider.Setter(newVal);
                _activeCustomPresetName = string.Empty;
            }
        }

        // カスタムプリセット領域のホイールスクロール＆クリック判定
        if (visibleListRect.Contains(cursor))
        {
            int wheelDelta = pointer.ScrollWheelValue - _prevPointerState.ScrollWheelValue;
            if (wheelDelta != 0)
            {
                _customScrollOffset = Math.Clamp(_customScrollOffset - wheelDelta * 0.25f, 0f, maxScroll);
            }

            if (click)
            {
                int itemWidth = listRect.Width - (maxScroll > 0f ? UiMetrics.CustomScrollbarWidth + 4 : 0);
                for (int i = 0; i < _customPresets.Count; i++)
                {
                    int itemY = listRect.Y + i * (UiMetrics.CustomItemHeight + UiMetrics.CustomItemGapY) - (int)_customScrollOffset;
                    Rectangle itemRect = new(listRect.X, itemY, itemWidth, UiMetrics.CustomItemHeight);
                    if (!itemRect.Contains(cursor))
                    {
                        continue;
                    }

                    Rectangle deleteRect = new(
                        itemRect.Right - UiMetrics.CustomDeleteButtonWidth,
                        itemRect.Y,
                        UiMetrics.CustomDeleteButtonWidth,
                        itemRect.Height);

                    if (deleteRect.Contains(cursor))
                    {
                        DeleteCustomPreset(i);
                    }
                    else
                    {
                        ApplyCustomPreset(_customPresets[i]);
                    }
                    break;
                }
            }
        }

        if (leftReleased)
        {
            _leftPanelTouchCandidate = false;
            _customListTouchCandidate = false;
            _isScrollingLeftPanel = false;
            _isScrollingCustomList = false;
        }
    }

    void DrawAllUiPanels(in UiLayout layout, in PlumeMetrics metrics)
    {
        DrawLeftControlPanel(in layout);
        DrawTopCenterStatusBanner(layout.TopBannerRect, in metrics);
        DrawRightAnalyticsPanel(in layout);
        DrawCustomPresetList(in layout);

        if (_isNamingPreset)
        {
#if !ANDROID
            DrawPresetNamingModal();
#endif
        }
    }

    void DrawCustomPresetList(in UiLayout layout)
    {
        Rectangle listRect = layout.CustomListRect;
        Rectangle visibleListRect = Rectangle.Intersect(listRect, layout.LeftPanelRect);
        _spriteBatch.Draw(_pixelTexture, visibleListRect, new Color(16, 22, 36, 200));
        DrawRectOutline(visibleListRect, 1f, new Color(75, 105, 145, 100));

        if (_customPresets.Count == 0)
        {
            DrawFittedText(
                "右上の「+」で現在の状態を保存",
                new Vector2(visibleListRect.X + 10f, visibleListRect.Y + (visibleListRect.Height - 16f) * 0.5f),
                visibleListRect.Width - 20f,
                FontSize.Text4,
                new Color(145, 165, 195));
            return;
        }

        // スクロール領域外へのはみ出しを防止するためシザークリッピングへ切替
        _spriteBatch.End();

        Rectangle prevScissor = GraphicsDevice.ScissorRectangle;
        Rectangle logicalViewport = new(
            0,
            0,
            (int)(GraphicsDevice.Viewport.Width / UiScale),
            (int)(GraphicsDevice.Viewport.Height / UiScale));
        Rectangle clippedScissor = Rectangle.Intersect(
            Rectangle.Intersect(listRect, layout.LeftPanelRect),
            logicalViewport);
        GraphicsDevice.ScissorRectangle = ToDeviceRectangle(clippedScissor);

        _spriteBatch.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            SamplerState.LinearClamp,
            null,
            _scissorRasterizer,
            transformMatrix: Matrix.CreateScale(UiScale));

        UiPointerState pointer = GetPointerInputState();
        Point cursor = new(pointer.X, pointer.Y);
        bool cursorInList = !_isNamingPreset &&
            (!pointer.IsTouch || pointer.IsLeftDown) &&
            Rectangle.Intersect(listRect, layout.LeftPanelRect).Contains(cursor);

        float maxScroll = GetCustomListMaxScroll(listRect.Height);
        int itemWidth = listRect.Width - (maxScroll > 0f ? UiMetrics.CustomScrollbarWidth + 6 : 4);

        for (int i = 0; i < _customPresets.Count; i++)
        {
            CustomPreset preset = _customPresets[i];
            int itemY = listRect.Y + 2 + i * (UiMetrics.CustomItemHeight + UiMetrics.CustomItemGapY) - (int)_customScrollOffset;
            Rectangle itemRect = new(listRect.X + 2, itemY, itemWidth, UiMetrics.CustomItemHeight);

            if (itemRect.Bottom < listRect.Top || itemRect.Top > listRect.Bottom)
            {
                continue;
            }

            Rectangle deleteRect = new(
                itemRect.Right - UiMetrics.CustomDeleteButtonWidth,
                itemRect.Y,
                UiMetrics.CustomDeleteButtonWidth,
                itemRect.Height);

            bool selected = _activeCustomPresetName == preset.Name;
            bool hovered = cursorInList && itemRect.Contains(cursor);
            bool deleteHovered = cursorInList && deleteRect.Contains(cursor);

            Color fill = selected
                ? new Color(35, 115, 175, 235)
                : hovered
                    ? new Color(38, 52, 76, 230)
                    : new Color(24, 34, 52, 220);

            Color border = selected ? new Color(135, 235, 255, 255) : new Color(90, 120, 160, 120);

            _spriteBatch.Draw(_pixelTexture, itemRect, fill);
            DrawRectOutline(itemRect, selected ? 1.5f : 1f, border);

            // 削除ボタン（×）
            Color delBg = deleteHovered ? new Color(195, 65, 75, 230) : new Color(45, 55, 75, 160);
            _spriteBatch.Draw(_pixelTexture, deleteRect, delBg);
            DrawCenteredText("×", deleteRect, FontSize.Text3, deleteHovered ? Color.White : new Color(190, 200, 215));

            // プリセット名＆条件サマリー
            float textMaxW = itemRect.Width - UiMetrics.CustomDeleteButtonWidth - 12f;
            string summary = $"{preset.AmbientTempC:F1}℃ / {preset.AmbientHumPct:F0}% ・ {preset.BreathVelocityMs:F1}m/s";
            DrawFittedText(preset.Name, new Vector2(itemRect.X + 7f, itemRect.Y + 4f), textMaxW, FontSize.Text3, Color.White);
            DrawFittedText(summary, new Vector2(itemRect.X + 7f, itemRect.Y + 23f), textMaxW, FontSize.Text4, new Color(185, 215, 240));
        }

        // スクロールバー描画
        if (maxScroll > 0f)
        {
            float totalContentH = listRect.Height + maxScroll;
            float thumbRatio = Math.Clamp(listRect.Height / totalContentH, 0.15f, 1f);
            int thumbH = Math.Max(18, (int)(listRect.Height * thumbRatio));
            int trackTravel = listRect.Height - thumbH;
            int thumbY = listRect.Y + (int)((_customScrollOffset / maxScroll) * trackTravel);

            Rectangle thumbRect = new(
                listRect.Right - UiMetrics.CustomScrollbarWidth - 2,
                thumbY,
                UiMetrics.CustomScrollbarWidth,
                thumbH);
            _spriteBatch.Draw(_pixelTexture, thumbRect, new Color(120, 175, 225, 190));
        }

        _spriteBatch.End();
        GraphicsDevice.ScissorRectangle = prevScissor;

        // 通常の SpriteBatch 状態に復帰
        _spriteBatch.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            SamplerState.LinearClamp,
            null,
            null,
            transformMatrix: Matrix.CreateScale(UiScale));
    }

    void DrawPresetNamingModal()
    {
        int screenW = (int)(GraphicsDevice.Viewport.Width / UiScale);
        int screenH = (int)(GraphicsDevice.Viewport.Height / UiScale);

        // 背景暗幕
        _spriteBatch.Draw(_pixelTexture, new Rectangle(0, 0, screenW, screenH), new Color(5, 8, 15, 180));

        int boxW = 420;
        int boxH = 176;
        Rectangle box = new((screenW - boxW) / 2, (screenH - boxH) / 2, boxW, boxH);

        _spriteBatch.Draw(_pixelTexture, box, new Color(18, 26, 44, 250));
        DrawRectOutline(box, 2f, new Color(125, 225, 255, 255));

        DrawJapaneseText("現在の状態をプリセット保存", new Vector2(box.X + 18f, box.Y + 14f), FontSize.Text2, Color.White);

        string condInfo = $"条件: {_ambientTempC:F1}℃ / {_ambientHumPct:F0}% ｜ 速度 {_breathVelocityMs:F1}m/s ・ 口径 {_mouthDiameterMm:F0}mm";
        DrawFittedText(condInfo, new Vector2(box.X + 18f, box.Y + 44f), boxW - 36f, FontSize.Text4, new Color(175, 210, 240));

        // テキスト入力欄
        Rectangle inputRect = new(box.X + 18, box.Y + 70, boxW - 36, 36);
        _spriteBatch.Draw(_pixelTexture, inputRect, new Color(10, 15, 26, 255));
        DrawRectOutline(inputRect, 1.5f, new Color(110, 210, 250, 230));

        bool blink = ((int)(DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond / 500) % 2) == 0;
        string displayText = string.IsNullOrEmpty(_namingBuffer)
            ? (blink ? "|" : "例: サハラ砂漠")
            : _namingBuffer + (blink ? "|" : string.Empty);

        Color textColor = string.IsNullOrEmpty(_namingBuffer) ? new Color(120, 140, 170) : Color.White;
        DrawFittedText(displayText, new Vector2(inputRect.X + 10f, inputRect.Y + 8f), inputRect.Width - 20f, FontSize.Text3, textColor);

        // 保存・キャンセルボタン
        UiPointerState pointer = GetPointerInputState();
        Point cursor = new(pointer.X, pointer.Y);

        int btnW = (boxW - 48) / 2;
        _modalCancelRect = new Rectangle(box.X + 18, box.Y + 122, btnW, 36);
        _modalSaveRect = new Rectangle(box.X + 30 + btnW, box.Y + 122, btnW, 36);

        bool cancelHover = _modalCancelRect.Contains(cursor);
        bool saveHover = _modalSaveRect.Contains(cursor);

        _spriteBatch.Draw(_pixelTexture, _modalCancelRect, cancelHover ? new Color(65, 78, 102) : new Color(42, 52, 72));
        DrawRectOutline(_modalCancelRect, 1f, new Color(120, 145, 180));
        DrawCenteredText("キャンセル (Esc)", _modalCancelRect, FontSize.Text4, Color.White);

        _spriteBatch.Draw(_pixelTexture, _modalSaveRect, saveHover ? new Color(45, 155, 215) : new Color(32, 120, 180));
        DrawRectOutline(_modalSaveRect, 1.5f, new Color(140, 235, 255));
        DrawCenteredText("保存 (Enter)", _modalSaveRect, FontSize.Text4, Color.White);
    }

    void DrawLeftControlPanel(in UiLayout layout)
    {
        Rectangle panel = layout.LeftPanelRect;
        _spriteBatch.Draw(_pixelTexture, panel, new Color(11, 16, 28, 228));
        DrawRectOutline(panel, 1.5f, new Color(100, 145, 195, 110));

        _spriteBatch.End();
        Rectangle prevScissor = GraphicsDevice.ScissorRectangle;
        GraphicsDevice.ScissorRectangle = ToDeviceRectangle(Rectangle.Intersect(
            panel,
            new Rectangle(
                0,
                0,
                (int)(GraphicsDevice.Viewport.Width / UiScale),
                (int)(GraphicsDevice.Viewport.Height / UiScale))));
        _spriteBatch.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            SamplerState.LinearClamp,
            null,
            _scissorRasterizer,
            transformMatrix: Matrix.CreateScale(UiScale));

        float x = layout.LeftContentX;
        float contentW = layout.LeftContentWidth;
        float scrollY = _leftPanelScrollOffset;

        DrawFittedText("冬味シミュレーター", new Vector2(x, UiMetrics.TitleY - scrollY), contentW, FontSize.Text1, Color.White);
        DrawJapaneseText("■ 呼吸コントロール", new Vector2(x, UiMetrics.BreathSectionHeaderY - scrollY), FontSize.Text2, new Color(185, 205, 230));
        DrawJapaneseText("■ 気象プリセット", new Vector2(x, UiMetrics.WeatherSectionHeaderY - scrollY), FontSize.Text2, new Color(185, 205, 230));
        DrawJapaneseText("■ カスタムプリセット", new Vector2(x, UiMetrics.CustomSectionHeaderY - scrollY), FontSize.Text2, new Color(185, 205, 230));
        
        UiPointerState pointer = GetPointerInputState();
        Point cursor = new(pointer.X, pointer.Y);

        foreach (UiButton btn in _buttons)
        {
            bool selected = btn.IsSelected();
            bool hovered = (!pointer.IsTouch || pointer.IsLeftDown) && btn.Bounds.Contains(cursor);

            Color fill = selected
                ? (btn.IsHoldAction ? new Color(40, 145, 195, 245) : new Color(35, 115, 175, 235))
                : hovered
                    ? new Color(38, 52, 76, 230)
                    : new Color(24, 34, 52, 220);

            Color border = selected ? new Color(135, 235, 255, 255) : new Color(90, 120, 160, 120);

            _spriteBatch.Draw(_pixelTexture, btn.Bounds, fill);
            DrawRectOutline(btn.Bounds, selected ? 2f : 1f, border);

            if (string.IsNullOrEmpty(btn.SubLabel))
            {
                DrawCenteredText(btn.Label, btn.Bounds, 14, Color.White);
            }
            else
            {
                float innerMaxW = btn.Bounds.Width - 14f;
                DrawFittedText(btn.Label, new Vector2(btn.Bounds.X + 7f, btn.Bounds.Y + 4f), innerMaxW, FontSize.Text3, Color.White);
                DrawFittedText(btn.SubLabel, new Vector2(btn.Bounds.X + 7f, btn.Bounds.Y + 22f), innerMaxW, FontSize.Text4, new Color(185, 215, 240));
            }
        }

        foreach (UiSlider slider in _sliders)
        {
            float val = slider.Getter();
            float ratio = Math.Clamp((val - slider.Min) / (slider.Max - slider.Min), 0f, 1f);
            bool isEditing = _editingSlider == slider;
            bool isValHovered = !_isNamingPreset && (!pointer.IsTouch || pointer.IsLeftDown) && slider.ValueHitRect.Contains(cursor);

            DrawJapaneseText(slider.Label, new Vector2(slider.TrackRect.X, slider.TrackRect.Y - 20f), FontSize.Text3, new Color(220, 232, 248));

            Rectangle valBox = slider.ValueHitRect;
            if (isEditing)
            {
                _spriteBatch.Draw(_pixelTexture, valBox, new Color(10, 16, 30, 255));
                bool validInput =
                    float.TryParse(_sliderInputBuffer, NumberStyles.Float, CultureInfo.InvariantCulture, out float editValue) &&
                    float.IsFinite(editValue);
                DrawRectOutline(valBox, 1.5f, validInput ? new Color(130, 235, 255, 255) : new Color(255, 110, 110, 255));

                string editStr = _sliderInputBuffer;
                if (_sliderInputReplaceOnFirstChar && !string.IsNullOrEmpty(_sliderInputBuffer))
                {
                    float selectionWidth = MathF.Min(valBox.Width - 8f, MeasureJapaneseText(_sliderInputBuffer, FontSize.Text4) + 4f);
                    _spriteBatch.Draw(
                        _pixelTexture,
                        new Rectangle((int)(valBox.Right - selectionWidth - 4f), valBox.Y + 2, (int)selectionWidth, valBox.Height - 4),
                        new Color(45, 130, 195, 170));
                }

                float editWidth = MeasureJapaneseText(editStr, FontSize.Text4);
                DrawJapaneseText(editStr, new Vector2(valBox.Right - editWidth - 5f, valBox.Y + 2f), FontSize.Text4, Color.White);
            }
            else
            {
                if (isValHovered)
                {
                    _spriteBatch.Draw(_pixelTexture, valBox, new Color(34, 48, 72, 230));
                    DrawRectOutline(valBox, 1f, new Color(110, 185, 235, 190));
                }
                else
                {
                    _spriteBatch.Draw(_pixelTexture, valBox, new Color(20, 30, 48, 170));
                    DrawRectOutline(valBox, 1f, new Color(75, 105, 145, 90));
                }

                string valText = $"{val.ToString(slider.Format, CultureInfo.InvariantCulture)} {slider.Unit}";
                float valWidth = MeasureJapaneseText(valText, FontSize.Text4);
                DrawJapaneseText(valText, new Vector2(valBox.Right - valWidth - 5f, valBox.Y + 2f), FontSize.Text4, new Color(130, 230, 255));
            }

            _spriteBatch.Draw(_pixelTexture, slider.TrackRect, new Color(36, 48, 70, 255));
            Rectangle fillRect = new(slider.TrackRect.X, slider.TrackRect.Y, (int)(slider.TrackRect.Width * ratio), slider.TrackRect.Height);
            _spriteBatch.Draw(_pixelTexture, fillRect, new Color(95, 205, 250, 255));

            int knobX = slider.TrackRect.X + (int)(slider.TrackRect.Width * ratio) - 6;
            Rectangle knobRect = new(knobX, slider.TrackRect.Y - 4, 12, slider.TrackRect.Height + 8);
            _spriteBatch.Draw(_pixelTexture, knobRect, slider.IsDragging ? Color.White : new Color(210, 245, 255));
        }

        _spriteBatch.End();
        GraphicsDevice.ScissorRectangle = prevScissor;
        _spriteBatch.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            SamplerState.LinearClamp,
            null,
            null,
            transformMatrix: Matrix.CreateScale(UiScale));
    }

    void DrawTopCenterStatusBanner(Rectangle banner, in PlumeMetrics metrics)
    {
        _spriteBatch.Draw(_pixelTexture, banner, new Color(11, 16, 28, 220));
        DrawRectOutline(banner, 1.5f, new Color(100, 145, 195, 110));

        (string rankLabel, Color rankColor) = metrics.PeakOpticalDepth switch
        {
            >= FuyumiTauThresholdDense => ("★★★★★ 特濃冬味", new Color(120, 255, 190)),
            >= FuyumiTauThresholdClear => ("★★★☆☆ しっかり冬味", new Color(135, 225, 255)),
            >= FuyumiTauThresholdFaint => ("★☆☆☆☆ ほのかな冬味", new Color(245, 220, 130)),
            _ => ("☆☆☆☆☆ 冬味なし", new Color(175, 185, 200))
        };

        float textX = banner.X + 14f;
        float maxW = banner.Width - 28f;

        DrawFittedText($"判定: {rankLabel}", new Vector2(textX, banner.Y + 10f), maxW, FontSize.Text2, rankColor);
        DrawFittedText(
            $"光学的厚さ τ: {metrics.PeakOpticalDepth:F3} (コントラスト {metrics.PeakContrastPct:F1}%) ｜ Peak LWC: {metrics.PeakLwc:F3} g/m³",
            new Vector2(textX, banner.Y + 36f),
            maxW,
            FontSize.Text3,
            new Color(170, 235, 255));
        DrawFittedText(
            $"呼吸: {_activeBreathPresetName} ({_breathVelocityMs:F1}m/s, {_mouthDiameterMm:F0}mm) ｜ 気象: {_activeWeatherPresetName} ({_ambientTempC:F1}℃, {_ambientHumPct:F0}%)",
            new Vector2(textX, banner.Y + 58f),
            maxW,
            FontSize.Text3,
            new Color(210, 225, 245));
    }

    void DrawRightAnalyticsPanel(in UiLayout layout)
    {
        Rectangle panel = layout.RightPanelRect;
        _spriteBatch.Draw(_pixelTexture, panel, new Color(11, 16, 28, 228));
        DrawRectOutline(panel, 1.5f, new Color(100, 145, 195, 110));

        DrawJapaneseText("物理プロファイル解析", new Vector2(panel.X + UiMetrics.RightInnerPadding, panel.Y + 10f), FontSize.Text2, Color.White);

        DrawLwcComparisonGraph(layout.LwcGraphRect);
        DrawSaturationCurveGraph(layout.PsychroGraphRect);
    }

    static float ComputeNiceLwcMax(float rawPeak)
    {
        float padded = MathF.Max(0.10f, rawPeak * 1.15f);
        float step = padded switch
        {
            <= 0.25f => 0.05f,
            <= 1.20f => 0.20f,
            <= 3.00f => 0.50f,
            _ => 1.00f
        };
        return MathF.Ceiling(padded / step) * step;
    }

    void DrawLwcComparisonGraph(Rectangle box)
    {
        _spriteBatch.Draw(_pixelTexture, box, new Color(16, 24, 40, 235));
        DrawRectOutline(box, 1f, new Color(90, 130, 175, 110));

        DrawFittedText("① 距離別 LWC比較（実線: 実LWC / 点線: 平衡LWC）", new Vector2(box.X + 10f, box.Y + 8f), box.Width - 20f, FontSize.Text3, Color.White);
        DrawFittedText("水色: はー / 橙: ふー / 緑: 現在設定", new Vector2(box.X + 10f, box.Y + 25f), box.Width - 20f, FontSize.Text4, new Color(180, 205, 230));

        float plotX = box.X + 44f;
        float plotY = box.Y + 46f;
        float plotW = box.Width - 58f;
        float plotH = box.Height - 76f;

        DrawLine(new Vector2(plotX, plotY + plotH), new Vector2(plotX + plotW, plotY + plotH), 1.5f, new Color(255, 255, 255, 90));
        DrawLine(new Vector2(plotX, plotY), new Vector2(plotX, plotY + plotH), 1.5f, new Color(255, 255, 255, 90));

        const int sampleCount = 72;
        Span<PlumeSample> haaProfile = stackalloc PlumeSample[sampleCount];
        Span<PlumeSample> fuuProfile = stackalloc PlumeSample[sampleCount];
        Span<PlumeSample> curProfile = stackalloc PlumeSample[sampleCount];
        Span<float> haaEq = stackalloc float[sampleCount];
        Span<float> fuuEq = stackalloc float[sampleCount];
        Span<float> curEq = stackalloc float[sampleCount];

        BreathCondition haaCond = new(FixedBreathTempC, FixedBreathHumPct, 1.0f, 0.035f, FixedEntrainmentCoeff);
        BreathCondition fuuCond = new(FixedBreathTempC, FixedBreathHumPct, 6.5f, 0.012f, FixedEntrainmentCoeff);

        FuyumiSolver.EvaluatePlumeProfile(in _env, in haaCond, 0.50f, haaProfile);
        FuyumiSolver.EvaluatePlumeProfile(in _env, in fuuCond, 0.50f, fuuProfile);
        FuyumiSolver.EvaluatePlumeProfile(in _env, in _currentBreath, 0.50f, curProfile);

        AirState ambientState = FuyumiSolver.ComputeAirState(_env.TemperatureC, _env.RelativeHumidity, _env.PressureHPa);
        AirState breathState = FuyumiSolver.ComputeAirState(_currentBreath.TemperatureC, _currentBreath.RelativeHumidity, _env.PressureHPa);

        bool hasCustom = _activeBreathPresetName != "はー" && _activeBreathPresetName != "ふー";
        float peakLwc = 0f;
        for (int i = 0; i < sampleCount; i++)
        {
            FuyumiSolver.SolveMixingEquilibrium(in breathState, in ambientState, _env.PressureHPa, haaProfile[i].BreathFraction, out _, out haaEq[i], out _);
            FuyumiSolver.SolveMixingEquilibrium(in breathState, in ambientState, _env.PressureHPa, fuuProfile[i].BreathFraction, out _, out fuuEq[i], out _);
            peakLwc = MathF.Max(peakLwc, MathF.Max(haaProfile[i].LwcGramsPerM3, haaEq[i]));
            peakLwc = MathF.Max(peakLwc, MathF.Max(fuuProfile[i].LwcGramsPerM3, fuuEq[i]));
            if (hasCustom)
            {
                FuyumiSolver.SolveMixingEquilibrium(in breathState, in ambientState, _env.PressureHPa, curProfile[i].BreathFraction, out _, out curEq[i], out _);
                peakLwc = MathF.Max(peakLwc, MathF.Max(curProfile[i].LwcGramsPerM3, curEq[i]));
            }
        }
        float maxLwcScale = ComputeNiceLwcMax(peakLwc);

        for (int i = 1; i < sampleCount; i++)
        {
            float t0 = (i - 1) / (float)(sampleCount - 1);
            float t1 = i / (float)(sampleCount - 1);
            float x0 = plotX + t0 * plotW;
            float x1 = plotX + t1 * plotW;

            // 点線：平衡LWC（瞬時平衡と仮定したときの最大凝縮可能量）
            if (i % 2 == 1)
            {
                DrawLine(
                    new Vector2(x0, plotY + plotH - Math.Clamp(haaEq[i - 1] / maxLwcScale, 0f, 1f) * plotH),
                    new Vector2(x1, plotY + plotH - Math.Clamp(haaEq[i] / maxLwcScale, 0f, 1f) * plotH),
                    1.5f,
                    new Color(110, 225, 255, 115));

                DrawLine(
                    new Vector2(x0, plotY + plotH - Math.Clamp(fuuEq[i - 1] / maxLwcScale, 0f, 1f) * plotH),
                    new Vector2(x1, plotY + plotH - Math.Clamp(fuuEq[i] / maxLwcScale, 0f, 1f) * plotH),
                    1.5f,
                    new Color(255, 170, 95, 115));

                if (hasCustom)
                {
                    DrawLine(
                        new Vector2(x0, plotY + plotH - Math.Clamp(curEq[i - 1] / maxLwcScale, 0f, 1f) * plotH),
                        new Vector2(x1, plotY + plotH - Math.Clamp(curEq[i] / maxLwcScale, 0f, 1f) * plotH),
                        1.5f,
                        new Color(130, 255, 175, 125));
                }
            }

            // 実線：非平衡緩和後の実際のLWC
            float h0 = Math.Clamp(haaProfile[i - 1].LwcGramsPerM3 / maxLwcScale, 0f, 1f);
            float h1 = Math.Clamp(haaProfile[i].LwcGramsPerM3 / maxLwcScale, 0f, 1f);
            DrawLine(
                new Vector2(x0, plotY + plotH - h0 * plotH),
                new Vector2(x1, plotY + plotH - h1 * plotH),
                2.5f,
                new Color(110, 225, 255, 245));

            float f0 = Math.Clamp(fuuProfile[i - 1].LwcGramsPerM3 / maxLwcScale, 0f, 1f);
            float f1 = Math.Clamp(fuuProfile[i].LwcGramsPerM3 / maxLwcScale, 0f, 1f);
            DrawLine(
                new Vector2(x0, plotY + plotH - f0 * plotH),
                new Vector2(x1, plotY + plotH - f1 * plotH),
                2.5f,
                new Color(255, 170, 95, 245));

            if (hasCustom)
            {
                float c0 = Math.Clamp(curProfile[i - 1].LwcGramsPerM3 / maxLwcScale, 0f, 1f);
                float c1 = Math.Clamp(curProfile[i].LwcGramsPerM3 / maxLwcScale, 0f, 1f);
                DrawLine(
                    new Vector2(x0, plotY + plotH - c0 * plotH),
                    new Vector2(x1, plotY + plotH - c1 * plotH),
                    2.5f,
                    new Color(130, 255, 175, 250));
            }
        }

        string scaleFormat = maxLwcScale < 0.5f ? "F2" : "F1";
        DrawJapaneseText("0cm", new Vector2(plotX - 10f, plotY + plotH + 6f), FontSize.Text4, new Color(170, 190, 215));
        DrawJapaneseText("25cm", new Vector2(plotX + plotW * 0.5f - 14f, plotY + plotH + 6f), FontSize.Text4, new Color(170, 190, 215));
        DrawJapaneseText("50cm", new Vector2(plotX + plotW - 22f, plotY + plotH + 6f), FontSize.Text4, new Color(170, 190, 215));
        DrawJapaneseText(maxLwcScale.ToString(scaleFormat, CultureInfo.InvariantCulture), new Vector2(box.X + 8f, plotY - 4f), FontSize.Text4, new Color(170, 190, 215));
        DrawJapaneseText((maxLwcScale * 0.5f).ToString(scaleFormat, CultureInfo.InvariantCulture), new Vector2(box.X + 8f, plotY + plotH * 0.5f - 6f), FontSize.Text4, new Color(170, 190, 215));
        DrawJapaneseText("0", new Vector2(box.X + 8f, plotY + plotH - 10f), FontSize.Text4, new Color(170, 190, 215));
    }

    void DrawSaturationCurveGraph(Rectangle box)
    {
        _spriteBatch.Draw(_pixelTexture, box, new Color(16, 24, 40, 235));
        DrawRectOutline(box, 1f, new Color(90, 130, 175, 110));

        float plotX = box.X + 44f;
        float plotY = box.Y + 46f;
        float plotW = box.Width - 60f;
        float plotH = box.Height - 76f;

        DrawLine(new Vector2(plotX, plotY + plotH), new Vector2(plotX + plotW, plotY + plotH), 1.5f, new Color(255, 255, 255, 90));
        DrawLine(new Vector2(plotX, plotY), new Vector2(plotX, plotY + plotH), 1.5f, new Color(255, 255, 255, 90));

        AirState amb = FuyumiSolver.ComputeAirState(_env.TemperatureC, _env.RelativeHumidity, _env.PressureHPa);
        AirState br = FuyumiSolver.ComputeAirState(_currentBreath.TemperatureC, _currentBreath.RelativeHumidity, _env.PressureHPa);

        float rawMinT = MathF.Min(-15f, MathF.Min(amb.TemperatureC, br.TemperatureC) - 5f);
        float rawMaxT = MathF.Max(40f, MathF.Max(amb.TemperatureC, br.TemperatureC) + 5f);
        float minT = MathF.Floor(rawMinT / 5f) * 5f;
        float maxT = MathF.Ceiling(rawMaxT / 5f) * 5f;
        float wSatAtMaxT = FuyumiSolver.SaturationHumidityRatio(maxT, _env.PressureHPa);
        float rawMaxW = MathF.Max(0.042f, MathF.Max(amb.HumidityRatio, MathF.Max(br.HumidityRatio, wSatAtMaxT)) * 1.12f);
        float maxW = MathF.Ceiling(rawMaxW / 0.005f) * 0.005f;

        const int steps = 64;
        for (int i = 1; i <= steps; i++)
        {
            float t0 = MathHelper.Lerp(minT, maxT, (i - 1) / (float)steps);
            float t1 = MathHelper.Lerp(minT, maxT, i / (float)steps);

            float w0 = FuyumiSolver.SaturationHumidityRatio(t0, _env.PressureHPa);
            float w1 = FuyumiSolver.SaturationHumidityRatio(t1, _env.PressureHPa);

            if (w0 > maxW && w1 > maxW)
            {
                continue;
            }
            if (w1 > maxW && w1 > w0)
            {
                float ratio = (maxW - w0) / (w1 - w0);
                t1 = MathHelper.Lerp(t0, t1, ratio);
                w1 = maxW;
            }
            else if (w0 > maxW && w0 > w1)
            {
                float ratio = (maxW - w1) / (w0 - w1);
                t0 = MathHelper.Lerp(t1, t0, ratio);
                w0 = maxW;
            }

            Vector2 p0 = new(plotX + (t0 - minT) / (maxT - minT) * plotW, plotY + plotH - w0 / maxW * plotH);
            Vector2 p1 = new(plotX + (t1 - minT) / (maxT - minT) * plotW, plotY + plotH - w1 / maxW * plotH);

            DrawLine(p0, p1, 2.5f, new Color(255, 120, 140, 240));
        }

        Vector2 pAmb = new(
            plotX + Math.Clamp((amb.TemperatureC - minT) / (maxT - minT), 0f, 1f) * plotW,
            plotY + plotH - Math.Clamp(amb.HumidityRatio / maxW, 0f, 1f) * plotH);

        Vector2 pBr = new(
            plotX + Math.Clamp((br.TemperatureC - minT) / (maxT - minT), 0f, 1f) * plotW,
            plotY + plotH - Math.Clamp(br.HumidityRatio / maxW, 0f, 1f) * plotH);

        DrawLine(pAmb, pBr, 2.5f, new Color(120, 245, 200, 245));
        _spriteBatch.Draw(_pixelTexture, new Rectangle((int)pAmb.X - 4, (int)pAmb.Y - 4, 8, 8), new Color(120, 210, 255));
        _spriteBatch.Draw(_pixelTexture, new Rectangle((int)pBr.X - 4, (int)pBr.Y - 4, 8, 8), new Color(255, 235, 130));

        // 混合直線と飽和曲線 w_sat(T) の交点（2点）を探索してプロット＆座標表示
        bool hasIntersection = TryFindSaturationIntersections(
            amb.TemperatureC,
            amb.HumidityRatio,
            br.TemperatureC,
            br.HumidityRatio,
            _env.PressureHPa,
            out Vector2 lowCross,
            out Vector2 highCross);

        DrawFittedText("② 過飽和状態図（赤線より上で冬味発生）", new Vector2(box.X + 10f, box.Y + 8f), box.Width - 20f, FontSize.Text3, Color.White);

        if (hasIntersection)
        {
            string crossSummary = $"交点1: ({lowCross.X:F1}℃, {lowCross.Y * 1000f:F1}g/kg) / 交点2: ({highCross.X:F1}℃, {highCross.Y * 1000f:F1}g/kg)";
            DrawFittedText(
                crossSummary, new Vector2(box.X + 10f, box.Y + 25f), box.Width - 20f, FontSize.Text4, new Color(255, 235, 150));

            Vector2 c1Px = new(
                plotX + Math.Clamp((lowCross.X - minT) / (maxT - minT), 0f, 1f) * plotW,
                plotY + plotH - Math.Clamp(lowCross.Y / maxW, 0f, 1f) * plotH);

            Vector2 c2Px = new(
                plotX + Math.Clamp((highCross.X - minT) / (maxT - minT), 0f, 1f) * plotW,
                plotY + plotH - Math.Clamp(highCross.Y / maxW, 0f, 1f) * plotH);

            DrawIntersectionMarker(c1Px, $"P1({lowCross.X:F1}℃,{lowCross.Y * 1000f:F1})", offsetBelow: true, box);
            DrawIntersectionMarker(c2Px, $"P2({highCross.X:F1}℃,{highCross.Y * 1000f:F1})", offsetBelow: false, box);
        }
        else
        {
            DrawFittedText("交点: なし（全混合域で未飽和）", new Vector2(box.X + 10f, box.Y + 25f), box.Width - 20f, FontSize.Text4, new Color(170, 190, 215));
        }

        float ambLabelX = Math.Clamp(pAmb.X - 10f, plotX + 2f, plotX + plotW - 32f);
        float ambLabelY = Math.Clamp(pAmb.Y + 8f, plotY + 2f, plotY + plotH - 16f);
        DrawJapaneseText("外気", new Vector2(ambLabelX, ambLabelY), FontSize.Text4, new Color(150, 220, 255));

        float brLabelX = Math.Clamp(pBr.X - 24f, plotX + 2f, plotX + plotW - 32f);
        float brLabelY = Math.Clamp(pBr.Y - 18f, plotY + 2f, plotY + plotH - 16f);
        DrawJapaneseText("呼気", new Vector2(brLabelX, brLabelY), FontSize.Text4, new Color(255, 235, 140));

        float midT = (minT + maxT) * 0.5f;
        DrawJapaneseText($"{minT:F0}℃", new Vector2(plotX - 12f, plotY + plotH + 6f), FontSize.Text4, new Color(170, 190, 215));
        DrawJapaneseText($"{midT:F0}℃", new Vector2(plotX + plotW * 0.5f - 14f, plotY + plotH + 6f), FontSize.Text4, new Color(170, 190, 215));
        DrawJapaneseText($"{maxT:F0}℃", new Vector2(plotX + plotW - 22f, plotY + plotH + 6f), FontSize.Text4, new Color(170, 190, 215));
        DrawJapaneseText($"{maxW * 1000f:F0}", new Vector2(box.X + 8f, plotY - 4f), FontSize.Text4, new Color(170, 190, 215));
        DrawJapaneseText($"{maxW * 500f:F0}", new Vector2(box.X + 8f, plotY + plotH * 0.5f - 6f), FontSize.Text4, new Color(170, 190, 215));
        DrawJapaneseText("0", new Vector2(box.X + 14f, plotY + plotH - 10f), FontSize.Text4, new Color(170, 190, 215));
    }

    void DrawIntersectionMarker(Vector2 pos, string label, bool offsetBelow, Rectangle containerBox)
    {
        _spriteBatch.Draw(_pixelTexture, new Rectangle((int)pos.X - 4, (int)pos.Y - 4, 8, 8), Color.White);
        _spriteBatch.Draw(_pixelTexture, new Rectangle((int)pos.X - 2, (int)pos.Y - 2, 4, 4), new Color(255, 90, 120));

        float textWidth = MeasureJapaneseText(label, FontSize.Text4);
        float labelX = Math.Clamp(pos.X - textWidth * 0.5f, containerBox.X + 46f, containerBox.Right - textWidth - 8f);
        float labelY = Math.Clamp(offsetBelow ? pos.Y + 7f : pos.Y - 17f, containerBox.Y + 44f, containerBox.Bottom - 26f);
        DrawJapaneseText(label, new Vector2(labelX, labelY), FontSize.Text4, new Color(255, 240, 170));
    }

    /// <summary>
    /// 混合直線と飽和曲線 w_sat(T) の交点（2点）を二分法で算出
    /// </summary>
    static bool TryFindSaturationIntersections(
        float tAmb,
        float wAmb,
        float tBr,
        float wBr,
        float pressureHPa,
        out Vector2 lowIntersection,
        out Vector2 highIntersection)
    {
        lowIntersection = Vector2.Zero;
        highIntersection = Vector2.Zero;

        float tLow = MathF.Min(tAmb, tBr);
        float tHigh = MathF.Max(tAmb, tBr);
        float spanT = tHigh - tLow;
        if (spanT < 0.1f)
        {
            return false;
        }

        float wLow = tAmb <= tBr ? wAmb : wBr;
        float wHigh = tAmb <= tBr ? wBr : wAmb;

        float ExcessHumidity(float t)
        {
            float ratio = (t - tLow) / spanT;
            float wLine = wLow + (wHigh - wLow) * ratio;
            return wLine - FuyumiSolver.SaturationHumidityRatio(t, pressureHPa);
        }

        // 過飽和度のピーク位置 T_peak を探索
        float bestT = tLow;
        float bestExcess = float.MinValue;
        const int scanSteps = 64;
        for (int i = 0; i <= scanSteps; i++)
        {
            float t = tLow + spanT * (i / (float)scanSteps);
            float ex = ExcessHumidity(t);
            if (ex > bestExcess)
            {
                bestExcess = ex;
                bestT = t;
            }
        }

        if (bestExcess <= 0f)
        {
            return false;
        }

        // 低温側交点 [tLow, bestT]
        float a = tLow;
        float b = bestT;
        for (int i = 0; i < 18; i++)
        {
            float m = 0.5f * (a + b);
            if (ExcessHumidity(m) < 0f)
            {
                a = m;
            }
            else
            {
                b = m;
            }
        }
        float tCross1 = 0.5f * (a + b);
        float wCross1 = wLow + (wHigh - wLow) * ((tCross1 - tLow) / spanT);

        // 高温側交点 [bestT, tHigh]
        a = bestT;
        b = tHigh;
        for (int i = 0; i < 18; i++)
        {
            float m = 0.5f * (a + b);
            if (ExcessHumidity(m) > 0f)
            {
                a = m;
            }
            else
            {
                b = m;
            }
        }
        float tCross2 = 0.5f * (a + b);
        float wCross2 = wLow + (wHigh - wLow) * ((tCross2 - tLow) / spanT);

        lowIntersection = new Vector2(tCross1, wCross1);
        highIntersection = new Vector2(tCross2, wCross2);
        return true;
    }

    void DrawFittedText(string text, Vector2 position, float maxWidth, int baseFontSize, Color color)
    {
        SpriteFontBase font = _fontSystem.GetFont(baseFontSize);
        float width = font.MeasureString(text).X;

        if (width <= maxWidth || width <= 1f)
        {
            font.DrawText(_spriteBatch, text, position, color);
            return;
        }

        float scale = maxWidth / width;
        font.DrawText(_spriteBatch, text, position, color, scale: new Vector2(scale, scale));
    }

    void DrawJapaneseText(string text, Vector2 position, int fontSize, Color color)
    {
        SpriteFontBase font = _fontSystem.GetFont(fontSize);
        font.DrawText(_spriteBatch, text, position, color);
    }

    float MeasureJapaneseText(string text, int fontSize)
    {
        SpriteFontBase font = _fontSystem.GetFont(fontSize);
        return font.MeasureString(text).X;
    }

    void DrawCenteredText(string text, Rectangle bounds, int fontSize, Color color)
    {
        SpriteFontBase font = _fontSystem.GetFont(fontSize);
        Vector2 size = font.MeasureString(text);
        Vector2 pos = new(bounds.X + (bounds.Width - size.X) * 0.5f, bounds.Y + (bounds.Height - size.Y) * 0.5f);
        font.DrawText(_spriteBatch, text, pos, color);
    }

    void DrawRectOutline(Rectangle rect, float thickness, Color color)
    {
        DrawLine(new Vector2(rect.Left, rect.Top), new Vector2(rect.Right, rect.Top), thickness, color);
        DrawLine(new Vector2(rect.Right, rect.Top), new Vector2(rect.Right, rect.Bottom), thickness, color);
        DrawLine(new Vector2(rect.Right, rect.Bottom), new Vector2(rect.Left, rect.Bottom), thickness, color);
        DrawLine(new Vector2(rect.Left, rect.Bottom), new Vector2(rect.Left, rect.Top), thickness, color);
    }

    static Rectangle ToDeviceRectangle(Rectangle rectangle)
    {
        float scale = MathF.Max(0.01f, UiScale);
        int left = (int)MathF.Floor(rectangle.Left * scale);
        int top = (int)MathF.Floor(rectangle.Top * scale);
        int right = (int)MathF.Ceiling(rectangle.Right * scale);
        int bottom = (int)MathF.Ceiling(rectangle.Bottom * scale);
        return new Rectangle(left, top, right - left, bottom - top);
    }

    void DrawLine(Vector2 start, Vector2 end, float thickness, Color color)
    {
        Vector2 diff = end - start;
        float length = diff.Length();
        if (length < 0.001f)
        {
            return;
        }

        float angle = MathF.Atan2(diff.Y, diff.X);
        _spriteBatch.Draw(
            _pixelTexture,
            start,
            null,
            color,
            angle,
            new Vector2(0f, 0.5f),
            new Vector2(length, thickness),
            SpriteEffects.None,
            0f);
    }
}