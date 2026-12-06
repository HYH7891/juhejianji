using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace DouJian
{
    /// <summary>
    /// 应用配色。界面里的画刷对象保持不变，只改颜色，
    /// 这样 XAML 里已经 StaticResource 绑定的控件也会一起变色。
    /// </summary>
    public static class ThemePalette
    {
        public static bool IsLight { get; private set; }

        private static readonly (string Key, Color Dark, Color Light)[] Colors =
        {
            ("TextBrush",           Color.FromArgb(255, 247, 249, 255), Color.FromArgb(255, 27, 34, 48)),
            ("MutedBrush",          Color.FromArgb(255, 174, 183, 202), Color.FromArgb(255, 92, 102, 120)),
            ("Muted2Brush",         Color.FromArgb(255, 125, 135, 156), Color.FromArgb(255, 125, 135, 151)),
            ("AccentBrush",         Color.FromArgb(255, 139, 109, 255), Color.FromArgb(255, 109, 74, 255)),
            ("AccentSoftBrush",     Color.FromArgb(61, 139, 109, 255),  Color.FromArgb(38, 109, 74, 255)),
            ("CyanBrush",           Color.FromArgb(255, 34, 211, 238),  Color.FromArgb(255, 8, 145, 178)),
            ("GreenBrush",          Color.FromArgb(255, 52, 211, 153),  Color.FromArgb(255, 5, 150, 105)),
            ("DangerBrush",         Color.FromArgb(255, 248, 113, 113), Color.FromArgb(255, 220, 38, 38)),
            ("PanelBrush",          Color.FromArgb(184, 21, 27, 38),    Color.FromArgb(217, 255, 255, 255)),
            ("PanelStrongBrush",    Color.FromArgb(255, 26, 34, 49),    Color.FromArgb(255, 255, 255, 255)),
            ("CardBrush",           Color.FromArgb(204, 32, 41, 57),    Color.FromArgb(242, 255, 255, 255)),
            ("CardHoverBrush",      Color.FromArgb(230, 42, 53, 72),    Color.FromArgb(255, 255, 255, 255)),
            ("StrokeBrush",         Color.FromArgb(34, 255, 255, 255),  Color.FromArgb(34, 0, 0, 0)),
            ("StrokeSoftBrush",     Color.FromArgb(18, 255, 255, 255),  Color.FromArgb(16, 0, 0, 0)),
            ("StageBrush",          Color.FromArgb(242, 5, 7, 11),      Color.FromArgb(255, 242, 244, 247)),
            ("HomeBrush",           Color.FromArgb(255, 11, 14, 21),    Color.FromArgb(255, 244, 246, 250)),
            ("MainTrackBrush",      Color.FromArgb(255, 20, 24, 33),    Color.FromArgb(255, 205, 210, 220)),
            ("SubTrackBrush",       Color.FromArgb(28, 255, 255, 255),  Color.FromArgb(18, 0, 0, 0)),
            ("GhostBrush",          Color.FromArgb(18, 255, 255, 255),  Color.FromArgb(15, 0, 0, 0)),
            ("GhostBorderBrush",    Color.FromArgb(24, 255, 255, 255),  Color.FromArgb(26, 0, 0, 0)),
            ("BadgeBrush",          Color.FromArgb(22, 255, 255, 255),  Color.FromArgb(18, 0, 0, 0)),
            ("RulerBarBrush",       Color.FromArgb(26, 11, 15, 24),     Color.FromArgb(15, 0, 0, 0)),
            ("TrackBarBrush",       Color.FromArgb(36, 11, 15, 24),     Color.FromArgb(10, 0, 0, 0)),
            ("ThumbPlaceholderBrush", Color.FromArgb(51, 16, 22, 34),   Color.FromArgb(20, 0, 0, 0)),
            ("WelcomeOverlayBrush", Color.FromArgb(217, 8, 11, 18),     Color.FromArgb(230, 247, 248, 251)),
            ("BadgeOverlayBrush",   Color.FromArgb(204, 11, 15, 24),    Color.FromArgb(204, 11, 15, 24)),
            ("PurpleBrush",         Color.FromArgb(255, 192, 132, 252), Color.FromArgb(255, 124, 58, 237)),
            ("SliderTrackBrush",    Color.FromArgb(51, 255, 255, 255),   Color.FromArgb(34, 0, 0, 0)),
            ("SliderTrackHoverBrush", Color.FromArgb(68, 255, 255, 255), Color.FromArgb(51, 0, 0, 0)),
            ("SliderTrackPressedBrush", Color.FromArgb(85, 255, 255, 255), Color.FromArgb(68, 0, 0, 0)),
            ("SliderOuterThumbBrush", Color.FromArgb(255, 58, 58, 58),   Color.FromArgb(255, 255, 255, 255))
        };

        public static void Apply(bool light)
        {
            IsLight = light;
            App.IsLightMode = light;

            var resources = Application.Current.Resources;
            foreach (var entry in Colors)
            {
                if (resources.ContainsKey(entry.Key) && resources[entry.Key] is SolidColorBrush brush)
                    brush.Color = light ? entry.Light : entry.Dark;
            }
        }
    }
}
