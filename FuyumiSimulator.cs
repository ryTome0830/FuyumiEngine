using System;
using System.Collections.Concurrent;
using FuyumiEngine.Physics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using FontSize = FuyumiEngine.Config.FontSize;

namespace FuyumiEngine;

public partial class FuyumiSimulator : Game
{
    const int DefaultWindowWidth = 1600;
    const int DefaultWindowHeight = 900;
    const int MaxPuffs = 3200;

    const float FixedBreathTempC = 34.5f;
    const float FixedBreathHumPct = 95.0f;
    const float FixedEntrainmentCoeff = 0.30f;

    // ボリューム光学描画パラメータ（Mie散乱質量消散係数 k_ext = 3*Q_ext / (4*ρ_w*r_eff)）
    const int VolumeCellPx = 4;
    const float ExtinctionEfficiencyQ = 2.0f;
    const float DropletEffectiveRadiusM = 2.2e-6f;
    const float LiquidWaterDensityGm3 = 1.0e6f;
    const float MassExtinctionCoeffM2PerG = 3.0f * ExtinctionEfficiencyQ / (4.0f * LiquidWaterDensityGm3 * DropletEffectiveRadiusM);

    // 視認性ゲイン（値を大きくすると息が濃くくっきり見える）
    const float VisualContrastGain = 5.8f;

    readonly GraphicsDeviceManager _graphics;
    SpriteBatch _spriteBatch = null!;
    Texture2D _pixelTexture = null!;

    Texture2D _volumeTexture;
    float[] _lwpGrid = [];
    float[] _vaporGrid = [];
    Color[] _volumePixels = [];
    int _volGridW;
    int _volGridH;

    readonly PuffParticle[] _puffs = new PuffParticle[MaxPuffs];
    readonly float[] _puffParcelVolumesM3 = new float[MaxPuffs];
    readonly Random _rng = new(1337);

    // 気象パラメータ
    float _ambientTempC = 5.0f;
    float _ambientHumPct = 65.0f;
    string _activeWeatherPresetName = "冬の通学路";

    // 呼吸パラメータ
    float _breathVelocityMs = 1.0f;
    float _mouthDiameterMm = 35.0f;
    string _activeBreathPresetName = "はー";

    // 冬味判定しきい値（物理光学的厚さ τ_phys = k_ext * LWP）
    // Koschmiederの視覚識別限界（C≈2% → τ≈0.02）およびWMO実用視認基準（C≈5% → τ≈0.05）に基づく
    const float FuyumiTauThresholdFaint = 0.02f;   // ほのかな冬味
    const float FuyumiTauThresholdClear = 0.05f;   // しっかり冬味
    const float FuyumiTauThresholdDense = 0.15f;   // 特濃冬味

    PlumeMetrics _lastPlumeMetrics;
    EnvironmentCondition _env = new(5.0f, 65.0f);
    BreathCondition _currentBreath = new(FixedBreathTempC, FixedBreathHumPct, 1.0f, 0.035f, FixedEntrainmentCoeff);

    float _distanceAccumulator;
    float _mouthOpenRatio;
    float _autoLoopTimer;
    bool _autoRepeat = true;
    bool _isMouseExhaling;
    bool _isExhaling;

    UiPointerState _prevPointerState;
    KeyboardState _prevKeyState;
    readonly ConcurrentQueue<Action> _gameThreadActions = new();

    public FuyumiSimulator()
    {
        _graphics = new(this)
        {
            SynchronizeWithVerticalRetrace = true,
            HardwareModeSwitch = false
        };

#if !ANDROID
        _graphics.PreferredBackBufferWidth = DefaultWindowWidth;
        _graphics.PreferredBackBufferHeight = DefaultWindowHeight;
        // 非アクティブ時は約10FPS相当までスリープを伸ばす
#endif
        InactiveSleepTime = TimeSpan.FromMilliseconds(100);

#if ANDROID
        Window.AllowUserResizing = false;
        IsMouseVisible = false;
#else
        Window.AllowUserResizing = true;
        IsMouseVisible = true;
#endif
        Window.Title = "Fuyumi Simulator";
    }

