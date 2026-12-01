namespace FuyumiEngine.Physics;

/// <summary>外気環境パラメータ（すべて値型・不変）</summary>
public readonly record struct EnvironmentCondition(
    float TemperatureC,     // 外気温 T_a [℃]
    float RelativeHumidity, // 外気相対湿度 H_a [0..100 %]
    float PressureHPa = 1013.25f // 大気圧 P [hPa]
);
