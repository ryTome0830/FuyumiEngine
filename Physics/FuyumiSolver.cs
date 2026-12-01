using System;
using System.Runtime.CompilerServices;

namespace FuyumiEngine.Physics;

/// <summary>
/// 「冬味」熱力学・流体力学ソルバー（非平衡相変化・運動量保存噴流モデル）
/// </summary>
public static class FuyumiSolver
{
    const float Gravity = 9.80665f;           // 重力加速度 [m/s²]
    const float GasConstDryAir = 287.058f;    // 乾燥空気の気体定数 R_d [J/(kg·K)]
    const float MolecularRatio = 0.62198f;    // 水蒸気/乾燥空気の分子量比
    const float CpDryAir = 1.006f;            // 乾燥空気の定圧比熱 [kJ/(kg·K)]
    const float CpVapor = 1.86f;              // 水蒸気の定圧比熱 [kJ/(kg·K)]
    const float CpLiquidWater = 4.186f;       // 液体水の定圧比熱 [kJ/(kg·K)]
    const float LatentHeat0 = 2501.0f;        // 0℃における蒸発潜熱 [kJ/kg]

    // 非平衡相変化の緩和時定数 [s]
    const float CondensationTauSec = 0.095f;  // 過飽和時の水滴成長時定数
    const float EvaporationTauSec = 0.045f;   // 未飽和時の再蒸発時定数

    /// <summary>Tetensの式による飽和水蒸気圧 e_s(T) [hPa]</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SaturationVaporPressureHPa(float tempC)
    {
        return 6.1078f * MathF.Exp(17.27f * tempC / (tempC + 237.3f));
    }

    /// <summary>飽和湿度比 w_sat(T, P) [kg/kg(da)]</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SaturationHumidityRatio(float tempC, float pressureHPa)
    {
        float es = SaturationVaporPressureHPa(tempC);
        float denom = MathF.Max(1.0f, pressureHPa - es);
        return MolecularRatio * (es / denom);
    }

    /// <summary>温度・相対湿度・大気圧から湿り空気の熱力学状態を構築</summary>
    public static AirState ComputeAirState(float tempC, float relativeHumidity, float pressureHPa)
    {
        float es = SaturationVaporPressureHPa(tempC);
        float e = es * Math.Clamp(relativeHumidity, 0f, 100f) * 0.01f;
        float w = MolecularRatio * (e / MathF.Max(1.0f, pressureHPa - e));
        float h = CpDryAir * tempC + w * (LatentHeat0 + CpVapor * tempC);

        float tempK = tempC + 273.15f;
        float rhoDa = (pressureHPa - e) * 100.0f / (GasConstDryAir * tempK);
        float rhoMoist = rhoDa * (1.0f + w);

        return new AirState(tempC, e, w, h, rhoDa, rhoMoist);
    }

    /// <summary>
    /// 呼気と外気が質量分率 f_b で混合した際の平衡温度 T_eq、平衡凝縮可能量 LWC_eq [g/m³]、混合密度 ρ_mix を計算
    /// </summary>
    public static void SolveMixingEquilibrium(
        in AirState breath,
        in AirState ambient,
        float pressureHPa,
        float f_b,
        out float eqTempC,
        out float equilibriumLwcGramsPerM3,
        out float moistDensity)
    {
        float f_a = 1.0f - f_b;
        float wMix = f_b * breath.HumidityRatio + f_a * ambient.HumidityRatio;
        float hMix = f_b * breath.EnthalpyKjPerKg + f_a * ambient.EnthalpyKjPerKg;

        float tDryMix = (hMix - LatentHeat0 * wMix) / (CpDryAir + CpVapor * wMix);
        float wSatDry = SaturationHumidityRatio(tDryMix, pressureHPa);

        if (wMix <= wSatDry)
        {
            eqTempC = tDryMix;
            equilibriumLwcGramsPerM3 = 0f;
            float eMix = pressureHPa * wMix / (MolecularRatio + wMix);
            float rhoDa = (pressureHPa - eMix) * 100.0f / (GasConstDryAir * (eqTempC + 273.15f));
            moistDensity = rhoDa * (1.0f + wMix);
            return;
        }

        // 過飽和：気相エンタルピー + 液水顕熱 (w_liq * c_pw * T) = hMix を二分法で厳密に解く
        float low = tDryMix;
        float high = MathF.Max(breath.TemperatureC, ambient.TemperatureC);

        for (int i = 0; i < 14; i++)
        {
            float mid = 0.5f * (low + high);
            float wSatMid = SaturationHumidityRatio(mid, pressureHPa);
            float wLiqMid = MathF.Max(0f, wMix - wSatMid);
            float hTotalMid = CpDryAir * mid + wSatMid * (LatentHeat0 + CpVapor * mid) + wLiqMid * CpLiquidWater * mid;

            if (hTotalMid < hMix)
            {
                low = mid;
            }
            else
            {
                high = mid;
            }
        }

        eqTempC = 0.5f * (low + high);
        float wSatEq = SaturationHumidityRatio(eqTempC, pressureHPa);
        float wLiquid = MathF.Max(0f, wMix - wSatEq);

        float eSatEq = SaturationVaporPressureHPa(eqTempC);
        float rhoDaEq = (pressureHPa - eSatEq) * 100.0f / (GasConstDryAir * (eqTempC + 273.15f));

        equilibriumLwcGramsPerM3 = wLiquid * rhoDaEq * 1000.0f;
        moistDensity = rhoDaEq * (1.0f + wMix);
    }

