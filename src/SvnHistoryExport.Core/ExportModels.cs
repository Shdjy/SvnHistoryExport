using System;
using System.Collections.Generic;

namespace SvnHistoryExport.Core
{
    /// <summary>导出范围。</summary>
    public enum ExportScope
    {
        /// <summary>导出全部历史版本。</summary>
        AllRevisions,

        /// <summary>仅导出该路径最后一次变更对应的版本。</summary>
        LatestOnly,

        /// <summary>只导出指定版本区间内影响该路径的版本。</summary>
        RevisionRange,
    }

    /// <summary>一次全版本导出的参数。</summary>
    public sealed class ExportOptions
    {
        /// <summary>仓库或项目路径的 URL。</summary>
        public string Url { get; set; }

        /// <summary>导出根目录，其下按真实版本号生成 r3263、r3264 … 目录。</summary>
        public string Destination { get; set; }

        /// <summary>可选用户名。</summary>
        public string Username { get; set; }

        /// <summary>可选密码。</summary>
        public string Password { get; set; }

        /// <summary>忽略 HTTPS 证书错误。</summary>
        public bool Insecure { get; set; }

        /// <summary>导出范围，默认全部版本。</summary>
        public ExportScope Scope { get; set; }

        /// <summary>版本区间起始版本（含），仅 <see cref="ExportScope.RevisionRange"/> 时使用。</summary>
        public long? RangeStart { get; set; }

        /// <summary>版本区间结束版本（含），仅 <see cref="ExportScope.RevisionRange"/> 时使用。</summary>
        public long? RangeEnd { get; set; }
    }

    /// <summary>版本中发生变更的一个路径。</summary>
    public sealed class RevisionPath
    {
        public RevisionPath(string action, string path)
        {
            Action = action;
            Path = path;
        }

        /// <summary>变更类型：A 新增、M 修改、D 删除、R 替换。</summary>
        public string Action { get; }

        /// <summary>仓库根目录下的路径。</summary>
        public string Path { get; }
    }

    /// <summary>svn log 中的一条版本记录。</summary>
    public sealed class RevisionEntry
    {
        public RevisionEntry(long revision, string author, string date, string message)
            : this(revision, author, date, message, null)
        {
        }

        public RevisionEntry(
            long revision,
            string author,
            string date,
            string message,
            IList<RevisionPath> changedPaths)
        {
            Revision = revision;
            Author = author ?? string.Empty;
            Date = date ?? string.Empty;
            Message = message ?? string.Empty;
            ChangedPaths = changedPaths ?? new List<RevisionPath>();
        }

        public long Revision { get; }

        public string Author { get; }

        public string Date { get; }

        public string Message { get; }

        /// <summary>该版本中发生变更的路径列表（来自 svn log -v）。</summary>
        public IList<RevisionPath> ChangedPaths { get; }
    }

    /// <summary>导出完成后的统计信息。</summary>
    public sealed class ExportResult
    {
        public ExportResult(int total, string destination, TimeSpan elapsed)
        {
            Total = total;
            Destination = destination;
            Elapsed = elapsed;
        }

        public int Total { get; }

        public string Destination { get; }

        public TimeSpan Elapsed { get; }
    }

    /// <summary>导出过程中上报的事件类型。</summary>
    public enum ExportEventKind
    {
        Log,
        Status,
        Progress,
    }

    /// <summary>导出过程中上报的事件。</summary>
    public struct ExportEvent
    {
        public ExportEvent(ExportEventKind kind, string message = "", int done = 0, int total = 0)
        {
            Kind = kind;
            Message = message ?? string.Empty;
            Done = done;
            Total = total;
        }

        public ExportEventKind Kind { get; }

        public string Message { get; }

        public int Done { get; }

        public int Total { get; }
    }

    /// <summary>svn 命令执行失败。</summary>
    public sealed class SvnException : Exception
    {
        public SvnException(string message) : base(message)
        {
        }
    }
}
