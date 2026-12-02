using System;
using System.IO;

namespace SvnHistoryExport.Core
{
    /// <summary>在 PATH 与常见安装位置中查找 svn.exe。</summary>
    public static class SvnLocator
    {
        private static readonly string[] CommonRelativePaths =
        {
            @"TortoiseSVN\bin\svn.exe",
            @"SlikSvn\bin\svn.exe",
            @"CollabNet\Subversion Client\svn.exe",
        };

        public static string Find()
        {
            // 优先使用随程序分发的 svn（相对目录结构：svn\bin\svn.exe）。
            var bundled = TryCombine(AppDomain.CurrentDomain.BaseDirectory, @"svn\bin\svn.exe");
            if (bundled != null && File.Exists(bundled))
            {
                return bundled;
            }

            var pathVariable = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var directory in pathVariable.Split(Path.PathSeparator))
            {
                if (directory.Length == 0)
                {
                    continue;
                }

                var candidate = TryCombine(directory.Trim().Trim('"'), "svn.exe");
                if (candidate != null && File.Exists(candidate))
                {
                    return candidate;
                }
            }

            var programFiles = new[]
            {
                Environment.GetEnvironmentVariable("ProgramFiles"),
                Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
            };

            foreach (var baseDirectory in programFiles)
            {
                if (string.IsNullOrWhiteSpace(baseDirectory))
                {
                    continue;
                }

                foreach (var relativePath in CommonRelativePaths)
                {
                    var candidate = TryCombine(baseDirectory, relativePath);
                    if (candidate != null && File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            return null;
        }

        private static string TryCombine(string directory, string relativePath)
        {
            try
            {
                return Path.Combine(directory, relativePath);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }
}
