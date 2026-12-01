namespace FuyumiEngine.Physics;


/// <summary>空間プロファイル上の1点（グラフ・2Dプルーム描画用）</summary>
public readonly record struct PlumeSample(
    float DistanceM,        // 口からの距離 x [m]
    float BreathFraction,   // 呼気質量分率 f_b [0..1]
    float EquilibriumTempC, // 凝結潜熱考慮後の平衡温度 T_eq [℃]
    float LwcGramsPerM3,    // 凝縮液水密度 LWC [g/m³]（冬味の物理的濃さ）
    float PlumeRadiusM,     // 噴流の広がり半径 r(x) [m]
    float BuoyancyRiseM     // 有効重力 g' による浮力上昇量 Δy [m]
);
