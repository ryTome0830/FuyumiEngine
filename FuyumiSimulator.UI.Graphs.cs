using System;
using System.Globalization;
using FuyumiEngine.Physics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using FontSize = FuyumiEngine.Config.FontSize;
namespace FuyumiEngine;

public partial class FuyumiSimulator
{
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
}
