namespace FuyumiEngine.Physics;

/// <summary>呼気パラメータ（「はー」「ふー」の定義）</summary>
public readonly record struct BreathCondition(
    float TemperatureC,     // 呼気温度 T_b [℃] (通常 33〜36)
    float RelativeHumidity, // 呼気相対湿度 H_b [0..100 %] (通常 90〜95)
    float VelocityMs,       // 初速度 v_0 [m/s] (はー: ~1.0, ふー: ~6.0)
    float MouthDiameterM,   // 口の等価直径 d [m] (はー: ~0.035, ふー: ~0.012)
    float EntrainmentCoeff = 0.32f // 自由噴流の連行定数 (円形乱流噴流: ~0.32)
)
{
    public static BreathCondition Haa => new(34.5f, 95.0f, 1.0f, 0.035f, 0.28f);
    public static BreathCondition Fuu => new(34.0f, 92.0f, 6.5f, 0.012f, 0.32f);
}
