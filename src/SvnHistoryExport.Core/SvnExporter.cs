using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace SvnHistoryExport.Core
{
    /// <summary>导出某个 URL 路径下的全部版本。</summary>
    public sealed class SvnExporter
    {
        private static readonly Regex WhitespaceRegex = new Regex(@"\s+", RegexOptions.Compiled);

        private readonly string _svnExe;
        private readonly string _svnVersion;

        public SvnExporter(string svnExe, string svnVersion = null)
        {
            if (svnExe == null)
            {
                throw new ArgumentNullException("svnExe");
            }

            _svnExe = svnExe;
            _svnVersion = svnVersion ?? string.Empty;
        }

        /// <summary>
        /// 依次导出全部版本，按真实版本号生成 r3263、r3264 … 目录。进度通过 report 回调上报。
        /// </summary>
        public async Task<ExportResult> ExportAllAsync(
            ExportOptions options,
            Action<ExportEvent> report,
            CancellationToken cancellationToken)
        {
            if (options == null)
            {
                throw new ArgumentNullException("options");
            }

            if (report == null)
            {
                throw new ArgumentNullException("report");
            }

            var stopwatch = Stopwatch.StartNew();
            var destination = Path.GetFullPath(options.Destination);
            Directory.CreateDirectory(destination);

            var authentication = BuildAuthenticationArguments(options);

            report(new ExportEvent(ExportEventKind.Log, "导出目录: " + destination));
            report(new ExportEvent(ExportEventKind.Log, DescribeScope(options)));

            var revisions = await ListRevisionsAsync(options, authentication, report, cancellationToken)
                .ConfigureAwait(false);

            if (revisions.Count == 0)
            {
                throw new SvnException("没有读取到任何版本，请确认 URL 是否正确。");
            }

            if (options.Scope == ExportScope.LatestOnly)
            {
                report(new ExportEvent(
                    ExportEventKind.Log,
                    string.Format("最新版本为 r{0}（HEAD）。", revisions[0].Revision)));
            }
            else if (options.Scope == ExportScope.RevisionRange)
            {
                report(new ExportEvent(
                    ExportEventKind.Log,
                    string.Format(
                        "版本区间 r{0} ~ r{1}：共 {2} 个版本（r{3} ~ r{4}）。",
                        options.RangeStart,
                        options.RangeEnd,
                        revisions.Count,
                        revisions[0].Revision,
                        revisions[revisions.Count - 1].Revision)));
            }
            else
            {
                report(new ExportEvent(
                    ExportEventKind.Log,
                    string.Format(
                        "共 {0} 个版本（r{1} ~ r{2}）。",
                        revisions.Count,
                        revisions[0].Revision,
                        revisions[revisions.Count - 1].Revision)));
            }

            for (var index = 0; index < revisions.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var entry = revisions[index];
                var position = index + 1;
                var folderName = "r" + entry.Revision.ToString(CultureInfo.InvariantCulture);
                var target = Path.Combine(destination, folderName);

                report(new ExportEvent(ExportEventKind.Progress, string.Empty, index, revisions.Count));
                report(new ExportEvent(
                    ExportEventKind.Status,
                    options.Scope == ExportScope.LatestOnly
                        ? string.Format("正在导出 {0}（最新版本，{1}/{2}）…", folderName, position, revisions.Count)
                        : options.Scope == ExportScope.RevisionRange
                            ? string.Format("正在导出 {0}（版本区间 {1}/{2}）…", folderName, position, revisions.Count)
                            : string.Format("正在导出 {0}（{1}/{2}）…", folderName, position, revisions.Count)));
                report(new ExportEvent(
                    ExportEventKind.Log,
                    string.Format("[{0}/{1}] {2} -> {3}", position, revisions.Count, Describe(entry), folderName)));

                await ExportRevisionAsync(options.Url, entry.Revision, target, authentication, cancellationToken)
                    .ConfigureAwait(false);
                WriteChangeNote(target, entry);
                report(new ExportEvent(
                    ExportEventKind.Log,
                    string.Format("已生成 {0}\\changenote.txt", folderName)));
            }

            report(new ExportEvent(ExportEventKind.Progress, string.Empty, revisions.Count, revisions.Count));
            report(new ExportEvent(ExportEventKind.Status, "导出完成"));
            return new ExportResult(revisions.Count, destination, stopwatch.Elapsed);
        }

        private async Task<List<RevisionEntry>> ListRevisionsAsync(
            ExportOptions options,
            IList<string> authentication,
            Action<ExportEvent> report,
            CancellationToken cancellationToken)
        {
            if (options.Scope == ExportScope.LatestOnly)
            {
                report(new ExportEvent(ExportEventKind.Status, "正在读取最新版本 …"));
                report(new ExportEvent(ExportEventKind.Log, "读取最新版本: " + options.Url));
                return new List<RevisionEntry>
                {
                    await GetHeadRevisionAsync(options.Url, authentication, cancellationToken).ConfigureAwait(false),
                };
            }

            if (options.Scope == ExportScope.RevisionRange)
            {
                return await ListRangeRevisionsAsync(options, authentication, report, cancellationToken)
                    .ConfigureAwait(false);
            }

            report(new ExportEvent(ExportEventKind.Status, "正在读取版本列表 …"));
            report(new ExportEvent(ExportEventKind.Log, "读取版本列表: " + options.Url));

            var arguments = new List<string> { "log", "--xml", "-v" };
            arguments.AddRange(authentication);
            arguments.Add(options.Url);

            var result = await SvnRunner.RunAsync(_svnExe, arguments, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (result.ExitCode != 0)
            {
                throw new SvnException(string.Format(
                    "读取版本列表失败（svn log 返回 {0}）：{1}{2}",
                    result.ExitCode,
                    Environment.NewLine,
                    DescribeError(result)));
            }

            var revisions = ParseLog(result.StdOut);
            revisions.Sort((left, right) => left.Revision.CompareTo(right.Revision));
            return revisions;
        }

        private async Task<List<RevisionEntry>> ListRangeRevisionsAsync(
            ExportOptions options,
            IList<string> authentication,
            Action<ExportEvent> report,
            CancellationToken cancellationToken)
        {
            if (!options.RangeStart.HasValue || !options.RangeEnd.HasValue)
            {
                throw new SvnException("版本区间无效：请填写起始版本号和结束版本号。");
            }

            var start = options.RangeStart.Value;
            var end = options.RangeEnd.Value;
            if (start < 1 || end < 1)
            {
                throw new SvnException("版本区间无效：起始版本号和结束版本号都必须大于 0。");
            }

            if (start > end)
            {
                throw new SvnException(string.Format(
                    "版本区间无效：起始版本 r{0} 不能大于结束版本 r{1}。", start, end));
            }

            report(new ExportEvent(ExportEventKind.Status, "正在读取最新版本 …"));
            report(new ExportEvent(ExportEventKind.Log, "读取最新版本: " + options.Url));
            var head = await GetHeadRevisionAsync(options.Url, authentication, cancellationToken)
                .ConfigureAwait(false);

            if (start > head.Revision)
            {
                throw new SvnException(string.Format(
                    "起始版本 r{0} 超出仓库版本范围（r1 ~ r{1}）。", start, head.Revision));
            }

            if (end > head.Revision)
            {
                throw new SvnException(string.Format(
                    "结束版本 r{0} 超出仓库版本范围（r1 ~ r{1}）。", end, head.Revision));
            }

            report(new ExportEvent(
                ExportEventKind.Status,
                string.Format("正在读取版本区间 r{0} ~ r{1} …", start, end)));
            report(new ExportEvent(
                ExportEventKind.Log,
                string.Format("读取版本区间 r{0} ~ r{1}: {2}", start, end, options.Url)));

            var arguments = new List<string>
            {
                "log",
                "--xml",
                "-v",
                "-r",
                string.Format(CultureInfo.InvariantCulture, "{0}:{1}", start, end),
            };
            arguments.AddRange(authentication);
            arguments.Add(options.Url);

            var result = await SvnRunner.RunAsync(_svnExe, arguments, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (result.ExitCode != 0)
            {
                throw new SvnException(string.Format(
                    "读取版本区间失败（svn log 返回 {0}）：{1}{2}",
                    result.ExitCode,
                    Environment.NewLine,
                    DescribeError(result)));
            }

            var revisions = ParseLog(result.StdOut);
            revisions.Sort((left, right) => left.Revision.CompareTo(right.Revision));
            if (revisions.Count == 0)
            {
                throw new SvnException(string.Format(
                    "版本区间 r{0} ~ r{1} 内没有影响此路径的版本。", start, end));
            }

            return revisions;
        }

        private async Task<RevisionEntry> GetHeadRevisionAsync(
            string url,
            IList<string> authentication,
            CancellationToken cancellationToken)
        {
            var arguments = new List<string> { "info", "--xml" };
            arguments.AddRange(authentication);
            arguments.Add(url);

            var result = await SvnRunner.RunAsync(_svnExe, arguments, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (result.ExitCode != 0)
            {
                throw new SvnException(string.Format(
                    "读取最新版本失败（svn info 返回 {0}）：{1}{2}",
                    result.ExitCode,
                    Environment.NewLine,
                    DescribeError(result)));
            }

            var snapshot = ParseInfo(result.StdOut);

            // HEAD 可能未修改当前 URL，用仓库根路径读取该版本的提交说明和变更文件。
            var logArguments = new List<string>
            {
                "log",
                "--xml",
                "-v",
                "-r",
                string.Format(CultureInfo.InvariantCulture, "{0}:{0}", snapshot.Revision),
            };
            logArguments.AddRange(authentication);
            logArguments.Add(string.IsNullOrEmpty(snapshot.RootUrl) ? url : snapshot.RootUrl);

            var logResult = await SvnRunner.RunAsync(_svnExe, logArguments, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (logResult.ExitCode == 0)
            {
                foreach (var candidate in ParseLog(logResult.StdOut))
                {
                    if (candidate.Revision == snapshot.Revision)
                    {
                        return candidate;
                    }
                }
            }

            return new RevisionEntry(snapshot.Revision, snapshot.Author, snapshot.Date, string.Empty);
        }

        private static InfoSnapshot ParseInfo(string xml)
        {
            var trimmed = xml.TrimStart();
            XDocument document;
            try
            {
                document = XDocument.Parse(trimmed);
            }
            catch (Exception exception) when (exception is XmlException || exception is ArgumentException)
            {
                throw new SvnException("解析 svn info 输出失败：" + exception.Message);
            }

            var root = document.Root;
            var entry = root == null ? null : root.Element("entry");
            var revisionAttribute = entry == null ? null : entry.Attribute("revision");
            long revision;
            if (revisionAttribute == null
                || !long.TryParse(
                    revisionAttribute.Value,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out revision))
            {
                throw new SvnException("无法从 svn info 输出中读取版本号。");
            }

            var commit = entry.Element("commit");
            var author = commit == null ? string.Empty : ValueOf(commit, "author");
            var date = commit == null ? string.Empty : ValueOf(commit, "date");
            var repository = entry.Element("repository");
            var rootUrl = repository == null ? string.Empty : ValueOf(repository, "root");
            return new InfoSnapshot(revision, author, date, rootUrl);
        }

        private sealed class InfoSnapshot
        {
            public InfoSnapshot(long revision, string author, string date, string rootUrl)
            {
                Revision = revision;
                Author = author;
                Date = date;
                RootUrl = rootUrl;
            }

            public long Revision { get; }

            public string Author { get; }

            public string Date { get; }

            public string RootUrl { get; }
        }

        private async Task ExportRevisionAsync(
            string url,
            long revision,
            string target,
            IList<string> authentication,
            CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(target);

            var arguments = new List<string>
            {
                "export",
                "--quiet",
                "--force",
                "-r",
                revision.ToString(CultureInfo.InvariantCulture),
            };
            arguments.AddRange(authentication);
            arguments.Add(url);
            arguments.Add(target);

            var result = await SvnRunner.RunAsync(_svnExe, arguments, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (result.ExitCode != 0)
            {
                throw new SvnException(string.Format(
                    "导出 r{0} 失败（svn export 返回 {1}）：{2}{3}",
                    revision,
                    result.ExitCode,
                    Environment.NewLine,
                    DescribeError(result)));
            }
        }

        private static void WriteChangeNote(string target, RevisionEntry entry)
        {
            var builder = new StringBuilder();
            builder.Append("版本: r").Append(entry.Revision.ToString(CultureInfo.InvariantCulture)).Append(Environment.NewLine);
            builder.Append("作者: ").Append(entry.Author.Length == 0 ? "（未知）" : entry.Author).Append(Environment.NewLine);
            builder.Append("时间: ").Append(entry.Date.Length == 0 ? "（未知）" : entry.Date).Append(Environment.NewLine);
            builder.Append(Environment.NewLine);

            builder.Append("提交说明:").Append(Environment.NewLine);
            var message = entry.Message.Trim();
            builder.Append(message.Length == 0 ? "（无提交说明）" : message).Append(Environment.NewLine);
            builder.Append(Environment.NewLine);

            builder.Append("变更文件（")
                .Append(entry.ChangedPaths.Count.ToString(CultureInfo.InvariantCulture))
                .Append("）:")
                .Append(Environment.NewLine);
            if (entry.ChangedPaths.Count == 0)
            {
                builder.Append("（svn 未返回变更文件列表）").Append(Environment.NewLine);
            }
            else
            {
                foreach (var changedPath in entry.ChangedPaths)
                {
                    builder.Append(changedPath.Action.Length == 0 ? "?" : changedPath.Action)
                        .Append("  ")
                        .Append(changedPath.Path)
                        .Append(Environment.NewLine);
                }
            }

            var notePath = Path.Combine(target, "changenote.txt");
            File.WriteAllText(notePath, builder.ToString(), new UTF8Encoding(false));
        }

        private List<string> BuildAuthenticationArguments(ExportOptions options)
        {
            var arguments = new List<string> { "--non-interactive" };

            if (!string.IsNullOrWhiteSpace(options.Username))
            {
                arguments.Add("--username");
                arguments.Add(options.Username);

                if (!string.IsNullOrEmpty(options.Password))
                {
                    arguments.Add("--password");
                    arguments.Add(options.Password);
                }
            }

            if (options.Insecure)
            {
                arguments.Add("--trust-server-cert");
                if (VersionAtLeast(1, 9))
                {
                    arguments.Add("--trust-server-cert-failures=unknown-ca,cn-mismatch,expired,not-yet-valid,other");
                }
            }

            return arguments;
        }

        private bool VersionAtLeast(int major, int minor)
        {
            if (string.IsNullOrWhiteSpace(_svnVersion))
            {
                return false;
            }

            var parts = _svnVersion.Split('.');
            int actualMajor;
            int actualMinor;
            return parts.Length >= 2
                && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out actualMajor)
                && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out actualMinor)
                && (actualMajor > major || (actualMajor == major && actualMinor >= minor));
        }

        private static List<RevisionEntry> ParseLog(string xml)
        {
            var trimmed = xml.TrimStart();
            XDocument document;
            try
            {
                document = XDocument.Parse(trimmed);
            }
            catch (Exception exception) when (exception is XmlException || exception is ArgumentException)
            {
                throw new SvnException("解析 svn log 输出失败：" + exception.Message);
            }

            var entries = new List<RevisionEntry>();
            var root = document.Root;
            if (root == null)
            {
                return entries;
            }

            foreach (var node in root.Elements("logentry"))
            {
                var revisionAttribute = node.Attribute("revision");
                long revision;
                if (revisionAttribute == null
                    || !long.TryParse(
                        revisionAttribute.Value,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out revision))
                {
                    continue;
                }

                var changedPaths = new List<RevisionPath>();
                var pathsElement = node.Element("paths");
                if (pathsElement != null)
                {
                    foreach (var pathNode in pathsElement.Elements("path"))
                    {
                        var pathValue = pathNode.Value.Trim();
                        if (pathValue.Length == 0)
                        {
                            continue;
                        }

                        var actionAttribute = pathNode.Attribute("action");
                        changedPaths.Add(new RevisionPath(
                            actionAttribute == null ? string.Empty : actionAttribute.Value,
                            pathValue));
                    }
                }

                entries.Add(new RevisionEntry(
                    revision,
                    ValueOf(node, "author"),
                    ValueOf(node, "date"),
                    ValueOf(node, "msg"),
                    changedPaths));
            }

            return entries;
        }

        private static string ValueOf(XElement parent, string name)
        {
            var element = parent.Element(name);
            return element == null ? string.Empty : element.Value.Trim();
        }

        private static string DescribeScope(ExportOptions options)
        {
            switch (options.Scope)
            {
                case ExportScope.LatestOnly:
                    return "导出范围: 仅最新版本（HEAD）";

                case ExportScope.RevisionRange:
                    return string.Format(
                        "导出范围: 版本区间 r{0} ~ r{1}（含首尾）",
                        options.RangeStart.HasValue
                            ? options.RangeStart.Value.ToString(CultureInfo.InvariantCulture)
                            : "?",
                        options.RangeEnd.HasValue
                            ? options.RangeEnd.Value.ToString(CultureInfo.InvariantCulture)
                            : "?");

                default:
                    return "导出范围: 全部版本";
            }
        }

        private static string Describe(RevisionEntry entry)
        {
            var message = WhitespaceRegex.Replace(entry.Message, " ").Trim();
            if (message.Length > 60)
            {
                message = message.Substring(0, 60) + "…";
            }

            var parts = new List<string> { "r" + entry.Revision.ToString(CultureInfo.InvariantCulture) };
            if (!string.IsNullOrWhiteSpace(entry.Author))
            {
                parts.Add(entry.Author);
            }

            if (entry.Date.Length >= 10)
            {
                parts.Add(entry.Date.Substring(0, 10));
            }

            if (message.Length > 0)
            {
                parts.Add(message);
            }

            return string.Join("  ", parts.ToArray());
        }

        private static string DescribeError(ProcessResult result)
        {
            var message = result.StdErr.Trim();
            if (message.Length == 0)
            {
                message = result.StdOut.Trim();
            }

            return message.Length == 0 ? "（svn 未返回错误信息）" : message;
        }
    }
}
