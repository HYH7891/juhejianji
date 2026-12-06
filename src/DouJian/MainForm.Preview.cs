using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DouJian
{
    public partial class MainForm
    {
        private readonly Stopwatch _previewWatch = new Stopwatch();
        private bool _syncingPlayback;

        private void SchedulePreview(bool immediate = false)
        {
            _previewDirty = true;
            if (_closingConfirmed) return;
            if (_project.Clips.Count == 0)
            {
                _previewDebounce?.Stop();
                try { _preview.CloseMedia(); } catch { }
                ShowPreviewLoading(false);
                ShowPreviewError(null);
                ShowWelcome(true);
                SetPreviewBadge(false);
                return;
            }
            ShowWelcome(false);
            if (_renderingPreview)
            {
                SetPreviewBadge(true, "● 有新改动，稍后更新");
                return;
            }
            if (!_autoPreview)
            {
                SetPreviewBadge(true, "● 点我刷新预览");
                SetStatus("预览待更新 · 点“刷新预览”或播放", false);
                return;
            }
            SetPreviewBadge(true, "● 预览待更新");
            _previewDebounce.Stop();
            if (immediate)
            {
                _previewDebounce.Interval = 80;
            }
            else
            {
                _previewDebounce.Interval = 1300;
            }
            _previewDebounce.Start();
        }

        private async Task RefreshPreviewAsync(bool manual)
        {
            if (_project.Clips.Count == 0)
            {
                if (manual) ShowToast("时间线上还没有片段");
                ShowWelcome(true);
                return;
            }
            if (!Ffmpeg.Available)
            {
                ShowPreviewError("找不到 ffmpeg.exe。\n请确认它和聚合剪辑.exe 在同一个文件夹里，然后重新打开聚合剪辑。");
                return;
            }
            if (_renderingPreview)
            {
                _previewDirty = true;
                if (manual) _playWhenReady = _playWhenReady || false;
                return;
            }

            FlushEditGroup();
            _previewDebounce.Stop();
            _previewGen++;
            int gen = _previewGen;
            _previewCts?.Cancel();
            _previewCts?.Dispose();
            _previewCts = new CancellationTokenSource();
            var ct = _previewCts.Token;
            _renderingPreview = true;
            _previewDirty = false;
            _previewWatch.Restart();

            ShowWelcome(false);
            ShowPreviewError(null);
            ShowPreviewLoading(true, "正在准备画面…");
            SetPreviewBadge(false);
            SetStatus("正在生成预览…", false);

            string outPath = Path.Combine(Ffmpeg.CacheDir, "preview_" + gen + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".mp4");
            Project snapshot;
            try
            {
                snapshot = _project.Clone();
            }
            catch
            {
                snapshot = _project;
            }

            try
            {
                string file = await RenderEngine.RenderAsync(
                    snapshot,
                    outPath,
                    new RenderSettings { Preview = true },
                    (pct, stage) => OnPreviewProgress(gen, pct, stage),
                    ct);

                if (gen != _previewGen || ct.IsCancellationRequested)
                {
                    TryDelete(file);
                    return;
                }
                if (!File.Exists(file))
                    throw new FileNotFoundException("预览文件没有生成出来");

                _previewWatch.Stop();
                string old = _preview.CurrentFile;
                _preview.Load(file, Math.Min(_timeline.Playhead, Math.Max(0, snapshot.Duration - 0.1)));
                _lastPreviewFile = file;
                ShowPreviewLoading(false);
                LayoutStage();
                if (!string.IsNullOrEmpty(old) && !string.Equals(old, file, StringComparison.OrdinalIgnoreCase))
                    TryDelete(old);
                SetStatus($"● 预览就绪 · {TimeText.Short(snapshot.Duration)} · 用了 {_previewWatch.Elapsed.TotalSeconds:0.0} 秒", false);

                if (_playWhenReady)
                {
                    _playWhenReady = false;
                    _preview.Play();
                    _playTimer.Start();
                    UpdatePlayButton();
                }
                else if (_preview.IsPlaying)
                {
                    _playTimer.Start();
                }
                if (_previewDirty)
                {
                    SchedulePreview(false);
                }
            }
            catch (OperationCanceledException)
            {
                TryDelete(outPath);
            }
            catch (Exception ex)
            {
                if (gen != _previewGen) return;
                Ffmpeg.Log("Preview error: " + ex);
                _previewDirty = true;
                _playWhenReady = false;
                _playTimer.Stop();
                ShowPreviewLoading(false);
                ShowPreviewError("预览生成失败：\n" + ShortError(ex.Message));
                SetStatus("● 预览失败，可以导出试试", true);
            }
            finally
            {
                if (gen == _previewGen)
                {
                    _renderingPreview = false;
                    if (_previewDirty && _autoPreview && !_closingConfirmed)
                        SchedulePreview(false);
                }
            }
        }

        private void OnPreviewProgress(int gen, int pct, string stage)
        {
            if (gen != _previewGen || IsDisposed) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (gen != _previewGen || _loadingPanel == null) return;
                    _loadingProgress.Value = pct;
                    _loadingPercent.Text = pct + "%";
                    if (!string.IsNullOrWhiteSpace(stage)) _loadingStage.Text = stage;
                    if (pct >= 100)
                    {
                        _loadingTitle.Text = "马上就好…";
                    }
                }));
            }
            catch { }
        }

        private void ShowPreviewLoading(bool show, string stage = null)
        {
            if (_loadingPanel == null) return;
            _loadingPanel.Visible = show;
            if (show)
            {
                ShowWelcome(false);
                ShowPreviewError(null);
                if (_stageHost != null) _stageHost.Visible = false;
                _loadingPanel.BringToFront();
                _loadingTitle.Text = "正在生成预览…";
                _loadingStage.Text = stage ?? "准备开始";
                _loadingProgress.Value = 0;
                _loadingPercent.Text = "0%";
            }
            else
            {
                bool blocked = (_errorPanel != null && _errorPanel.Visible)
                            || (_welcome != null && _welcome.Visible);
                if (!blocked && _project.Clips.Count > 0 && _stageHost != null)
                    _stageHost.Visible = true;
            }
        }

        private void ShowPreviewError(string message)
        {
            if (_errorPanel == null) return;
            if (string.IsNullOrWhiteSpace(message))
            {
                _errorPanel.Visible = false;
                bool blocked = (_loadingPanel != null && _loadingPanel.Visible)
                            || (_welcome != null && _welcome.Visible);
                if (!blocked && _project.Clips.Count > 0 && _stageHost != null)
                    _stageHost.Visible = true;
                return;
            }
            _errorPanel.Visible = true;
            if (_loadingPanel != null) _loadingPanel.Visible = false;
            if (_welcome != null) _welcome.Visible = false;
            if (_stageHost != null) _stageHost.Visible = false;
            _errorPanel.BringToFront();
            _errorLabel.Text = message;
        }

        private void SetPreviewBadge(bool show, string text = null)
        {
            if (_previewBadge == null) return;
            _previewBadge.Visible = show;
            if (!string.IsNullOrWhiteSpace(text)) _previewBadge.Text = text;
            if (show) _previewBadge.BringToFront();
        }

        private void TogglePlay()
        {
            if (_project.Clips.Count == 0)
            {
                ShowToast("先往时间线加一段视频吧");
                return;
            }
            Ffmpeg.Log($"TogglePlay: dirty={_previewDirty} has={_preview.HasMedia} rendering={_renderingPreview} playing={_preview.IsPlaying} pos={_preview.Position:0.###} dur={_preview.Duration:0.###}");
            if (_previewDirty || !_preview.HasMedia || _renderingPreview)
            {
                _playWhenReady = true;
                if (!_renderingPreview)
                    _ = RefreshPreviewAsync(true);
                else
                    ShowToast("预览马上就好，准备好会自动播放");
                return;
            }
            if (_preview.IsPlaying)
            {
                _preview.Pause();
                _playTimer.Stop();
            }
            else
            {
                if (_preview.Duration > 0 && _preview.Position >= _preview.Duration - 0.15)
                    _preview.Seek(0);
                _preview.Play();
                _playTimer.Start();
            }
            UpdatePlayButton();
        }

        private void UpdatePlayback()
        {
            if (!_preview.HasMedia || !_preview.IsPlaying)
            {
                _playTimer.Stop();
                UpdatePlayButton();
                return;
            }
            double t = _preview.Position;
            _syncingPlayback = true;
            try
            {
                _timeline.SetPlayhead(t, false);
                UpdateTimeLabels();
            }
            finally
            {
                _syncingPlayback = false;
            }
            if (_preview.Duration > 0 && t >= _preview.Duration - 0.08)
            {
                _preview.Pause();
                _playTimer.Stop();
                SeekTo(_project.Duration);
                UpdatePlayButton();
            }
        }

        private void UpdatePlayButton()
        {
            if (_playBtn == null) return;
            _playBtn.Text = _preview != null && _preview.IsPlaying ? "⏸" : "▶";
        }

        private void OnPreviewMediaOpened(object sender, EventArgs e)
        {
            _preview.Volume = _volumeSlider.Value / 100.0;
            if (!_preview.IsPlaying && _preview.Position < 0.02)
                _preview.Seek(0.05);
            UpdatePlayButton();
            UpdateTimeLabels();
            SetStatus("● 预览就绪", false);
            if (_playWhenReady)
            {
                _playWhenReady = false;
                _preview.Play();
                _playTimer.Start();
                UpdatePlayButton();
            }
        }

        private void OnPreviewMediaFailed(object sender, EventArgs e)
        {
            _playWhenReady = false;
            _playTimer.Stop();
            UpdatePlayButton();
            ShowToast("预览播放器打不开这个文件，可以直接导出 MP4");
            Ffmpeg.Log("Preview MediaElement failed for " + _preview.CurrentFile);
        }

        private static string ShortError(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "未知错误";
            text = text.Replace("\r", "").Trim();
            return text.Length <= 600 ? text : text.Substring(text.Length - 600);
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                    File.Delete(path);
            }
            catch { }
        }
    }
}
