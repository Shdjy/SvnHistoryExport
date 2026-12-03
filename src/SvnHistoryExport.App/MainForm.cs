using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using SvnHistoryExport.Core;

namespace SvnHistoryExport.App
{
    public sealed class MainForm : Form
    {
        private const string AppTitle = "SVN 全版本导出工具";

        private static readonly Color HintColor = Color.FromArgb(107, 114, 128);
        private static readonly Color StatusColor = Color.FromArgb(55, 65, 81);
        private static readonly Color SuccessColor = Color.FromArgb(21, 128, 61);
        private static readonly Color ErrorColor = Color.FromArgb(185, 28, 28);
        private static readonly Color WarningColor = Color.FromArgb(180, 83, 9);

        private readonly TextBox _urlBox = new TextBox();
        private readonly TextBox _destinationBox = new TextBox();
        private readonly TextBox _usernameBox = new TextBox();
        private readonly TextBox _passwordBox = new TextBox();
        private readonly ComboBox _scopeBox = new ComboBox();
        private readonly TextBox _rangeStartBox = new TextBox();
        private readonly TextBox _rangeEndBox = new TextBox();
        private readonly CheckBox _insecureBox = new CheckBox();
        private readonly Button _browseButton = new Button();
        private readonly Button _startButton = new Button();
        private readonly Button _cancelButton = new Button();
        private readonly Button _passwordToggleButton = new Button();
        private readonly ProgressBar _progressBar = new ProgressBar();
        private readonly Label _statusLabel = new Label();
        private readonly Label _countLabel = new Label();
        private readonly RichTextBox _logBox = new RichTextBox();
        private readonly Label _svnInfoLabel = new Label();
        private readonly ToolTip _toolTip = new ToolTip();

        private TableLayoutPanel _rangePanel;
        private string _svnExe;
        private string _svnVersion = string.Empty;
        private CancellationTokenSource _cancellation;
        private Stopwatch _stopwatch;
        private bool _running;

        public MainForm()
        {
            BuildUi();
        }

        // ---------- 界面构建 ----------

        private void BuildUi()
        {
            SuspendLayout();

            Text = AppTitle;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(880, 700);
            MinimumSize = new Size(780, 620);
            Font = new Font("Microsoft YaHei UI", 9F);

            var root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 6;
            root.Padding = new Padding(18, 14, 18, 12);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            root.Controls.Add(BuildHeader(), 0, 0);
            root.Controls.Add(BuildConnectionGroup(), 0, 1);
            root.Controls.Add(BuildActionBar(), 0, 2);
            root.Controls.Add(BuildProgressArea(), 0, 3);
            root.Controls.Add(BuildLogGroup(), 0, 4);
            root.Controls.Add(BuildFooter(), 0, 5);

            AcceptButton = _startButton;
            FormClosing += OnFormClosing;
            Shown += (sender, args) =>
            {
                _urlBox.Focus();
                PositionPasswordToggleButton();
                DetectSvn();
            };

            ResumeLayout(true);
        }

        private Control BuildHeader()
        {
            var panel = new FlowLayoutPanel();
            panel.Dock = DockStyle.Fill;
            panel.AutoSize = true;
            panel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            panel.FlowDirection = FlowDirection.TopDown;
            panel.WrapContents = false;
            panel.Margin = new Padding(0, 0, 0, 10);

            var title = new Label();
            title.Text = AppTitle;
            title.AutoSize = true;
            title.Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold);
            title.Margin = new Padding(0, 0, 0, 2);
            panel.Controls.Add(title);

            var subtitle = new Label();
            subtitle.Text = "导出仓库或项目路径下的全部版本，按真实版本号生成 r3263、r3264 … 完整快照目录。";
            subtitle.AutoSize = true;
            subtitle.ForeColor = HintColor;
            subtitle.Margin = new Padding(2, 0, 0, 0);
            panel.Controls.Add(subtitle);

