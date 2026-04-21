using System;

namespace GenerateVideoFormTif
{
    /// <summary>
    /// 视频生成配置
    /// </summary>
    public class VideoGeneratorOptions
    {
        /// <summary>
        /// 输入 TIFF 文件所在目录
        /// </summary>
        public string InputDirectory { get; set; }

        /// <summary>
        /// 输出视频文件路径（含扩展名，如 output.mp4）
        /// </summary>
        public string OutputFilePath { get; set; }

        /// <summary>
        /// FFmpeg 可执行文件路径，默认假设已在 PATH 中
        /// </summary>
        public string FfmpegPath { get; set; } = "ffmpeg";

        /// <summary>
        /// 帧率（每秒帧数），默认 25
        /// </summary>
        public int FrameRate { get; set; } = 25;

        /// <summary>
        /// 视频编码器，默认 libx264（兼容性最佳）
        /// </summary>
        public string VideoCodec { get; set; } = "libx264";

        /// <summary>
        /// 像素格式，默认 yuv420p（兼容大多数播放器）
        /// </summary>
        public string PixelFormat { get; set; } = "yuv420p";

        /// <summary>
        /// CRF 质量参数（0=无损，51=最差），默认 23，值越小质量越高
        /// </summary>
        public int Crf { get; set; } = 23;

        /// <summary>
        /// TIFF 文件名搜索模式，默认 *.tif，也支持 *.tiff
        /// </summary>
        public string SearchPattern { get; set; } = "*.tif";

        /// <summary>
        /// 是否递归子目录，默认 false
        /// </summary>
        public bool SearchRecursive { get; set; } = false;

        /// <summary>
        /// 验证配置合法性，返回错误信息，无错误返回 null
        /// </summary>
        public string Validate()
        {
            if (string.IsNullOrWhiteSpace(InputDirectory))
                return "InputDirectory 不能为空";

            if (!System.IO.Directory.Exists(InputDirectory))
                return $"InputDirectory 不存在: {InputDirectory}";

            if (string.IsNullOrWhiteSpace(OutputFilePath))
                return "OutputFilePath 不能为空";

            if (FrameRate <= 0)
                return "FrameRate 必须大于 0";

            if (Crf < 0 || Crf > 51)
                return "Crf 必须在 0~51 之间";

            return null;
        }
    }
}
