using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;

namespace DouJian
{
    /// <summary>用 Windows 自带语音把文字读出来，生成一段 wav 当作音频素材。</summary>
    internal static class TextToSpeech
    {
        public static async Task<string> SynthesizeAsync(string text, string outputPath)
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException("文字内容为空，先输入要朗读的文字。");

            var synth = new SpeechSynthesizer();
            try
            {
                var chinese = SpeechSynthesizer.AllVoices
                    .FirstOrDefault(v => v.Language.StartsWith("zh", StringComparison.OrdinalIgnoreCase));
                if (chinese != null) synth.Voice = chinese;

                using var stream = await synth.SynthesizeTextToStreamAsync(text);
                if (stream.Size == 0)
                    throw new InvalidOperationException("系统没有生成朗读声音，请检查 Windows 语音包。");

                var bytes = new byte[checked((int)stream.Size)];
                using (var reader = new DataReader(stream))
                {
                    await reader.LoadAsync((uint)bytes.Length);
                    reader.ReadBytes(bytes);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(outputPath) ?? ".");
                await File.WriteAllBytesAsync(outputPath, bytes);
                return outputPath;
            }
            finally
            {
                synth.Dispose();
            }
        }
    }
}