            return panel;
        }

        private Control BuildConnectionGroup()
        {
            var group = new GroupBox();
            group.Text = " 连接设置 ";
            group.Dock = DockStyle.Fill;
            group.AutoSize = true;
            group.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            group.Padding = new Padding(12, 10, 12, 12);
            group.Margin = new Padding(0, 0, 0, 8);

            var grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Fill;
            grid.AutoSize = true;
            grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            grid.ColumnCount = 3;
            grid.RowCount = 7;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (var row = 0; row < 7; row++)
            {
                grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            }

            _urlBox.Dock = DockStyle.Fill;
            _urlBox.Margin = new Padding(8, 4, 0, 4);
            grid.Controls.Add(CreateLabel("仓库 URL"), 0, 0);
            grid.Controls.Add(_urlBox, 1, 0);
            grid.SetColumnSpan(_urlBox, 2);

            _destinationBox.Dock = DockStyle.Fill;
            _destinationBox.Margin = new Padding(8, 4, 8, 4);
            _destinationBox.Text = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SVN_History");

            _browseButton.Text = "浏览…";
            _browseButton.AutoSize = true;
            _browseButton.Margin = new Padding(0, 3, 0, 3);
            _browseButton.Click += OnBrowseClick;

            grid.Controls.Add(CreateLabel("导出目录"), 0, 1);
            grid.Controls.Add(_destinationBox, 1, 1);
            grid.Controls.Add(_browseButton, 2, 1);

            _usernameBox.Dock = DockStyle.Fill;
            _usernameBox.Margin = new Padding(8, 4, 18, 4);

            _passwordBox.Dock = DockStyle.Fill;
            _passwordBox.UseSystemPasswordChar = true;
            _passwordBox.Margin = new Padding(8, 4, 0, 4);

            _passwordToggleButton.Size = new Size(26, 18);
            _passwordToggleButton.Anchor = AnchorStyles.None;
            _passwordToggleButton.Margin = new Padding(0);
            _passwordToggleButton.FlatStyle = FlatStyle.Flat;
            _passwordToggleButton.FlatAppearance.BorderSize = 0;
            _passwordToggleButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(243, 244, 246);
            _passwordToggleButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(229, 231, 235);
            _passwordToggleButton.BackColor = Color.White;
            _passwordToggleButton.Cursor = Cursors.Hand;
            _passwordToggleButton.TabStop = false;
            _passwordToggleButton.Paint += OnPasswordTogglePaint;
            _passwordToggleButton.Click += OnPasswordToggleClick;

            var credentials = new TableLayoutPanel();
            credentials.Dock = DockStyle.Fill;
            credentials.AutoSize = true;
            credentials.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            credentials.ColumnCount = 4;
            credentials.Margin = new Padding(8, 4, 0, 4);
            credentials.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            credentials.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            credentials.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            credentials.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            credentials.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            credentials.Controls.Add(CreateLabel("用户名"), 0, 0);
            credentials.Controls.Add(_usernameBox, 1, 0);
            credentials.Controls.Add(CreateLabel("密码"), 2, 0);
            credentials.Controls.Add(_passwordBox, 3, 0);

            grid.Controls.Add(credentials, 1, 2);
            grid.SetColumnSpan(credentials, 2);

            _insecureBox.Text = "忽略 HTTPS 证书错误（自签名/过期证书）";
            _insecureBox.AutoSize = true;
            _insecureBox.Margin = new Padding(8, 4, 0, 4);
            grid.Controls.Add(_insecureBox, 1, 3);
            grid.SetColumnSpan(_insecureBox, 2);

            _scopeBox.DropDownStyle = ComboBoxStyle.DropDownList;
            _scopeBox.Items.Add("全部版本");
            _scopeBox.Items.Add("仅最新版本");
            _scopeBox.Items.Add("版本区间");
            _scopeBox.SelectedIndex = 0;
            _scopeBox.Width = 160;
            _scopeBox.Margin = new Padding(8, 4, 0, 4);
            _scopeBox.SelectedIndexChanged += OnScopeChanged;
            grid.Controls.Add(CreateLabel("导出范围"), 0, 4);
            grid.Controls.Add(_scopeBox, 1, 4);
            grid.SetColumnSpan(_scopeBox, 2);
            _toolTip.SetToolTip(
                _scopeBox,
                "全部版本：导出该 URL 的全部历史版本；仅最新版本：只导出该路径最后一次变更对应的版本目录；"
                + "版本区间：只导出指定版本范围内影响该路径的版本（含首尾）。");

            _rangePanel = new TableLayoutPanel();
            _rangePanel.AutoSize = true;
            _rangePanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _rangePanel.Dock = DockStyle.Fill;
            _rangePanel.ColumnCount = 4;
            _rangePanel.Margin = new Padding(8, 4, 0, 4);
            _rangePanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _rangePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90F));
            _rangePanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _rangePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90F));
            _rangePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var rangeStartLabel = CreateLabel("起始版本");
            rangeStartLabel.Margin = new Padding(0, 7, 8, 4);
            _rangeStartBox.Width = 80;
            _rangeStartBox.Margin = new Padding(0, 4, 18, 4);
            var rangeEndLabel = CreateLabel("结束版本");
            rangeEndLabel.Margin = new Padding(0, 7, 8, 4);
            _rangeEndBox.Width = 80;
            _rangeEndBox.Margin = new Padding(0, 4, 0, 4);

            _rangePanel.Controls.Add(rangeStartLabel, 0, 0);
            _rangePanel.Controls.Add(_rangeStartBox, 1, 0);
            _rangePanel.Controls.Add(rangeEndLabel, 2, 0);
            _rangePanel.Controls.Add(_rangeEndBox, 3, 0);
            _toolTip.SetToolTip(_rangeStartBox, "起始版本号（含），必须是不小于 1 的整数，且不能大于结束版本。");
            _toolTip.SetToolTip(_rangeEndBox, "结束版本号（含），必须是不小于 1 的整数，且不能超过仓库最新版本。");

            grid.Controls.Add(_rangePanel, 1, 5);
            grid.SetColumnSpan(_rangePanel, 2);

            var hint = new Label();
            hint.Text = "导出结构：<导出目录>\\r3263、r3264 ……（按真实版本号命名，区间含首尾）。";
            hint.AutoSize = true;
            hint.ForeColor = HintColor;
            hint.Margin = new Padding(0, 8, 0, 0);
            grid.Controls.Add(hint, 0, 6);
            grid.SetColumnSpan(hint, 3);

            UpdateScopeUi();

            group.Controls.Add(grid);
            group.Controls.Add(_passwordToggleButton);
            _passwordToggleButton.BringToFront();
            group.Layout += (sender, args) => PositionPasswordToggleButton();
            UpdatePasswordToggleState();
            return group;
        }

        private Control BuildActionBar()
        {
            var panel = new TableLayoutPanel();
            panel.Dock = DockStyle.Fill;
            panel.AutoSize = true;
            panel.ColumnCount = 2;
            panel.Margin = new Padding(0, 0, 0, 4);
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _startButton.Text = "开始导出";
            _startButton.AutoSize = true;
            _startButton.Padding = new Padding(8, 2, 8, 2);
            _startButton.Enabled = false;
            _startButton.Click += OnStartClick;

            _cancelButton.Text = "取消";
            _cancelButton.AutoSize = true;
            _cancelButton.Padding = new Padding(8, 2, 8, 2);
            _cancelButton.Enabled = false;
            _cancelButton.Click += OnCancelClick;

            var buttons = new FlowLayoutPanel();
            buttons.AutoSize = true;
            buttons.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            buttons.WrapContents = false;
            buttons.Margin = new Padding(0);
            buttons.Controls.Add(_startButton);
            buttons.Controls.Add(_cancelButton);
            panel.Controls.Add(buttons, 0, 0);

            _countLabel.AutoSize = true;
            _countLabel.ForeColor = HintColor;
            _countLabel.Anchor = AnchorStyles.Right;
            _countLabel.Margin = new Padding(0, 8, 0, 0);
            panel.Controls.Add(_countLabel, 1, 0);

            return panel;
        }

        private Control BuildProgressArea()
        {
            var panel = new TableLayoutPanel();
            panel.Dock = DockStyle.Fill;
            panel.AutoSize = true;
            panel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            panel.ColumnCount = 1;
            panel.Margin = new Padding(0, 0, 0, 8);
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _progressBar.Dock = DockStyle.Fill;
            _progressBar.Height = 18;
            _progressBar.Minimum = 0;
            _progressBar.Maximum = 1;
            _progressBar.Margin = new Padding(0);
            panel.Controls.Add(_progressBar, 0, 0);

            _statusLabel.Text = "就绪";
            _statusLabel.AutoSize = true;
            _statusLabel.ForeColor = StatusColor;
            _statusLabel.Margin = new Padding(2, 6, 0, 0);
            panel.Controls.Add(_statusLabel, 0, 1);

            return panel;
        }

        private Control BuildLogGroup()
        {
            var group = new GroupBox();
            group.Text = " 日志 ";
            group.Dock = DockStyle.Fill;
            group.Padding = new Padding(10);
            group.Margin = new Padding(0, 4, 0, 8);

            _logBox.Dock = DockStyle.Fill;
            _logBox.ReadOnly = true;
            _logBox.BackColor = Color.White;
            _logBox.BorderStyle = BorderStyle.None;
            _logBox.Font = new Font("Consolas", 9F);
            _logBox.WordWrap = true;
            _logBox.DetectUrls = false;
            _logBox.ScrollBars = RichTextBoxScrollBars.Vertical;
            group.Controls.Add(_logBox);

            return group;
        }

        private Control BuildFooter()
        {
            _svnInfoLabel.Text = "正在检测 svn 命令行 …";
            _svnInfoLabel.AutoSize = true;
            _svnInfoLabel.ForeColor = HintColor;
            _svnInfoLabel.Margin = new Padding(0, 4, 0, 0);
            return _svnInfoLabel;
        }

        private static Label CreateLabel(string text)
        {
            var label = new Label();
            label.Text = text;
            label.AutoSize = true;
            label.Anchor = AnchorStyles.Left;
            label.Margin = new Padding(0, 7, 0, 4);
            return label;
        }

        // ---------- 密码显示切换 ----------

        private void PositionPasswordToggleButton()
        {
            var host = _passwordToggleButton.Parent;
            if (host == null || !_passwordBox.IsHandleCreated)
            {
                return;
            }

            var target = _passwordBox.PointToScreen(new Point(
                _passwordBox.Width - _passwordToggleButton.Width - 2,
                (_passwordBox.Height - _passwordToggleButton.Height) / 2));
            _passwordToggleButton.Location = host.PointToClient(target);
        }

        private void OnPasswordToggleClick(object sender, EventArgs e)
        {
            _passwordBox.UseSystemPasswordChar = !_passwordBox.UseSystemPasswordChar;
            UpdatePasswordToggleState();
        }

        private void UpdatePasswordToggleState()
        {
            var visible = !_passwordBox.UseSystemPasswordChar;
            var tip = visible ? "隐藏密码" : "显示密码";
            _toolTip.SetToolTip(_passwordToggleButton, tip);
            _passwordToggleButton.AccessibleName = tip;
            _passwordToggleButton.Invalidate();
        }

        private void OnPasswordTogglePaint(object sender, PaintEventArgs e)
        {
            var graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            var width = (float)_passwordToggleButton.Width;
            var height = (float)_passwordToggleButton.Height;
            var middleY = height / 2F;
            var color = Color.FromArgb(75, 85, 99);

            using (var pen = new Pen(color, 1.4F))
            using (var path = new GraphicsPath())
            {
                path.AddBezier(4F, middleY, width * 0.24F, middleY - 6F, width * 0.76F, middleY - 6F, width - 4F, middleY);
                path.AddBezier(width - 4F, middleY, width * 0.76F, middleY + 6F, width * 0.24F, middleY + 6F, 4F, middleY);
                graphics.DrawPath(pen, path);

                using (var brush = new SolidBrush(color))
                {
                    graphics.FillEllipse(brush, width / 2F - 2.2F, middleY - 2.2F, 4.4F, 4.4F);
                }

                if (!_passwordBox.UseSystemPasswordChar)
                {
                    graphics.DrawLine(pen, 5F, height - 4F, width - 5F, 4F);
                }
            }
        }

        // ---------- svn 检测 ----------

        private async void DetectSvn()
        {
            _svnExe = SvnLocator.Find();
            if (_svnExe == null)
            {
                _startButton.Enabled = false;
                _statusLabel.Text = "未检测到 svn 命令行";
                _svnInfoLabel.Text = "未找到 svn 命令行，请安装 SVN 客户端并将其 bin 目录加入 PATH。";
                _svnInfoLabel.ForeColor = ErrorColor;
                return;
            }

            _svnInfoLabel.Text = string.Format("svn 命令行：{0}  （正在读取版本 …）", _svnExe);
            _svnVersion = await SvnRunner.GetVersionAsync(_svnExe);
            if (IsDisposed)
            {
                return;
            }

            var versionText = string.IsNullOrWhiteSpace(_svnVersion) ? "未知" : _svnVersion;
            _svnInfoLabel.Text = string.Format("svn 命令行：{0}  （版本 {1}）", _svnExe, versionText);
            _svnInfoLabel.ForeColor = HintColor;
            _startButton.Enabled = true;
        }

        // ---------- 界面事件 ----------

        private void OnBrowseClick(object sender, EventArgs e)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择导出根目录";
                dialog.ShowNewFolderButton = true;

                var current = _destinationBox.Text.Trim();
                if (Directory.Exists(current))
                {
                    dialog.SelectedPath = current;
                }

                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _destinationBox.Text = dialog.SelectedPath;
                }
            }
        }

        private void OnScopeChanged(object sender, EventArgs e)
        {
            UpdateScopeUi();
        }

        private void UpdateScopeUi()
        {
            if (_rangePanel == null)
            {
                return;
            }

            var isRange = _scopeBox.SelectedIndex == 2;
            _rangePanel.Visible = isRange;
            _rangePanel.Enabled = isRange && !_running;
        }

        private ExportScope GetSelectedScope()
        {
            switch (_scopeBox.SelectedIndex)
            {
                case 1:
                    return ExportScope.LatestOnly;

                case 2:
                    return ExportScope.RevisionRange;

                default:
                    return ExportScope.AllRevisions;
            }
        }

        private bool TryValidateRange(out long start, out long end)
        {
            start = 0;
            end = 0;

            var startText = _rangeStartBox.Text.Trim();
            var endText = _rangeEndBox.Text.Trim();

            if (startText.Length == 0)
            {
                ShowWarning("请填写起始版本号。");
                _rangeStartBox.Focus();
                return false;
            }

            if (endText.Length == 0)
            {
                ShowWarning("请填写结束版本号。");
                _rangeEndBox.Focus();
                return false;
            }

            if (!long.TryParse(startText, NumberStyles.Integer, CultureInfo.InvariantCulture, out start)
                || start < 1)
            {
                ShowWarning("起始版本号必须是大于 0 的整数。");
                _rangeStartBox.Focus();
                _rangeStartBox.SelectAll();
                return false;
            }

            if (!long.TryParse(endText, NumberStyles.Integer, CultureInfo.InvariantCulture, out end)
                || end < 1)
            {
                ShowWarning("结束版本号必须是大于 0 的整数。");
                _rangeEndBox.Focus();
                _rangeEndBox.SelectAll();
                return false;
            }

            if (start > end)
            {
                ShowWarning(string.Format("起始版本 r{0} 不能大于结束版本 r{1}。", start, end));
                _rangeStartBox.Focus();
                return false;
            }

            return true;
        }

        private async void OnStartClick(object sender, EventArgs e)
        {
            if (_running || _svnExe == null)
            {
                return;
            }

            var url = _urlBox.Text.Trim();
            var destination = _destinationBox.Text.Trim();

            if (url.Length == 0)
            {
                ShowWarning("请填写仓库 URL。");
                return;
            }

            if (destination.Length == 0)
            {
                ShowWarning("请填写导出目录。");
                return;
            }

            if (!Path.IsPathRooted(destination))
            {
                ShowWarning("导出目录请使用绝对路径，例如 D:\\SVN_History。");
                return;
            }

            var scope = GetSelectedScope();
            long rangeStart = 0;
            long rangeEnd = 0;
            if (scope == ExportScope.RevisionRange && !TryValidateRange(out rangeStart, out rangeEnd))
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(destination);
            }
            catch (Exception exception)
            {
                ShowError("无法创建导出目录：" + Environment.NewLine + exception.Message);
                return;
            }

            _logBox.Clear();
            _progressBar.Value = 0;
            _progressBar.Maximum = 1;
            _countLabel.Text = string.Empty;
            _statusLabel.ForeColor = StatusColor;
            _statusLabel.Text = "准备中 …";
            _stopwatch = Stopwatch.StartNew();

            SetRunningState(true);

            _cancellation = new CancellationTokenSource();
            var token = _cancellation.Token;
            var options = new ExportOptions();
            options.Url = url;
            options.Destination = destination;
            options.Username = _usernameBox.Text.Trim();
            options.Password = _passwordBox.Text;
            options.Insecure = _insecureBox.Checked;
            options.Scope = scope;
            if (scope == ExportScope.RevisionRange)
            {
                options.RangeStart = rangeStart;
                options.RangeEnd = rangeEnd;
            }

            var exporter = new SvnExporter(_svnExe, _svnVersion);
            var report = new Action<ExportEvent>(PostEvent);

            try
            {
                var result = await Task.Run(() => exporter.ExportAllAsync(options, report, token), token);
                FinishSuccess(result);
            }
            catch (OperationCanceledException)
            {
                FinishCancelled();
            }
            catch (Exception exception)
            {
                FinishError(exception.Message);
            }
            finally
            {
                if (_cancellation != null)
                {
                    _cancellation.Dispose();
                    _cancellation = null;
                }

                SetRunningState(false);
            }
        }

        private void OnCancelClick(object sender, EventArgs e)
        {
            if (!_running)
            {
                return;
            }

            _cancelButton.Enabled = false;
            _statusLabel.ForeColor = WarningColor;
            _statusLabel.Text = "正在取消 …";
            if (_cancellation != null)
            {
                _cancellation.Cancel();
            }
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_running)
            {
                return;
            }

            var answer = MessageBox.Show(
                this,
                "导出正在进行，确定取消并退出吗？",
                AppTitle,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (answer != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }

            if (_cancellation != null)
            {
                _cancellation.Cancel();
            }
        }

        // ---------- 导出事件处理 ----------

        private void PostEvent(ExportEvent exportEvent)
        {
            if (!IsHandleCreated || IsDisposed)
            {
                return;
            }

            try
            {
                BeginInvoke(new Action(() => HandleEvent(exportEvent)));
            }
            catch (InvalidOperationException)
            {
                // 窗体已关闭。
            }
        }

        private void HandleEvent(ExportEvent exportEvent)
        {
            if (IsDisposed)
            {
                return;
            }

            switch (exportEvent.Kind)
            {
                case ExportEventKind.Log:
                    AppendLog(exportEvent.Message, StatusColor);
                    break;

                case ExportEventKind.Status:
                    _statusLabel.Text = exportEvent.Message;
                    break;

                case ExportEventKind.Progress:
                    UpdateProgress(exportEvent.Done, exportEvent.Total);
                    break;
            }
        }

        private void UpdateProgress(int done, int total)
        {
            var maximum = Math.Max(1, total);
            if (_progressBar.Maximum != maximum)
            {
                if (_progressBar.Value > maximum)
                {
                    _progressBar.Value = maximum;
                }

                _progressBar.Maximum = maximum;
            }

            var value = done;
            if (value < _progressBar.Minimum)
            {
                value = _progressBar.Minimum;
            }

            if (value > maximum)
            {
                value = maximum;
            }

            _progressBar.Value = value;
            _countLabel.Text = string.Format("{0} / {1}", done, total);
        }

        private void AppendLog(string message, Color color)
        {
            if (IsDisposed)
            {
                return;
            }

            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.SelectionLength = 0;
            _logBox.SelectionColor = color;
            _logBox.AppendText(string.Format("[{0:HH:mm:ss}] {1}{2}", DateTime.Now, message, Environment.NewLine));
            _logBox.SelectionColor = _logBox.ForeColor;
            _logBox.ScrollToCaret();
        }

        private void FinishSuccess(ExportResult result)
        {
            if (IsDisposed)
            {
                return;
            }

            SetRunningState(false);
            var elapsed = _stopwatch != null ? _stopwatch.Elapsed.TotalSeconds : result.Elapsed.TotalSeconds;

            _statusLabel.ForeColor = SuccessColor;
            _statusLabel.Text = "导出完成";
            AppendLog(
                string.Format("完成：共 {0} 个版本，耗时 {1:F1} 秒，输出目录 {2}", result.Total, elapsed, result.Destination),
                SuccessColor);
            UpdateProgress(result.Total, result.Total);

            MessageBox.Show(
                this,
                string.Format(
                    "导出完成。{0}{0}版本数：{1}{0}输出目录：{2}{0}耗时：{3:F1} 秒",
                    Environment.NewLine,
                    result.Total,
                    result.Destination,
                    elapsed),
                AppTitle,
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private void FinishCancelled()
        {
            if (IsDisposed)
            {
                return;
            }

            SetRunningState(false);
            _statusLabel.ForeColor = WarningColor;
            _statusLabel.Text = "已取消";
            AppendLog("用户取消了导出，已生成的目录保留在磁盘上。", ErrorColor);
        }

        private void FinishError(string message)
        {
            if (IsDisposed)
            {
                return;
            }

            SetRunningState(false);
            _statusLabel.ForeColor = ErrorColor;
            _statusLabel.Text = "导出失败";
            AppendLog(message, ErrorColor);

            MessageBox.Show(
                this,
                "导出失败：" + Environment.NewLine + Environment.NewLine + message,
                AppTitle,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private void SetRunningState(bool running)
        {
            _running = running;
            if (IsDisposed)
            {
                return;
            }

            _urlBox.Enabled = !running;
            _destinationBox.Enabled = !running;
            _usernameBox.Enabled = !running;
            _passwordBox.Enabled = !running;
            _scopeBox.Enabled = !running;
            _passwordToggleButton.Enabled = !running;
            _insecureBox.Enabled = !running;
            _browseButton.Enabled = !running;
            _startButton.Enabled = !running && _svnExe != null;
            _cancelButton.Enabled = running;
            UpdateScopeUi();
        }

        private void ShowWarning(string message)
        {
            MessageBox.Show(this, message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void ShowError(string message)
        {
            MessageBox.Show(this, message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
