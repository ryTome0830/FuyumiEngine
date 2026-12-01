namespace FuyumiEngine.Physics;


/// <summary>湿り空気の熱力学状態（中間計算用キャッシュ）</summary>
public readonly record struct AirState(
    float TemperatureC,     // 温度 [℃]
    float VaporPressureHPa, // 水蒸気分圧 e [hPa]
    float HumidityRatio,    // 湿度比 w [kg/kg(da)]
    float EnthalpyKjPerKg,  // 比エンタルピー h [kJ/kg(da)]
    float DryAirDensity,    // 乾燥空気密度 ρ_da [kg(da)/m³]
    float MoistAirDensity   // 湿り空気密度 ρ_mix [kg/m³]
);
