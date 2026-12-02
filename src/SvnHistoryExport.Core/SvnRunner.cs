using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SvnHistoryExport.Core
{
    internal sealed class ProcessResult
    {
        public ProcessResult(int exitCode, string stdOut, string stdErr)
        {
            ExitCode = exitCode;
            StdOut = stdOut;
            StdErr = stdErr;
        }

        public int ExitCode { get; }

        public string StdOut { get; }

        public string StdErr { get; }
    }

    /// <summary>执行 svn 命令行并解码输出。</summary>
    public static class SvnRunner
    {
        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

        /// <summary>读取 svn 版本号（--version --quiet）。</summary>
        public static async Task<string> GetVersionAsync(string svnExe)
        {
            try
            {
                var result = await RunAsync(svnExe, new[] { "--version", "--quiet" }, CancellationToken.None)
                    .ConfigureAwait(false);
                return result.ExitCode == 0 ? result.StdOut.Trim() : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        internal static async Task<ProcessResult> RunAsync(
            string svnExe,
            IList<string> arguments,
            CancellationToken cancellationToken)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = svnExe,
                Arguments = BuildArguments(arguments),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = false,
            };

            using (var process = new Process { StartInfo = startInfo })
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!process.Start())
                {
                    throw new SvnException("无法启动 svn 进程。");
                }

                using (cancellationToken.Register(() =>
                {
                    try
                    {
                        if (!process.HasExited)
                        {
                            process.Kill();
                        }
                    }
                    catch
                    {
                        // 进程可能已退出，忽略。
                    }
                }))
                {
                    var stdoutTask = ReadAllBytesAsync(process.StandardOutput.BaseStream);
                    var stderrTask = ReadAllBytesAsync(process.StandardError.BaseStream);

                    await WaitForExitAsync(process).ConfigureAwait(false);

                    var stdout = Decode(await stdoutTask.ConfigureAwait(false));
                    var stderr = Decode(await stderrTask.ConfigureAwait(false));

                    return new ProcessResult(process.ExitCode, stdout, stderr);
                }
            }
        }

        private static Task WaitForExitAsync(Process process)
        {
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler handler = null;
            handler = (sender, args) =>
            {
                process.Exited -= handler;
                completion.TrySetResult(true);
            };

            process.EnableRaisingEvents = true;
            process.Exited += handler;
            if (process.HasExited)
            {
                process.Exited -= handler;
                completion.TrySetResult(true);
            }

            return completion.Task;
        }

        private static async Task<byte[]> ReadAllBytesAsync(Stream stream)
        {
            using (var buffer = new MemoryStream())
            {
                await stream.CopyToAsync(buffer).ConfigureAwait(false);
                return buffer.ToArray();
            }
        }

        private static string BuildArguments(IList<string> arguments)
        {
            var builder = new StringBuilder();
            foreach (var argument in arguments)
            {
                if (builder.Length > 0)
                {
                    builder.Append(' ');
                }

                builder.Append(QuoteArgument(argument));
            }

            return builder.ToString();
        }

        /// <summary>按 Windows 命令行规则给单个参数加引号/转义。</summary>
        private static string QuoteArgument(string argument)
        {
            if (argument.Length > 0 && argument.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0)
            {
                return argument;
            }

            var builder = new StringBuilder();
            builder.Append('"');
            var backslashes = 0;
            foreach (var character in argument)
            {
                if (character == '\\')
                {
                    backslashes++;
                    continue;
                }

                if (character == '"')
                {
                    builder.Append('\\', backslashes + 1);
                    builder.Append('"');
                    backslashes = 0;
                    continue;
                }

                if (backslashes > 0)
                {
                    builder.Append('\\', backslashes);
                    backslashes = 0;
                }

                builder.Append(character);
            }

            if (backslashes > 0)
            {
                builder.Append('\\', backslashes * 2);
            }

            builder.Append('"');
            return builder.ToString();
        }

        private static string Decode(byte[] data)
        {
            if (data.Length == 0)
            {
                return string.Empty;
            }

            try
            {
                return TrimBom(StrictUtf8.GetString(data));
            }
            catch (DecoderFallbackException)
            {
                // 不是合法 UTF-8，尝试本地代码页。
            }

            foreach (var encoding in GetFallbackEncodings())
            {
                try
                {
                    return TrimBom(encoding.GetString(data));
                }
                catch (DecoderFallbackException)
                {
                    // 继续尝试下一种编码。
                }
            }

            return TrimBom(Encoding.UTF8.GetString(data));
        }

        private static Encoding[] GetFallbackEncodings()
        {
            var encodings = new List<Encoding> { Encoding.Default };
            try
            {
                encodings.Add(Encoding.GetEncoding(936));
            }
            catch (NotSupportedException)
            {
                // 当前环境不支持 GBK 时忽略。
            }

            return encodings.ToArray();
        }

        private static string TrimBom(string text)
        {
            return text.TrimStart('\uFEFF');
        }
    }
}
