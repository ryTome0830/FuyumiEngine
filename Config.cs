using Microsoft.Xna.Framework;


namespace FuyumiEngine;

public static class Config
{
    public static class FontSize
    {
        public const int Text1 = 28;
        public const int Text2 = 20;
        public const int Text3 = 16;
        public const int Text4 = 13;
    }

    public static class ColorTheme
    {
        public static readonly Color Background = new(16, 24, 40);
        public static readonly Color Text = new(255, 255, 255);
        public static readonly Color TextDim = new(180, 180, 180);
        public static readonly Color Accent = new(90, 130, 175);
    }

    public static class Rendering
    {
        public const int TargetFPS = 60;
        public const int WindowWidth = 1280;
        public const int WindowHeight = 720;
    }
}