    /// <summary>
    /// 非平衡相変化および運動量保存減衰を含む共通1ステップ積分
    /// </summary>
    static void IntegratePlumeStep(
        in AirState ambientState,
        in AirState breathState,
        float pressureHPa,
        float initialVelocityMs,
        float mouthDiameterM,
        float entrainmentCoeff,
        float dt,
        ref float x,
        ref float y,
        ref float vx,
        ref float vy,
        ref float actualLwcGramsPerM3,
        out float breathFraction,
        out float eqTempC,
        out float equilibriumLwcGramsPerM3,
        out float radiusM)
    {
        float pathDist = MathF.Sqrt(x * x + y * y);
        float safeDiameter = MathF.Max(0.001f, mouthDiameterM);

        breathFraction = 1.0f / (1.0f + entrainmentCoeff * (pathDist / safeDiameter));

        SolveMixingEquilibrium(
            in breathState,
            in ambientState,
            pressureHPa,
            breathFraction,
            out eqTempC,
            out equilibriumLwcGramsPerM3,
            out float rhoMix);

        float tau = equilibriumLwcGramsPerM3 > actualLwcGramsPerM3 ? CondensationTauSec : EvaporationTauSec;
        float relax = 1.0f - MathF.Exp(-dt / tau);
        actualLwcGramsPerM3 += (equilibriumLwcGramsPerM3 - actualLwcGramsPerM3) * relax;
        if (actualLwcGramsPerM3 < 1e-5f)
        {
            actualLwcGramsPerM3 = 0f;
        }

        radiusM = mouthDiameterM * 0.5f + 0.11f * pathDist;

        float targetSpeed = MathF.Max(0.06f, initialVelocityMs * breathFraction);
        float currentSpeed = MathF.Sqrt(vx * vx + vy * vy);
        if (currentSpeed > 1e-5f)
        {
            float momTau = MathF.Max(0.025f, safeDiameter / MathF.Max(0.2f, entrainmentCoeff * initialVelocityMs));
            float momRelax = 1.0f - MathF.Exp(-dt / momTau);
            float nextHorizSpeed = vx + (targetSpeed - vx) * momRelax;
            vx = MathF.Max(0.04f, nextHorizSpeed);
        }

        float gPrime = Gravity * (ambientState.MoistAirDensity - rhoMix) / ambientState.MoistAirDensity;
        float buoyDamping = MathF.Exp(-1.2f * entrainmentCoeff * dt);
        vy = (vy + gPrime * dt) * buoyDamping;

        x += vx * dt;
        y += vy * dt;
    }

