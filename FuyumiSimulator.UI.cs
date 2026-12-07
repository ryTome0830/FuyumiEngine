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

}
