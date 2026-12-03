# SVN 历史版本导出工具

一个基于 C# WinForms（.NET Framework 4.7.2）的桌面小工具，用于把 SVN 仓库中某个 URL（仓库根、分支、标签或任意子目录）在历史版本中的内容，逐个版本导出为独立目录。每个版本对应一个以真实版本号命名的目录（如 `r3263`、`r3264`），并在目录根部生成一个 `changenote.txt` 记录该版本的提交信息。

## 运行环境

- Windows
- .NET Framework 4.7.2 或更高版本
- svn 命令行客户端（也可直接使用免安装包中自带的 svn，见下文）

## 界面选项

程序启动后会自动检测 svn 命令行，并在窗口底部显示所使用的 svn 路径和版本号；检测不到 svn 时“开始导出”按钮不可用。

| 选项 | 说明 |
| --- | --- |
| 仓库 URL | 要导出内容的 SVN URL，例如 `https://svn.example.com/repo/trunk/project`。 |
| 导出目录 | 导出根目录，必须填写绝对路径，默认是“我的文档\SVN_History”。可通过“浏览…”选择，目录不存在时会自动创建。 |
| 用户名 / 密码 | 可选的认证信息。svn 始终以 `--non-interactive` 运行；填写用户名后会附加 `--username`，密码非空时再附加 `--password`，用户名为空时不附加认证参数。 |
| 密码显示切换 | 密码框右侧的小眼睛按钮，用于在明文和掩码之间切换。 |
| 忽略 HTTPS 证书错误 | 勾选后为 svn 命令附加 `--trust-server-cert`；当 svn 版本不低于 1.9 时，还会附加 `--trust-server-cert-failures=unknown-ca,cn-mismatch,expired,not-yet-valid,other`，用于访问使用自签名或过期证书的 HTTPS 仓库。 |
| 导出范围 | 三种范围之一，见下一节。 |
| 开始导出 / 取消 | 导出过程中界面控件会被禁用，可随时点击“取消”；取消会终止当前 svn 进程，已经生成的目录会保留在磁盘上。 |

导出过程有进度条、状态提示和日志区域，完成后会弹窗显示版本数、输出目录和耗时。

## 三种导出范围

1. **全部版本**
   通过 `svn log --xml -v` 读取该 URL 的全部历史版本，并逐个导出。

2. **仅最新版本**
   读取该路径“最后一次变更”对应的版本（`svn log --xml -v -l 1`），只导出这一个版本。注意它不一定是仓库的 HEAD 版本，而是该路径最后一次发生变更的版本。

3. **版本区间**
   填写起始版本号和结束版本号（均包含首尾，必须是不小于 1 的整数，且起始版本不能大于结束版本）。程序先用 `svn info --xml` 读取仓库最新版本做范围校验，再用 `svn log --xml -v -r起始:结束` 读取该区间内影响此路径的版本并逐个导出。若区间内没有任何影响该路径的版本，会报错提示。

## 输出结构

假设导出目录为 `D:\SVN_History`，导出了 r3263、r3264 两个版本，则结构如下：

```text
D:\SVN_History\
├─ r3263\
│  ├─ changenote.txt
│  └─ （该版本 r3263 的完整文件快照）
└─ r3264\
   ├─ changenote.txt
   └─ （该版本 r3264 的完整文件快照）
```

每个版本目录通过 `svn export --force -r<版本号>` 生成，是该版本下该 URL 的完整内容快照（不含 `.svn` 工作副本信息）。

同目录下的 `changenote.txt`（UTF-8 无 BOM）包含：

- 版本号（`r` + 真实版本号）
- 作者
- 提交时间
- 提交说明（没有说明时写“（无提交说明）”）
- 本次提交的变更文件列表（操作类型 + 路径，如 `M  /trunk/xxx`）

## 免安装包

仓库中的 `dist/SvnHistoryExport.zip` 是可直接分发的免安装包，解压后主要包含：

```text
SvnHistoryExport.exe          主程序
SvnHistoryExport.Core.dll     核心导出逻辑
SvnHistoryExport.exe.config   .NET Framework 4.7.2 运行时配置
svn\bin\                      自带的 svn 1.11.1 及其依赖 DLL
```

程序查找 svn 的顺序（见 `SvnLocator`）：

1. 程序目录下的 `svn\bin\svn.exe`（即免安装包自带的 svn，优先使用）
2. 系统 `PATH` 中的 `svn.exe`
3. 常见安装位置，如 TortoiseSVN、SlikSVN、CollabNet 的 `svn.exe`

因此解压免安装包后，目标机不需要另外安装 SVN 客户端，只需安装 .NET Framework 4.7.2 即可运行。

## 编译

使用 MSBuild 编译整个解决方案（需要 .NET Framework 4.7.2 的开发环境，例如 Visual Studio 或 Build Tools）：

```bat
msbuild SvnHistoryExport.sln /p:Configuration=Release
```

或者在 Visual Studio 中打开 `SvnHistoryExport.sln`，选择 Release 配置后生成。

编译输出：

- 主程序：`src\SvnHistoryExport.App\bin\Release\SvnHistoryExport.exe`
- 核心库：`src\SvnHistoryExport.App\bin\Release\SvnHistoryExport.Core.dll`

如需生成免安装包，把上述输出与 `svn\bin` 一起放入 `dist\SvnHistoryExport\` 目录并压缩为 `dist\SvnHistoryExport.zip` 即可。

## 项目结构

```text
SvnHistoryExport.sln
src\
├─ SvnHistoryExport.Core\     核心库：svn 定位、命令执行、版本解析与导出
│  ├─ SvnLocator.cs           查找 svn.exe（自带优先 → PATH → 常见安装位置）
│  ├─ SvnRunner.cs            执行 svn 命令并解码输出
│  ├─ SvnExporter.cs          读取版本列表、逐版本导出、写 changenote.txt
│  └─ ExportModels.cs         导出参数、范围枚举、结果与事件模型
└─ SvnHistoryExport.App\      WinForms 界面
   ├─ Program.cs
   └─ MainForm.cs
dist\
└─ SvnHistoryExport.zip       免安装包（含 svn 1.11.1 及依赖）
```
