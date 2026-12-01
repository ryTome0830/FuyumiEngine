using System;
using System.Collections.Generic;
using System.IO;
using FontStashSharp;
using FuyumiEngine.Physics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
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
    }

    readonly record struct UiLayout(
        Rectangle LeftPanelRect,
        Rectangle TopBannerRect,
        Rectangle RightPanelRect,
        Rectangle LwcGraphRect,
        Rectangle PsychroGraphRect,
        Rectangle StageRect,
        Vector2 MouthOrigin,
        float PixelsPerMeter,
        int LeftContentX,
        int LeftContentWidth);

    readonly record struct WeatherPreset(
        string Name,
        string Summary,
        float AmbientTempC,
        float AmbientHumPct);

    sealed class UiSlider
    {
        public string Label { get; }
        public string Unit { get; }
        public string Format { get; }
        public float Min { get; }
        public float Max { get; }
        public Rectangle TrackRect { get; set; }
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
    }

    static UiLayout ComputeUiLayout(int screenW, int screenH)
    {
        Rectangle leftPanel = new(
            UiMetrics.OuterMargin,
            UiMetrics.OuterMargin,
            UiMetrics.LeftPanelWidth,
            screenH - UiMetrics.OuterMargin * 2);

        int rightW = Math.Clamp(
            (int)(screenW * UiMetrics.RightPanelWidthRatio),
            UiMetrics.RightPanelMinWidth,
            UiMetrics.RightPanelMaxWidth);

        Rectangle rightPanel = new(
            screenW - UiMetrics.OuterMargin - rightW,
            UiMetrics.OuterMargin,
            rightW,
            screenH - UiMetrics.OuterMargin * 2);

        int centerLeft = leftPanel.Right + UiMetrics.PanelGap;
        int centerRight = rightPanel.Left - UiMetrics.PanelGap;
        int centerW = Math.Max(220, centerRight - centerLeft);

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

        return new UiLayout(
            leftPanel,
            topBanner,
            rightPanel,
            lwcGraph,
            psychroGraph,
            stageRect,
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
        _buttons.Add(_fullScreenButton);

        _sliders.Clear();

        _velocitySlider = new("吐出速度 v0", "m/s", "F1", 0.4f, 10.0f, () => _breathVelocityMs, v =>
        {
            _breathVelocityMs = v;
            _activeBreathPresetName = "カスタム";
        });
        _sliders.Add(_velocitySlider);

        _diameterSlider = new("口の直径 d", "mm", "F0", 8f, 45f, () => _mouthDiameterMm, v =>
        {
            _mouthDiameterMm = v;
            _activeBreathPresetName = "カスタム";
        });
        _sliders.Add(_diameterSlider);

        _tempSlider = new("外気温 Ta", "℃", "F1", -15f, 30f, () => _ambientTempC, v =>
        {
            _ambientTempC = v;
            _activeWeatherPresetName = "カスタム";
        });
        _sliders.Add(_tempSlider);

        _humSlider = new("外気湿度 Ha", "%", "F0", 5f, 100f, () => _ambientHumPct, v =>
        {
            _ambientHumPct = v;
            _activeWeatherPresetName = "カスタム";
        });
        _sliders.Add(_humSlider);

        UiLayout initialLayout = ComputeUiLayout(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        ApplyUiLayout(in initialLayout);
    }

    void ApplyUiLayout(in UiLayout layout)
    {
        int x = layout.LeftContentX;
        int fullW = layout.LeftContentWidth;
        int gapX = UiMetrics.ButtonGapX;
        int halfW = (fullW - gapX) / 2;

        _exhaleHoldButton.Bounds = new Rectangle(x, UiMetrics.ExhaleButtonY, fullW, UiMetrics.ExhaleButtonHeight);
        _haaButton.Bounds = new Rectangle(x, UiMetrics.ModeButtonY, halfW, UiMetrics.ModeButtonHeight);
        _fuuButton.Bounds = new Rectangle(x + halfW + gapX, UiMetrics.ModeButtonY, halfW, UiMetrics.ModeButtonHeight);
        _autoRepeatButton.Bounds = new Rectangle(x, UiMetrics.AutoButtonY, fullW, UiMetrics.AutoButtonHeight);

        _velocitySlider.TrackRect = new Rectangle(x, UiMetrics.VelocitySliderY, fullW, UiMetrics.SliderHeight);
        _diameterSlider.TrackRect = new Rectangle(x, UiMetrics.DiameterSliderY, fullW, UiMetrics.SliderHeight);

        for (int i = 0; i < _weatherPresetButtons.Count; i++)
        {
            int col = i % 2;
            int row = i / 2;
            _weatherPresetButtons[i].Bounds = new Rectangle(
                x + col * (halfW + gapX),
                UiMetrics.PresetGridStartY + row * (UiMetrics.PresetButtonHeight + UiMetrics.PresetButtonGapY),
                halfW,
                UiMetrics.PresetButtonHeight);
        }

        _tempSlider.TrackRect = new Rectangle(x, UiMetrics.TempSliderY, fullW, UiMetrics.SliderHeight);
        _humSlider.TrackRect = new Rectangle(x, UiMetrics.HumSliderY, fullW, UiMetrics.SliderHeight);

        int fullScreenY = layout.LeftPanelRect.Bottom - UiMetrics.LeftInnerPadding - UiMetrics.FullScreenButtonHeight;
        _fullScreenButton.Bounds = new Rectangle(x, fullScreenY, fullW, UiMetrics.FullScreenButtonHeight);
    }

    void ApplyWeatherPreset(WeatherPreset preset)
    {
        _ambientTempC = preset.AmbientTempC;
        _ambientHumPct = preset.AmbientHumPct;
        _activeWeatherPresetName = preset.Name;
    }

    void UpdateUiControls(MouseState mouse, in UiLayout layout)
    {
        bool leftPressed = mouse.LeftButton == ButtonState.Pressed && _prevMouseState.LeftButton == ButtonState.Released;
        bool leftDown = mouse.LeftButton == ButtonState.Pressed;
        Point cursor = new(mouse.X, mouse.Y);

        bool holdingExhaleBtn = leftDown && _exhaleHoldButton.Bounds.Contains(cursor);
        bool holdingStage = leftDown && layout.StageRect.Contains(cursor);
        _isMouseExhaling = holdingExhaleBtn || holdingStage;

        if (leftPressed)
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
            Rectangle hitArea = new(
                slider.TrackRect.X - 8,
                slider.TrackRect.Y - 14,
                slider.TrackRect.Width + 16,
                slider.TrackRect.Height + 28);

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
                float ratio = Math.Clamp((mouse.X - slider.TrackRect.X) / (float)slider.TrackRect.Width, 0f, 1f);
                float newVal = MathHelper.Lerp(slider.Min, slider.Max, ratio);
                slider.Setter(newVal);
            }
        }
    }

    void DrawAllUiPanels(in UiLayout layout, in PlumeMetrics metrics)
    {
        DrawLeftControlPanel(in layout);
        DrawTopCenterStatusBanner(layout.TopBannerRect, in metrics);
        DrawRightAnalyticsPanel(in layout);
    }

    void DrawLeftControlPanel(in UiLayout layout)
    {
        Rectangle panel = layout.LeftPanelRect;
        _spriteBatch.Draw(_pixelTexture, panel, new Color(11, 16, 28, 228));
        DrawRectOutline(panel, 1.5f, new Color(100, 145, 195, 110));

        float x = layout.LeftContentX;
        float contentW = layout.LeftContentWidth;

        DrawFittedText("冬味シミュレーター", new Vector2(x, UiMetrics.TitleY), contentW, FontSize.Text1, Color.White);
        DrawJapaneseText("■ 呼吸コントロール", new Vector2(x, UiMetrics.BreathSectionHeaderY), FontSize.Text2, new Color(185, 205, 230));
        DrawJapaneseText("■ 気象プリセット", new Vector2(x, UiMetrics.WeatherSectionHeaderY), FontSize.Text2, new Color(185, 205, 230));

        MouseState mouse = Mouse.GetState();
        Point cursor = new(mouse.X, mouse.Y);

        foreach (UiButton btn in _buttons)
        {
            bool selected = btn.IsSelected();
            bool hovered = btn.Bounds.Contains(cursor);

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

            DrawJapaneseText(slider.Label, new Vector2(slider.TrackRect.X, slider.TrackRect.Y - 20f), FontSize.Text3, new Color(220, 232, 248));

            string valText = $"{val.ToString(slider.Format)} {slider.Unit}";
            float valWidth = MeasureJapaneseText(valText, 13);
            DrawJapaneseText(valText, new Vector2(slider.TrackRect.Right - valWidth, slider.TrackRect.Y - 20f), FontSize.Text4, new Color(130, 230, 255));

            _spriteBatch.Draw(_pixelTexture, slider.TrackRect, new Color(36, 48, 70, 255));
            Rectangle fillRect = new(slider.TrackRect.X, slider.TrackRect.Y, (int)(slider.TrackRect.Width * ratio), slider.TrackRect.Height);
            _spriteBatch.Draw(_pixelTexture, fillRect, new Color(95, 205, 250, 255));

            int knobX = slider.TrackRect.X + (int)(slider.TrackRect.Width * ratio) - 6;
            Rectangle knobRect = new(knobX, slider.TrackRect.Y - 4, 12, slider.TrackRect.Height + 8);
            _spriteBatch.Draw(_pixelTexture, knobRect, slider.IsDragging ? Color.White : new Color(210, 245, 255));
        }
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

    void DrawLwcComparisonGraph(Rectangle box)
    {
        _spriteBatch.Draw(_pixelTexture, box, new Color(16, 24, 40, 235));
        DrawRectOutline(box, 1f, new Color(90, 130, 175, 110));

        DrawFittedText("① 距離別 LWC比較（実線: 実LWC / 点線: 平衡LWC）", new Vector2(box.X + 10f, box.Y + 8f), box.Width - 20f, FontSize.Text3, Color.White);
        DrawFittedText("水色: はー / 橙: ふー / 緑: 現在設定", new Vector2(box.X + 10f, box.Y + 25f), box.Width - 20f, FontSize.Text4, new Color(180, 205, 230));

        float plotX = box.X + 42f;
        float plotY = box.Y + 46f;
        float plotW = box.Width - 58f;
        float plotH = box.Height - 76f;

        DrawLine(new Vector2(plotX, plotY + plotH), new Vector2(plotX + plotW, plotY + plotH), 1.5f, new Color(255, 255, 255, 90));
        DrawLine(new Vector2(plotX, plotY), new Vector2(plotX, plotY + plotH), 1.5f, new Color(255, 255, 255, 90));

        const int sampleCount = 72;
        Span<PlumeSample> haaProfile = stackalloc PlumeSample[sampleCount];
        Span<PlumeSample> fuuProfile = stackalloc PlumeSample[sampleCount];
        Span<PlumeSample> curProfile = stackalloc PlumeSample[sampleCount];

        BreathCondition haaCond = new(FixedBreathTempC, FixedBreathHumPct, 1.0f, 0.035f, FixedEntrainmentCoeff);
        BreathCondition fuuCond = new(FixedBreathTempC, FixedBreathHumPct, 6.5f, 0.012f, FixedEntrainmentCoeff);

        FuyumiSolver.EvaluatePlumeProfile(in _env, in haaCond, 0.50f, haaProfile);
        FuyumiSolver.EvaluatePlumeProfile(in _env, in fuuCond, 0.50f, fuuProfile);
        FuyumiSolver.EvaluatePlumeProfile(in _env, in _currentBreath, 0.50f, curProfile);

        AirState ambientState = FuyumiSolver.ComputeAirState(_env.TemperatureC, _env.RelativeHumidity, _env.PressureHPa);
        AirState breathState = FuyumiSolver.ComputeAirState(_currentBreath.TemperatureC, _currentBreath.RelativeHumidity, _env.PressureHPa);

        const float maxLwcScale = 1.2f;

        for (int i = 1; i < sampleCount; i++)
        {
            float t0 = (i - 1) / (float)(sampleCount - 1);
            float t1 = i / (float)(sampleCount - 1);
            float x0 = plotX + t0 * plotW;
            float x1 = plotX + t1 * plotW;

            // 点線：平衡LWC（瞬時平衡と仮定したときの最大凝縮可能量）
            if (i % 2 == 1)
            {
                FuyumiSolver.SolveMixingEquilibrium(in breathState, in ambientState, _env.PressureHPa, haaProfile[i - 1].BreathFraction, out _, out float hEq0, out _);
                FuyumiSolver.SolveMixingEquilibrium(in breathState, in ambientState, _env.PressureHPa, haaProfile[i].BreathFraction, out _, out float hEq1, out _);
                DrawLine(
                    new Vector2(x0, plotY + plotH - Math.Clamp(hEq0 / maxLwcScale, 0f, 1f) * plotH),
                    new Vector2(x1, plotY + plotH - Math.Clamp(hEq1 / maxLwcScale, 0f, 1f) * plotH),
                    1.5f,
                    new Color(110, 225, 255, 115));

                FuyumiSolver.SolveMixingEquilibrium(in breathState, in ambientState, _env.PressureHPa, fuuProfile[i - 1].BreathFraction, out _, out float fEq0, out _);
                FuyumiSolver.SolveMixingEquilibrium(in breathState, in ambientState, _env.PressureHPa, fuuProfile[i].BreathFraction, out _, out float fEq1, out _);
                DrawLine(
                    new Vector2(x0, plotY + plotH - Math.Clamp(fEq0 / maxLwcScale, 0f, 1f) * plotH),
                    new Vector2(x1, plotY + plotH - Math.Clamp(fEq1 / maxLwcScale, 0f, 1f) * plotH),
                    1.5f,
                    new Color(255, 170, 95, 115));

                if (_activeBreathPresetName == "カスタム")
                {
                    FuyumiSolver.SolveMixingEquilibrium(in breathState, in ambientState, _env.PressureHPa, curProfile[i - 1].BreathFraction, out _, out float cEq0, out _);
                    FuyumiSolver.SolveMixingEquilibrium(in breathState, in ambientState, _env.PressureHPa, curProfile[i].BreathFraction, out _, out float cEq1, out _);
                    DrawLine(
                        new Vector2(x0, plotY + plotH - Math.Clamp(cEq0 / maxLwcScale, 0f, 1f) * plotH),
                        new Vector2(x1, plotY + plotH - Math.Clamp(cEq1 / maxLwcScale, 0f, 1f) * plotH),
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

            if (_activeBreathPresetName == "カスタム")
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

        DrawJapaneseText("0cm", new Vector2(plotX - 10f, plotY + plotH + 6f), FontSize.Text3, new Color(170, 190, 215));
        DrawJapaneseText("25cm", new Vector2(plotX + plotW * 0.5f - 14f, plotY + plotH + 6f), FontSize.Text3, new Color(170, 190, 215));
        DrawJapaneseText("50cm", new Vector2(plotX + plotW - 22f, plotY + plotH + 6f), FontSize.Text3, new Color(170, 190, 215));
        DrawJapaneseText("1.2", new Vector2(box.X + 10f, plotY - 4f), FontSize.Text3, new Color(170, 190, 215));
        DrawJapaneseText("0.6", new Vector2(box.X + 10f, plotY + plotH * 0.5f - 6f), FontSize.Text3, new Color(170, 190, 215));
        DrawJapaneseText("0.0", new Vector2(box.X + 10f, plotY + plotH - 10f), FontSize.Text3, new Color(170, 190, 215));
    }

    void DrawSaturationCurveGraph(Rectangle box)
    {
        _spriteBatch.Draw(_pixelTexture, box, new Color(16, 24, 40, 235));
        DrawRectOutline(box, 1f, new Color(90, 130, 175, 110));

        float plotX = box.X + 42f;
        float plotY = box.Y + 46f;
        float plotW = box.Width - 58f;
        float plotH = box.Height - 76f;

        DrawLine(new Vector2(plotX, plotY + plotH), new Vector2(plotX + plotW, plotY + plotH), 1.5f, new Color(255, 255, 255, 90));
        DrawLine(new Vector2(plotX, plotY), new Vector2(plotX, plotY + plotH), 1.5f, new Color(255, 255, 255, 90));

        const float minT = -15f;
        const float maxT = 40f;
        const float maxW = 0.042f;

        const int steps = 56;
        for (int i = 1; i <= steps; i++)
        {
            float t0 = MathHelper.Lerp(minT, maxT, (i - 1) / (float)steps);
            float t1 = MathHelper.Lerp(minT, maxT, i / (float)steps);

            float w0 = FuyumiSolver.SaturationHumidityRatio(t0, _env.PressureHPa);
            float w1 = FuyumiSolver.SaturationHumidityRatio(t1, _env.PressureHPa);

            Vector2 p0 = new(plotX + (t0 - minT) / (maxT - minT) * plotW, plotY + plotH - Math.Clamp(w0 / maxW, 0f, 1f) * plotH);
            Vector2 p1 = new(plotX + (t1 - minT) / (maxT - minT) * plotW, plotY + plotH - Math.Clamp(w1 / maxW, 0f, 1f) * plotH);

            DrawLine(p0, p1, 2.5f, new Color(255, 120, 140, 240));
        }

        AirState amb = FuyumiSolver.ComputeAirState(_env.TemperatureC, _env.RelativeHumidity, _env.PressureHPa);
        AirState br = FuyumiSolver.ComputeAirState(_currentBreath.TemperatureC, _currentBreath.RelativeHumidity, _env.PressureHPa);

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

            DrawIntersectionMarker(c1Px, $"P1({lowCross.X:F1}℃,{lowCross.Y * 1000f:F1})", offsetBelow: true);
            DrawIntersectionMarker(c2Px, $"P2({highCross.X:F1}℃,{highCross.Y * 1000f:F1})", offsetBelow: false);
        }
        else
        {
            DrawFittedText("交点: なし（全混合域で未飽和）", new Vector2(box.X + 10f, box.Y + 25f), box.Width - 20f, FontSize.Text4, new Color(170, 190, 215));
        }

        DrawJapaneseText("外気", new Vector2(pAmb.X - 10f, pAmb.Y + 8f), FontSize.Text3, new Color(150, 220, 255));
        DrawJapaneseText("呼気", new Vector2(pBr.X - 24f, pBr.Y - 18f), FontSize.Text3, new Color(255, 235, 140));
        DrawJapaneseText("-15℃", new Vector2(plotX - 10f, plotY + plotH + 6f), FontSize.Text3, new Color(170, 190, 215));
        DrawJapaneseText("10℃", new Vector2(plotX + 25f / 55f * plotW - 12f, plotY + plotH + 6f), FontSize.Text3, new Color(170, 190, 215));
        DrawJapaneseText("40℃", new Vector2(plotX + plotW - 22f, plotY + plotH + 6f), FontSize.Text3, new Color(170, 190, 215));
    }

    void DrawIntersectionMarker(Vector2 pos, string label, bool offsetBelow)
    {
        _spriteBatch.Draw(_pixelTexture, new Rectangle((int)pos.X - 4, (int)pos.Y - 4, 8, 8), Color.White);
        _spriteBatch.Draw(_pixelTexture, new Rectangle((int)pos.X - 2, (int)pos.Y - 2, 4, 4), new Color(255, 90, 120));

        float labelY = offsetBelow ? pos.Y + 7f : pos.Y - 17f;
        DrawJapaneseText(label, new Vector2(pos.X - 28f, labelY), FontSize.Text3, new Color(255, 240, 170));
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