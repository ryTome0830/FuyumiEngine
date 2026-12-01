namespace FuyumiEngine.Physics;


/// <summary>MonoGameでリアルタイムに飛ばす非定常パフ粒子（ミュータブル値型）</summary>
public struct PuffParticle
{
    public float X;             // 水平位置 [m]
    public float Y;             // 鉛直位置 [m] (上が正)
    public float Vx;            // 水平速度 [m/s]
    public float Vy;            // 鉛直速度 [m/s]
    public float AgeSec;        // 経過時間 [s]
    public float RadiusM;       // 現在の半径 [m]
    public float BreathFraction;// 現在の呼気質量分率 f_b [0..1]
    public float LwcGramsPerM3; // 現在のLWC [g/m³]
    public bool IsActive;
}
