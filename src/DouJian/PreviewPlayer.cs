using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Windows.Controls;

namespace DouJian
{
    public class PreviewPlayer : System.Windows.Forms.UserControl
    {
        private readonly ElementHost _host;
        private readonly MediaElement _media;
        private bool _hasMedia;
        private bool _playing;
        private double _pendingStart;

        public event EventHandler MediaOpened;
        public event EventHandler MediaFailedEvent;
        public event EventHandler PlayStateChanged;

        public bool HasMedia => _hasMedia;
        public bool IsPlaying => _hasMedia && _playing;
        public double Position => _hasMedia ? _media.Position.TotalSeconds : 0;
        public double Duration => _hasMedia ? _media.NaturalDuration.HasTimeSpan ? _media.NaturalDuration.TimeSpan.TotalSeconds : 0 : 0;
        public string CurrentFile { get; private set; }

        public double Volume
        {
            get => _media.Volume;
            set => _media.Volume = Math.Max(0, Math.Min(1, value));
        }

        public PreviewPlayer()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Black;

            _media = new MediaElement
            {
                LoadedBehavior = MediaState.Manual,
                UnloadedBehavior = MediaState.Manual,
                Stretch = System.Windows.Media.Stretch.Uniform,
                Volume = 1.0,
                ScrubbingEnabled = true,
                IsMuted = false
            };
            _media.MediaOpened += (s, e) =>
            {
                _hasMedia = true;
                try
                {
                    if (_pendingStart > 0.01)
                        _media.Position = TimeSpan.FromSeconds(_pendingStart);
                }
                catch { }
                Ffmpeg.Log($"Media opened: dur={Duration:0.###} pos={Position:0.###} source={CurrentFile}");
                if (_playing)
                {
                    try { _media.Play(); } catch { }
                }
                MediaOpened?.Invoke(this, EventArgs.Empty);
            };
            _media.MediaFailed += (s, e) =>
            {
                _hasMedia = false;
                _playing = false;
                Ffmpeg.Log("MediaElement failed: " + e.ErrorException);
                MediaFailedEvent?.Invoke(this, EventArgs.Empty);
            };
            _media.MediaEnded += (s, e) =>
            {
                _playing = false;
                PlayStateChanged?.Invoke(this, EventArgs.Empty);
            };

            _host = new ElementHost
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Black,
                Child = _media
            };
            Controls.Add(_host);
        }

        public new void Load(string path, double startSeconds = 0)
        {
            try
            {
                CloseMedia();
                if (!File.Exists(path)) return;
                _pendingStart = Math.Max(0, startSeconds);
                _media.Source = new Uri(Path.GetFullPath(path));
                _media.Position = TimeSpan.FromSeconds(_pendingStart);
                _hasMedia = true;
                _playing = false;
                CurrentFile = path;
            }
            catch (Exception ex)
            {
                Ffmpeg.Log("Preview load failed: " + ex);
                _hasMedia = false;
                MediaFailedEvent?.Invoke(this, EventArgs.Empty);
            }
        }

        public void Play()
        {
            if (!_hasMedia) return;
            try
            {
                _media.Play();
                _playing = true;
                Ffmpeg.Log($"Preview play: pos={Position:0.###} dur={Duration:0.###} source={CurrentFile}");
                PlayStateChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex) { Ffmpeg.Log("Preview play failed: " + ex.Message); }
        }

        public void Pause()
        {
            if (!_hasMedia) return;
            try
            {
                _media.Pause();
                _playing = false;
                Ffmpeg.Log($"Preview pause: pos={Position:0.###}");
                PlayStateChanged?.Invoke(this, EventArgs.Empty);
            }
            catch { }
        }

        public void Stop()
        {
            if (!_hasMedia) return;
            try { _media.Stop(); _media.Position = TimeSpan.Zero; _playing = false; PlayStateChanged?.Invoke(this, EventArgs.Empty); } catch { }
        }

        public void Seek(double seconds)
        {
            if (!_hasMedia) return;
            try
            {
                var d = Duration;
                if (d > 0) seconds = Math.Max(0, Math.Min(d - 0.05, seconds));
                _media.Position = TimeSpan.FromSeconds(Math.Max(0, seconds));
            }
            catch { }
        }

        public void CloseMedia()
        {
            try
            {
                _media.Stop();
                _media.Close();
                _media.Source = null;
            }
            catch { }
            _hasMedia = false;
            _playing = false;
            _pendingStart = 0;
            CurrentFile = null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CloseMedia();
                _host?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