    /// <summary>
    /// 口から maxDistanceM までの空間プロファイルを Span に一括出力（高分解能積分＋線形補間で階段化を防止）
    /// </summary>
    public static void EvaluatePlumeProfile(
        in EnvironmentCondition env,
        in BreathCondition breath,
        float maxDistanceM,
        Span<PlumeSample> destination)
    {
        if (destination.IsEmpty)
        {
            return;
        }

        AirState ambientState = ComputeAirState(env.TemperatureC, env.RelativeHumidity, env.PressureHPa);
        AirState breathState = ComputeAirState(breath.TemperatureC, breath.RelativeHumidity, env.PressureHPa);

        int count = destination.Length;
        float invDenom = count > 1 ? 1.0f / (count - 1) : 1.0f;

        SolveMixingEquilibrium(in breathState, in ambientState, env.PressureHPa, 1.0f, out float t0, out _, out _);
        destination[0] = new PlumeSample(0f, 1.0f, t0, 0f, breath.MouthDiameterM * 0.5f, 0f);

        if (count == 1)
        {
            return;
        }

        float simX = 0f;
        float simY = 0f;
        float simVx = MathF.Max(0.05f, breath.VelocityMs);
        float simVy = 0f;
        float simActualLwc = 0f;
        float prevFb = 1.0f;
        float prevTemp = t0;
        float prevRadius = breath.MouthDiameterM * 0.5f;
        float elapsed = 0f;

        // 高速噴流でも1ステップの移動距離がサンプル間隔を下回るよう 1ms 刻みで積分
        const float simDt = 0.001f;
        const float maxSimTime = 3.5f;

        int nextSampleIdx = 1;
        float targetX = maxDistanceM * (nextSampleIdx * invDenom);

        while (nextSampleIdx < count && elapsed < maxSimTime)
        {
            float prevX = simX;
            float prevY = simY;
            float prevLwc = simActualLwc;

            IntegratePlumeStep(
                in ambientState,
                in breathState,
                env.PressureHPa,
                breath.VelocityMs,
                breath.MouthDiameterM,
                breath.EntrainmentCoeff,
                simDt,
                ref simX,
                ref simY,
                ref simVx,
                ref simVy,
                ref simActualLwc,
                out float fb,
                out float tEq,
                out _,
                out float radius);

            elapsed += simDt;

            while (nextSampleIdx < count && simX >= targetX)
            {
                float spanX = simX - prevX;
                float alpha = spanX > 1e-6f ? Math.Clamp((targetX - prevX) / spanX, 0f, 1f) : 1f;

                float interpY = prevY + (simY - prevY) * alpha;
                float interpLwc = prevLwc + (simActualLwc - prevLwc) * alpha;
                float interpFb = prevFb + (fb - prevFb) * alpha;
                float interpTemp = prevTemp + (tEq - prevTemp) * alpha;
                float interpRadius = prevRadius + (radius - prevRadius) * alpha;

                destination[nextSampleIdx] = new PlumeSample(targetX, interpFb, interpTemp, interpLwc, interpRadius, interpY);
                nextSampleIdx++;
                targetX = maxDistanceM * (nextSampleIdx * invDenom);
            }

            prevFb = fb;
            prevTemp = tEq;
            prevRadius = radius;
        }

        if (nextSampleIdx < count)
        {
            PlumeSample last = destination[nextSampleIdx - 1];
            for (int i = nextSampleIdx; i < count; i++)
            {
                float x = maxDistanceM * (i * invDenom);
                destination[i] = last with { DistanceM = x };
            }
        }
    }

    /// <summary>
    /// MonoGameのUpdate()用：パフ粒子群を dt 秒だけ進める（ゼロアロケーション）
    /// </summary>
    public static void StepPuffs(
        in EnvironmentCondition env,
        in BreathCondition breath,
        Span<PuffParticle> puffs,
        float dt)
    {
        AirState ambientState = ComputeAirState(env.TemperatureC, env.RelativeHumidity, env.PressureHPa);
        AirState breathState = ComputeAirState(breath.TemperatureC, breath.RelativeHumidity, env.PressureHPa);

        for (int i = 0; i < puffs.Length; i++)
        {
            ref PuffParticle p = ref puffs[i];
            if (!p.IsActive)
            {
                continue;
            }

            p.AgeSec += dt;

            IntegratePlumeStep(
                in ambientState,
                in breathState,
                env.PressureHPa,
                breath.VelocityMs,
                breath.MouthDiameterM,
                breath.EntrainmentCoeff,
                dt,
                ref p.X,
                ref p.Y,
                ref p.Vx,
                ref p.Vy,
                ref p.LwcGramsPerM3,
                out p.BreathFraction,
                out _,
                out float eqLwc,
                out p.RadiusM);

            if (p.AgeSec > 2.8f || (p.AgeSec > 0.30f && p.LwcGramsPerM3 <= 0.0005f && eqLwc <= 0.0005f))
            {
                p.IsActive = false;
            }
        }
    }
}