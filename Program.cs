using System;
using System.IO;
using System.Threading;

namespace GenerateVideoFormTif
{
    internal class Program
    {
        static void Main(string[] args)
        {
            var exePath= Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FFmpeg", "bin","x64", "ffmpeg.exe");
            var options = new VideoGeneratorOptions
            {
                InputDirectory  = @"F:\imgs",        // TIFF 文件目录
                OutputFilePath  = @"F:\output\video.mp4",
                FfmpegPath      = exePath,            // 已在 PATH 中；或写绝对路径
                FrameRate       = 25,
                VideoCodec      = "libx264",
                PixelFormat     = "yuv420p",
                Crf             = 5,
                SearchPattern   = "*.tif",
                SearchRecursive = false,
            };

            string error = options.Validate();
            if (error != null)
            {
                Console.Error.WriteLine($"[配置错误] {error}");
                Environment.Exit(1);
            }

            using (var cts = new CancellationTokenSource())
            {
                // Ctrl+C 触发取消
                Console.CancelKeyPress += (s, e) =>
                {
                    e.Cancel = true; // 阻止进程立即退出，让代码优雅退出
                    Console.WriteLine("\n[取消] 正在停止，请稍候...");
                    cts.Cancel();
                };

                var generator = new FfmpegVideoGenerator(options);

                generator.ProgressChanged += (current, total) =>
                {
                    double pct = total > 0 ? current * 100.0 / total : 0;
                    Console.Write($"\r[进度] {current}/{total} 帧  ({pct:F1}%)    ");
                };

                generator.LogReceived += line =>
                {
                    // 调试时可取消注释以查看 FFmpeg 原始输出
                    // Console.WriteLine($"[FFmpeg] {line}");
                };

                Console.WriteLine("[开始] 正在生成视频，按 Ctrl+C 可取消...");
                Console.WriteLine($"  输入目录: {options.InputDirectory}");
                Console.WriteLine($"  输出文件: {options.OutputFilePath}");
                Console.WriteLine($"  帧率: {options.FrameRate} fps  编码: {options.VideoCodec}  CRF: {options.Crf}");

                var task = generator.GenerateAsync(cts.Token);

                // 同步等待（控制台程序）；GUI 项目可直接 await
                var result = task.GetAwaiter().GetResult();

                Console.WriteLine(); // 换行（进度条占用同一行）

                if (result.WasCancelled)
                {
                    Console.WriteLine($"[已取消] 耗时 {result.Elapsed.TotalSeconds:F1}s");
                    Environment.Exit(2);
                }
                else if (!result.Success)
                {
                    Console.Error.WriteLine($"[失败] {result.ErrorMessage}");
                    Environment.Exit(1);
                }
                else
                {
                    Console.WriteLine($"[完成] 共 {result.FrameCount} 帧，耗时 {result.Elapsed.TotalSeconds:F1}s");
                    Console.WriteLine($"  输出文件: {options.OutputFilePath}");
                }
            }
        }
    }
}