    protected override void LoadContent()
    {
        _spriteBatch = new(GraphicsDevice);
        InitializeJapaneseFont();
        InitializeUiControls();
        Window.TextInput += OnWindowTextInput;
        _pixelTexture = CreateSolidPixelTexture();

        ApplyWeatherPreset(_weatherPresets[1]);
        ApplyBreathPreset(isFuu: false);
    }

    protected override void Update(GameTime gameTime)
    {
        while (_gameThreadActions.TryDequeue(out Action action))
        {
            action();
        }

        if (!IsActive)
        {
            _isMouseExhaling = false;
            CancelUiInteractions();
            base.Update(gameTime);
            return;
        }

        float dt = MathF.Min(0.05f, (float)gameTime.ElapsedGameTime.TotalSeconds);
        UiPointerState pointerState = GetPointerInputState();
        KeyboardState keyState = Keyboard.GetState();

        if (!IsTextInputActive && keyState.IsKeyDown(Keys.F11) && _prevKeyState.IsKeyUp(Keys.F11))
        {
            ToggleFullScreen();
        }

        int screenW = GraphicsDevice.Viewport.Width;
        int screenH = GraphicsDevice.Viewport.Height;
        UiLayout layout = ComputeUiLayout((int)(screenW / UiScale), (int)(screenH / UiScale));

        ApplyUiLayout(in layout);
        UpdateUiControls(pointerState, in layout);

        _env = new(_ambientTempC, _ambientHumPct);
        _currentBreath = new(
            FixedBreathTempC,
            FixedBreathHumPct,
            _breathVelocityMs,
            _mouthDiameterMm * 0.001f,
            FixedEntrainmentCoeff);

        bool autoExhale = false;
        if (_autoRepeat)
        {
            _autoLoopTimer = (_autoLoopTimer + dt) % 3.6f;
            autoExhale = _autoLoopTimer < 2.0f;
        }

        _isExhaling = _isMouseExhaling || autoExhale;

        float diameterNormalized = Math.Clamp((_mouthDiameterMm - 8f) / (45f - 8f), 0f, 1f);
        float targetOpen = _isExhaling ? (0.18f + 0.82f * diameterNormalized) : 0.05f;
        _mouthOpenRatio = MathHelper.Lerp(_mouthOpenRatio, targetOpen, 14f * dt);

        if (_isExhaling)
        {
            EmitPuffsByDistance(dt);
        }
        else
        {
            _distanceAccumulator = 0f;
        }

        FuyumiSolver.StepPuffs(in _env, in _currentBreath, _puffs.AsSpan(), dt);

        _prevPointerState = pointerState;
        _prevKeyState = keyState;
        base.Update(gameTime);
    }

    internal void PostToGameThread(Action action)
    {
        _gameThreadActions.Enqueue(action);
    }

    void ToggleFullScreen()
    {
        if (!_graphics.IsFullScreen)
        {
            DisplayMode display = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
            _graphics.PreferredBackBufferWidth = display.Width;
            _graphics.PreferredBackBufferHeight = display.Height;
            _graphics.IsFullScreen = true;
        }
        else
        {
            _graphics.PreferredBackBufferWidth = DefaultWindowWidth;
            _graphics.PreferredBackBufferHeight = DefaultWindowHeight;
            _graphics.IsFullScreen = false;
        }

        _graphics.ApplyChanges();
    }

    void ApplyBreathPreset(bool isFuu)
    {
        if (isFuu)
        {
            _breathVelocityMs = 6.5f;
            _mouthDiameterMm = 12.0f;
            _activeBreathPresetName = "ふー";
        }
        else
        {
            _breathVelocityMs = 1.0f;
            _mouthDiameterMm = 35.0f;
            _activeBreathPresetName = "はー";
        }
    }

    void EmitPuffsByDistance(float dt)
    {
        float speed = MathF.Max(0.4f, _currentBreath.VelocityMs);
        float spawnSpacingM = speed > 3.0f ? 0.008f : 0.006f;

        float mouthAreaM2 = MathF.PI * 0.25f * _currentBreath.MouthDiameterM * _currentBreath.MouthDiameterM;
        float parcelVolumeM3 = mouthAreaM2 * spawnSpacingM;

        _distanceAccumulator += speed * dt;

        while (_distanceAccumulator >= spawnSpacingM)
        {
            _distanceAccumulator -= spawnSpacingM;
            SpawnSinglePuff(parcelVolumeM3);
        }
    }

