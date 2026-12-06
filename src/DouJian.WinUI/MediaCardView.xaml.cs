using System;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;

namespace DouJian
{
    public sealed partial class MediaCardView : UserControl
    {
        public MediaItem Media { get; private set; }
        public event EventHandler<MediaItem> AddRequested;

        public MediaCardView()
        {
            InitializeComponent();
        }

        public void SetMedia(MediaItem media)
        {
            Media = media;
            NameText.Text = media?.Name ?? "素材";
            KindBadge.Text = media?.KindLabel ?? "素材";
            MetaText.Text = BuildMeta(media);
            ThumbIcon.Glyph = media?.Kind == MediaKind.Audio ? "\uE8D6"
                : media?.Kind == MediaKind.Image ? "\uE8B9" : "\uE714";

            bool loading = media?.IsLoading == true;
            LoadingRing.IsActive = loading;
            LoadingRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            if (loading)
            {
                ThumbImage.Visibility = Visibility.Collapsed;
                ThumbIcon.Visibility = Visibility.Collapsed;
                return;
            }

            string imagePath = media?.ThumbPath;
            if (!string.IsNullOrWhiteSpace(imagePath) && File.Exists(imagePath))
            {
                try
                {
                    ThumbImage.Source = new BitmapImage(new Uri("file:///" + imagePath.Replace("\\", "/")));
                    ThumbImage.Visibility = Visibility.Visible;
                    ThumbIcon.Visibility = Visibility.Collapsed;
                    return;
                }
                catch { }
            }

            ThumbImage.Visibility = Visibility.Collapsed;
            ThumbIcon.Visibility = Visibility.Visible;
        }

        private static string BuildMeta(MediaItem media)
        {
            if (media == null) return "";
            if (media.Kind == MediaKind.Image) return "图片 · 默认 5 秒";
            var t = TimeSpan.FromSeconds(Math.Max(0, media.Duration));
            string duration = t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
            return $"{media.KindLabel} · {duration}";
        }

        private void Card_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            Card.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardHoverBrush"];
            Card.BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentSoftBrush"];
        }

        private void Card_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            Card.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardBrush"];
            Card.BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["StrokeBrush"];
        }

        private void Card_Tapped(object sender, TappedRoutedEventArgs e)
        {
            // 单击只做选中反馈，双击才加入时间线，避免误操作。
            Card.BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentBrush"];
        }

        private void Card_DragStarting(UIElement sender, DragStartingEventArgs e)
        {
            if (Media == null)
            {
                e.Cancel = true;
                return;
            }

            e.Data.SetText("doujian-media:" + Media.Id);
            e.Data.RequestedOperation = DataPackageOperation.Copy;
        }

        private void Card_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            if (Media != null)
                AddRequested?.Invoke(this, Media);
            e.Handled = true;
        }
    }
}
