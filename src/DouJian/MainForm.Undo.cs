using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DouJian
{
    public partial class MainForm
    {
        private void Undo()
        {
            FlushEditGroup();
            if (_undo.Count == 0)
            {
                ShowToast("没有可以撤销的操作了");
                return;
            }
            string current = ProjectJson.Serialize(_project);
            string state = _undo.Pop();
            _redo.Push(current);
            ApplySnapshot(state);
            ShowToast("已撤销");
        }

        private void Redo()
        {
            FlushEditGroup();
            if (_redo.Count == 0)
            {
                ShowToast("没有可以重做的操作了");
                return;
            }
            string current = ProjectJson.Serialize(_project);
            string state = _redo.Pop();
            _undo.Push(current);
            ApplySnapshot(state);
            ShowToast("已重做");
        }

        private void ApplySnapshot(string json)
        {
            Project restored;
            try
            {
                restored = ProjectJson.Deserialize(json);
            }
            catch (Exception ex)
            {
                ShowToast("撤销失败：" + ex.Message);
                return;
            }

            // 复用已经加载好的缩略图与波形，避免重新解码
            foreach (var m in restored.Media)
            {
                var old = _project.Media.FirstOrDefault(x => string.Equals(x.Path, m.Path, StringComparison.OrdinalIgnoreCase));
                if (old == null) continue;
                m.ThumbImage = old.ThumbImage;
                m.WaveImage = old.WaveImage;
            }

            double keepPlayhead = _timeline.Playhead;
            try { _preview.Pause(); } catch { }
            _playTimer.Stop();
            _playWhenReady = false;
            _project = restored;
            _project.Layout();
            _timeline.SetProject(_project);
            _timeline.SetPlayhead(Math.Min(keepPlayhead, _project.Duration), false);
            _previewDirty = true;
            RefreshLibrary();
            BuildProperties();
            UpdateTitle();
            UpdateStats();
            UpdateTimeLabels();
            UpdateUndoButtons();
            LayoutStage();
            ShowWelcome(_project.Clips.Count == 0);
            _dirty = true;
            UpdateTitle();
            _lastSnapshot = json;
            _inEditGroup = false;
            SchedulePreview();
        }
    }
}