    void SpawnSinglePuff(float parcelVolumeM3)
    {
        int targetIndex = -1;
        float oldestAge = -1f;

        for (int i = 0; i < MaxPuffs; i++)
        {
            if (!_puffs[i].IsActive)
            {
                targetIndex = i;
                break;
            }

            if (_puffs[i].AgeSec > oldestAge)
            {
                oldestAge = _puffs[i].AgeSec;
                targetIndex = i;
            }
        }

        if (targetIndex < 0)
        {
            return;
        }

        ref PuffParticle p = ref _puffs[targetIndex];

        float angleJitter = ((float)_rng.NextDouble() - 0.5f) * 0.14f;
        float speedJitter = 0.92f + (float)_rng.NextDouble() * 0.16f;
        float speed = _currentBreath.VelocityMs * speedJitter;
        float yOffset = ((float)_rng.NextDouble() - 0.5f) * _currentBreath.MouthDiameterM * 0.50f;

        p.X = 0.002f;
        p.Y = yOffset;
        p.Vx = MathF.Cos(angleJitter) * speed;
        p.Vy = MathF.Sin(angleJitter) * speed;
        p.AgeSec = 0f;
        p.RadiusM = _currentBreath.MouthDiameterM * 0.50f;
        p.BreathFraction = 1f;
        p.LwcGramsPerM3 = 0f;
        p.IsActive = true;

        _puffParcelVolumesM3[targetIndex] = parcelVolumeM3;
    }

    protected override void Draw(GameTime gameTime)
    {

        int screenW = (int)(GraphicsDevice.Viewport.Width / UiScale);
        int screenH = (int)(GraphicsDevice.Viewport.Height / UiScale);
        if (screenW <= 0 || screenH <= 0)
        {
            base.Draw(gameTime);
            return;
        }

        float coldness = Math.Clamp((20f - _env.TemperatureC) / 30f, 0f, 1f);
        Color bgColor = Color.Lerp(new Color(40, 52, 72), new Color(11, 18, 34), coldness);
        GraphicsDevice.Clear(bgColor);

        UiLayout layout = ComputeUiLayout(screenW, screenH);

        _spriteBatch.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            SamplerState.LinearClamp,
            null,
            null,
            transformMatrix: Matrix.CreateScale(UiScale));

        DrawDistanceGrid(in layout);
        DrawTheoreticalPlumeGuide(in layout);
        DrawMouthIndicator(layout.MouthOrigin, layout.PixelsPerMeter);

        PlumeMetrics metrics;
        if (IsActive || _volumeTexture == null)
        {
            metrics = DrawVolumetricPlume(in layout);
            _lastPlumeMetrics = metrics;
        }
        else
        {
            _spriteBatch.Draw(_volumeTexture, layout.StageRect, Color.White);
            metrics = _lastPlumeMetrics;
        }
        
        DrawAllUiPanels(in layout, in metrics);
        
        _spriteBatch.End();

