using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GenerateVideoFormTif
{
    public class VideoGeneratorResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public int FrameCount { get; set; }
        public TimeSpan Elapsed { get; set; }
        public bool WasCancelled { get; set; }
    }

    public class FfmpegVideoGenerator
    {
        private readonly VideoGeneratorOptions _options;

        // 进度回调：当前帧序号，总帧数
        public event Action<int, int> ProgressChanged;

        // 日志回调：FFmpeg 输出的原始行
        public event Action<string> LogReceived;

        public FfmpegVideoGenerator(VideoGeneratorOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        /// <summary>
        /// 在后台线程生成视频，支持取消
        /// </summary>
        public Task<VideoGeneratorResult> GenerateAsync(CancellationToken cancellationToken = default)
        {
            return Task.Run(() => GenerateInternal(cancellationToken), cancellationToken);
        }

        private VideoGeneratorResult GenerateInternal(CancellationToken cancellationToken)
        {
            var sw = Stopwatch.StartNew();

            string validationError = _options.Validate();
            if (validationError != null)
                return Fail(validationError);

            // 收集并排序 TIFF 文件
            var searchOption = _options.SearchRecursive
                ? SearchOption.AllDirectories
                : SearchOption.TopDirectoryOnly;

            string[] tifFiles;
            try
            {
                tifFiles = Directory.GetFiles(_options.InputDirectory, _options.SearchPattern, searchOption);
            }
            catch (Exception ex)
            {
                return Fail($"枚举文件失败: {ex.Message}");
            }

            if (tifFiles.Length == 0)
                return Fail($"目录中未找到匹配 '{_options.SearchPattern}' 的文件: {_options.InputDirectory}");

            // 按文件名自然排序，保证帧顺序正确
            Array.Sort(tifFiles, StringComparer.OrdinalIgnoreCase);
            int totalFrames = tifFiles.Length;

            // 写入帧列表文件（FFmpeg concat demuxer）
            string listFile = Path.Combine(Path.GetTempPath(), $"ffmpeg_tif_list_{Guid.NewGuid():N}.txt");
            try
            {
                WriteConcatList(listFile, tifFiles);
            }
            catch (Exception ex)
            {
                return Fail($"写入帧列表文件失败: {ex.Message}");
            }

            try
            {
                // 确保输出目录存在
                string outputDir = Path.GetDirectoryName(_options.OutputFilePath);
                if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
                    Directory.CreateDirectory(outputDir);

                string arguments = BuildArguments(listFile);
                LogReceived?.Invoke($"FFmpeg 参数: {arguments}");

                using (var process = new Process())
                {
                    process.StartInfo = new ProcessStartInfo
                    {
                        FileName = _options.FfmpegPath,
                        Arguments = arguments,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardError = true,   // FFmpeg 进度输出到 stderr
                        RedirectStandardOutput = true,
                        StandardErrorEncoding = Encoding.UTF8,
                        StandardOutputEncoding = Encoding.UTF8,
                    };

                    process.EnableRaisingEvents = true;

                    // 异步读取 FFmpeg 日志
                    process.ErrorDataReceived += (s, e) =>
                    {
                        if (e.Data != null)
                            LogReceived?.Invoke(e.Data);
                    };

                    try
                    {
                        process.Start();
                    }
                    catch (Exception ex)
                    {
                        return Fail($"启动 FFmpeg 失败，请确认路径正确: {ex.Message}");
                    }

                    process.BeginErrorReadLine();

                    // 轮询：监控取消信号，同时模拟帧进度（FFmpeg 不逐帧回调，用时间估算）
                    int reportedFrame = 0;
                    while (!process.HasExited)
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            TryKillProcess(process);
                            sw.Stop();
                            return new VideoGeneratorResult
                            {
                                Success = false,
                                WasCancelled = true,
                                FrameCount = reportedFrame,
                                Elapsed = sw.Elapsed,
                                ErrorMessage = "操作已取消"
                            };
                        }

                        Thread.Sleep(200);

                        // 根据耗时线性估算进度（仅供 UI 展示，非精确值）
                        if (totalFrames > 0)
                        {
                            double estimatedDurationMs = totalFrames / (double)_options.FrameRate * 1000.0;
                            int estimated = (int)Math.Min(
                                totalFrames * (sw.ElapsedMilliseconds / estimatedDurationMs),
                                totalFrames - 1);

                            if (estimated > reportedFrame)
                            {
                                reportedFrame = estimated;
                                ProgressChanged?.Invoke(reportedFrame, totalFrames);
                            }
                        }
                    }

                    // 等待异步读取完成
                    process.WaitForExit();

                    if (process.ExitCode != 0)
                    {
                        // 若输出文件已部分生成，清理掉
                        TryDeleteFile(_options.OutputFilePath);
                        return Fail($"FFmpeg 退出码 {process.ExitCode}，生成失败，请查看日志");
                    }
                }

                ProgressChanged?.Invoke(totalFrames, totalFrames);
                sw.Stop();

                return new VideoGeneratorResult
                {
                    Success = true,
                    FrameCount = totalFrames,
                    Elapsed = sw.Elapsed
                };
            }
            finally
            {
                TryDeleteFile(listFile);
            }
        }

        // 使用 concat demuxer 方式，逐行写 file 'path' + duration
        private void WriteConcatList(string listFile, string[] files)
        {
            double frameDuration = 1.0 / _options.FrameRate;

            using (var writer = new StreamWriter(listFile, false, new System.Text.UTF8Encoding(false)))
            {
                foreach (string file in files)
                {
                    // FFmpeg concat list 要求路径中的单引号转义
                    string escaped = file.Replace("'", "'\\''");
                    writer.WriteLine($"file '{escaped}'");
                    writer.WriteLine($"duration {frameDuration:F6}");
                }

                // 最后一帧重复一次，避免 FFmpeg 丢最后一帧
                if (files.Length > 0)
                {
                    string last = files[files.Length - 1].Replace("'", "'\\''");
                    writer.WriteLine($"file '{last}'");
                }
            }
        }

        private string BuildArguments(string listFile)
        {
            var sb = new StringBuilder();

            // -y 覆盖已有输出文件，不询问
            sb.Append("-y ");

            // 输入：concat demuxer 读取帧列表
            sb.Append($"-f concat -safe 0 -i \"{listFile}\" ");

            // 编码参数
            sb.Append($"-vcodec {_options.VideoCodec} ");
            sb.Append($"-crf {_options.Crf} ");
            sb.Append($"-pix_fmt {_options.PixelFormat} ");

            // 帧率
            sb.Append($"-r {_options.FrameRate} ");

            // 输出文件
            sb.Append($"\"{_options.OutputFilePath}\"");

            return sb.ToString();
        }

        private static VideoGeneratorResult Fail(string message)
        {
            return new VideoGeneratorResult { Success = false, ErrorMessage = message };
        }

        private static void TryKillProcess(Process process)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill();
            }
            catch { }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch { }
        }
    }
}
