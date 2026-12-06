using System;
using System.Drawing;
using System.Windows.Forms;

namespace DouJian
{
    public class HelpDialog : Form
    {
        public HelpDialog()
        {
            Text = "新手教程 · 聚合剪辑";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(760, 660);
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Font(9.5f);

            var header = new Panel { Dock = DockStyle.Top, Height = 82, BackColor = Theme.Bg };
            header.Paint += (s, e) =>
            {
                using var pen = new Pen(Theme.BorderSoft);
                e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
            };
            var title = new Label
            {
                Text = "3 分钟上手聚合剪辑",
                Font = Theme.Font(19f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(26, 16)
            };
            var sub = new Label
            {
                Text = "不用背按钮，按下面三步走就行。",
                Font = Theme.Font(9f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(28, 50)
            };
            header.Controls.Add(title);
            header.Controls.Add(sub);

            var host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(22, 12, 22, 8) };
            var box = new RichTextBox
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.None,
                ReadOnly = true,
                Font = Theme.Font(9.5f),
                ScrollBars = RichTextBoxScrollBars.Vertical,
                DetectUrls = false,
                WordWrap = true
            };
            box.SelectionFont = Theme.Font(9.5f);
            host.Controls.Add(box);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 66, BackColor = Theme.Bg };
            var ok = new UiButton
            {
                Kind = UiButtonKind.Primary,
                Text = "开始剪片",
                Size = new Size(130, 40),
                Location = new Point(566, 12)
            };
            ok.Click += (s, e) => Close();
            var tip = new Label
            {
                Text = "小提示：随时点右上角的“教程”都能再打开这一页。",
                Font = Theme.Font(8.5f),
                ForeColor = Theme.Muted2,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(26, 24)
            };
            bottom.Controls.Add(ok);
            bottom.Controls.Add(tip);

            Controls.Add(host);
            Controls.Add(bottom);
            Controls.Add(header);

            BuildContent(box);
            Shown += (s, e) =>
            {
                Mica.ApplyNative(this);
                box.SelectionStart = 0;
                box.ScrollToCaret();
            };
        }

        private void BuildContent(RichTextBox box)
        {
            void H(string text)
            {
                box.SelectionStart = box.TextLength;
                box.SelectionFont = Theme.Font(12.5f, FontStyle.Bold);
                box.SelectionColor = Theme.Accent;
                box.AppendText("\n" + text + "\n");
            }
            void P(string text, Color? color = null, bool bold = false)
            {
                box.SelectionStart = box.TextLength;
                box.SelectionFont = Theme.Font(9.5f, bold ? FontStyle.Bold : FontStyle.Regular);
                box.SelectionColor = color ?? Theme.Text;
                box.AppendText(text + "\n");
            }
            void Gap() => box.AppendText("\n");

            box.SelectionStart = 0;
            box.SelectionFont = Theme.Font(10f, FontStyle.Bold);
            box.SelectionColor = Theme.Text;
            box.AppendText("聚合剪辑 · 新手也能剪出视频\n");
            box.SelectionFont = Theme.Font(8.8f);
            box.SelectionColor = Theme.Muted;
            box.AppendText("这是一款为第一次剪视频的人准备的小工具。没有复杂参数，拖一拖、点一点就能导出。\n");

            H("① 先把素材放进来");
            P("点左上角的「导入视频/图片」或「导入音乐」，也可以直接把文件拖进窗口。");
            P("支持 MP4、MOV、MKV、JPG、PNG、MP3、WAV 等常见格式。");
            P("导入后，素材会出现在左边的素材库里。", Theme.Muted);

            H("② 把素材放到时间线");
            P("双击素材卡片，或者把它拖到下面的时间线。视频会按顺序排队。");
            P("· 拖动片段可以改变顺序；拖动片段左右边缘可以裁剪长短。");
            P("· 选中片段后，在右边可以调速度、音量、滤镜、淡入淡出。");
            P("· 点「＋ 文字」加标题；文字也能拖动开始时间和长度。");
            P("· 点「＋ 音乐」加背景音乐，音量默认 35%，不会盖住人声。");

            H("③ 预览和导出");
            P("每次修改后，画面会自动重新生成预览，稍等几秒即可。");
            P("点右上角「导出视频」，选 1080P 或 720P，等进度条走完就完成了。");
            P("导出文件默认保存在「视频\\聚合剪辑导出」文件夹。", Theme.Muted);

            H("时间线上的小按钮");
            P("✂ 分割：在红色播放头的位置，把片段切成两段（Ctrl+K）。");
            P("复制：复制选中的片段（Ctrl+D）。");
            P("删除：删除选中的片段（Delete）。");
            P("淡入淡出：给所有片段加上柔和的片头片尾。");
            P("鼠标滚轮左右移动时间线，Ctrl+滚轮缩放。");

            H("常用快捷键");
            P("空格：播放 / 暂停");
            P("Ctrl+Z / Ctrl+Y：撤销 / 重做");
            P("Ctrl+S：保存项目；Ctrl+O：打开项目；Ctrl+N：新建项目");
            P("Ctrl+E：导出；Ctrl+K：分割；Ctrl+D：复制");
            P("← / →：前后移动 1 秒；Shift+← / →：移动 5 秒");
            P("Home / End：回到开头 / 结尾");

            H("常见问题");
            P("问：为什么预览要等几秒？", Theme.Text, true);
            P("答：预览是把所有效果先合成一遍，视频越长等得越久。导出时会重新生成高清版。");
            P("问：导出的视频在哪里？", Theme.Text, true);
            P("答：默认在「视频\\聚合剪辑导出」。导出成功后也可以直接点「打开文件夹」。");
            P("问：为什么有些视频导入后没有声音？", Theme.Text, true);
            P("答：可能原视频本身没有音轨，或者被设成了静音。选中片段，在右边把「静音原声」关掉试试。");
            P("问：可以剪多长？", Theme.Text, true);
            P("答：建议单支视频控制在 10 分钟以内，太长会让预览和导出变慢。");

            Gap();
            box.SelectionFont = Theme.Font(8.5f);
            box.SelectionColor = Theme.Muted2;
            box.AppendText("聚合剪辑 v1.2 · 用 .NET 8 + ffmpeg 制作 · 所有处理都在你的电脑上完成，不会上传素材。\n");
        }
    }
}