        base.Draw(gameTime);
    }

    void DrawDistanceGrid(in UiLayout layout)
    {
        Color gridColor = new(255, 255, 255, 24);
        Vector2 origin = layout.MouthOrigin;
        float pixelsPerMeter = layout.PixelsPerMeter;
        float topY = layout.StageRect.Top + 12f;
        float bottomY = layout.StageRect.Bottom - 28f;

        for (int cm = 10; cm <= 60; cm += 10)
        {
            float x = origin.X + cm * 0.01f * pixelsPerMeter;
            if (x > layout.StageRect.Right - 16f)
            {
                break;
            }

            DrawLine(new Vector2(x, topY), new Vector2(x, bottomY), 1f, gridColor);
            DrawJapaneseText($"{cm}cm", new Vector2(x - 16f, bottomY + 6f), FontSize.Text1, new Color(175, 200, 230, 195));
        }

        float axisEndX = MathF.Min(layout.StageRect.Right - 12f, origin.X + 0.62f * pixelsPerMeter);
        DrawLine(new Vector2(origin.X, origin.Y), new Vector2(axisEndX, origin.Y), 1f, new Color(255, 255, 255, 36));
    }

    void DrawTheoreticalPlumeGuide(in UiLayout layout)
    {
        Span<PlumeSample> profile = stackalloc PlumeSample[64];
        FuyumiSolver.EvaluatePlumeProfile(in _env, in _currentBreath, 0.60f, profile);

        Vector2 origin = layout.MouthOrigin;
        float pixelsPerMeter = layout.PixelsPerMeter;

        for (int i = 1; i < profile.Length; i++)
        {
            PlumeSample prev = profile[i - 1];
            PlumeSample curr = profile[i];

            Vector2 p0 = new(origin.X + prev.DistanceM * pixelsPerMeter, origin.Y - prev.BuoyancyRiseM * pixelsPerMeter);
            Vector2 p1 = new(origin.X + curr.DistanceM * pixelsPerMeter, origin.Y - curr.BuoyancyRiseM * pixelsPerMeter);

            float intensity = Math.Clamp(curr.LwcGramsPerM3 / 0.45f, 0f, 1f);
            Color lineColor = Color.Lerp(new Color(100, 140, 180, 45), new Color(120, 225, 255, 195), intensity);
            DrawLine(p0, p1, 2f, lineColor);
        }
    }

    void DrawMouthIndicator(Vector2 origin, float pixelsPerMeter)
    {
        float fullDiameterPx = _currentBreath.MouthDiameterM * pixelsPerMeter;
        float openHeight = MathF.Max(4f, fullDiameterPx * _mouthOpenRatio);

        Rectangle upperLip = new((int)origin.X - 28, (int)(origin.Y - openHeight * 0.5f - 10f), 28, 10);
        Rectangle lowerLip = new((int)origin.X - 28, (int)(origin.Y + openHeight * 0.5f), 28, 10);
        Rectangle throat = new((int)origin.X - 36, (int)(origin.Y - openHeight * 0.5f), 12, (int)openHeight);

        _spriteBatch.Draw(_pixelTexture, throat, new Color(50, 35, 55, 230));
        _spriteBatch.Draw(_pixelTexture, upperLip, new Color(225, 155, 162, 245));
        _spriteBatch.Draw(_pixelTexture, lowerLip, new Color(225, 155, 162, 245));
    }

    PlumeMetrics DrawVolumetricPlume(in UiLayout layout)
    {
        Rectangle stage = layout.StageRect;
        int gridW = Math.Max(16, stage.Width / VolumeCellPx);
        int gridH = Math.Max(16, stage.Height / VolumeCellPx);

        EnsureVolumeBuffers(gridW, gridH);
        Array.Clear(_lwpGrid, 0, gridW * gridH);
        Array.Clear(_vaporGrid, 0, gridW * gridH);

        float maxLwc = 0f;
        Vector2 origin = layout.MouthOrigin;
        float pixelsPerMeter = layout.PixelsPerMeter;
        float invCellPx = 1.0f / VolumeCellPx;

        for (int i = 0; i < MaxPuffs; i++)
        {
            ref readonly PuffParticle p = ref _puffs[i];
            if (!p.IsActive) { continue; }
            if (p.LwcGramsPerM3 > maxLwc) { maxLwc = p.LwcGramsPerM3; }
            if (p.LwcGramsPerM3 <= 1e-4f && p.BreathFraction <= 1e-3f) { continue; }

            float centerPxX = origin.X + p.X * pixelsPerMeter - stage.X;
            float centerPxY = origin.Y - p.Y * pixelsPerMeter - stage.Y;
            float radiusPx = MathF.Max(3f, p.RadiusM * pixelsPerMeter);
            float radiusCells = radiusPx * invCellPx;

            int minCx = Math.Max(0, (int)MathF.Floor((centerPxX - radiusPx) * invCellPx));
            int maxCx = Math.Min(gridW - 1, (int)MathF.Ceiling((centerPxX + radiusPx) * invCellPx));
            int minCy = Math.Max(0, (int)MathF.Floor((centerPxY - radiusPx) * invCellPx));
            int maxCy = Math.Min(gridH - 1, (int)MathF.Ceiling((centerPxY + radiusPx) * invCellPx));

            if (minCx > maxCx || minCy > maxCy)
            {
                continue;
            }

            float safeFb = MathF.Max(0.02f, p.BreathFraction);
            float mixedVolumeM3 = _puffParcelVolumesM3[i] / safeFb;
            float liquidMassGrams = p.LwcGramsPerM3 * mixedVolumeM3;

            float kernelNorm = 2.0f / (MathF.PI * p.RadiusM * p.RadiusM);
            float lwpPeak = liquidMassGrams * kernelNorm;
            float vaporPeak = p.BreathFraction * 0.024f;

            float invR2 = 1.0f / MathF.Max(0.25f, radiusCells * radiusCells);
            float centerCellX = centerPxX * invCellPx;
            float centerCellY = centerPxY * invCellPx;

            for (int cy = minCy; cy <= maxCy; cy++)
            {
                float dy = cy + 0.5f - centerCellY;
                float dy2 = dy * dy;
                int rowOffset = cy * gridW;

                for (int cx = minCx; cx <= maxCx; cx++)
                {
                    float dx = cx + 0.5f - centerCellX;
                    float r2Norm = (dx * dx + dy2) * invR2;
                    if (r2Norm >= 1.0f)
                    {
                        continue;
                    }

                    float weight = 1.0f - r2Norm;
                    int idx = rowOffset + cx;
                    _lwpGrid[idx] += lwpPeak * weight;
                    _vaporGrid[idx] += vaporPeak * weight;
                }
            }
        }

        float maxOpticalDepthPhys = 0f;
        int totalCells = gridW * gridH;
        for (int idx = 0; idx < totalCells; idx++)
        {
            float lwp = _lwpGrid[idx];
            if (lwp <= 1e-6f && _vaporGrid[idx] <= 1e-5f)
            {
                _volumePixels[idx] = Color.Transparent;
                continue;
            }

            // 判定に使う純粋な物理光学的厚さ τ_phys
            float opticalDepthPhys = MassExtinctionCoeffM2PerG * lwp;
            if (opticalDepthPhys > maxOpticalDepthPhys)
            {
                maxOpticalDepthPhys = opticalDepthPhys;
            }

            // 描画用の視認性ゲインを適用した光学的厚さ
            float visualOpticalDepth = opticalDepthPhys * VisualContrastGain;
            float fogAlpha = 1.0f - MathF.Exp(-visualOpticalDepth);

            float uncondensedTrace = MathF.Min(0.035f, _vaporGrid[idx] * 0.22f);
            float alpha = Math.Clamp(MathF.Max(fogAlpha, uncondensedTrace), 0f, 0.88f);

            // 息の色（乗算済みアルファ：R, G, B の比率で色味を変更可能）
            _volumePixels[idx] = new Color(alpha * 0.94f, alpha * 0.98f, alpha * 1.00f, alpha);
        }

        _volumeTexture!.SetData(_volumePixels, 0, totalCells);
        _spriteBatch.Draw(_volumeTexture, stage, Color.White);

        float peakContrastPct = (1.0f - MathF.Exp(-maxOpticalDepthPhys)) * 100f;
        return new PlumeMetrics(maxLwc, maxOpticalDepthPhys, peakContrastPct);
    }

    void EnsureVolumeBuffers(int gridW, int gridH)
    {
        if (_volumeTexture != null && _volGridW == gridW && _volGridH == gridH)
        {
            return;
        }

        _volumeTexture?.Dispose();
        _volumeTexture = new Texture2D(GraphicsDevice, gridW, gridH, false, SurfaceFormat.Color);
        _volGridW = gridW;
        _volGridH = gridH;

        int size = gridW * gridH;
        _lwpGrid = new float[size];
        _vaporGrid = new float[size];
        _volumePixels = new Color[size];
    }

    Texture2D CreateSolidPixelTexture()
    {
        Texture2D tex = new(GraphicsDevice, 1, 1);
        Color[] data = [Color.White];
        tex.SetData(data);
        return tex;
    }
}