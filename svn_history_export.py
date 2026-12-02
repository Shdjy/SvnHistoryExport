# -*- coding: utf-8 -*-
"""SVN 全版本导出工具。

导出某个仓库（或仓库中的某个项目路径）的每一个版本，生成：
    <导出目录>\\Revision_1、Revision_2 …… Revision_N
每个目录内是该版本完整的项目内容。

依赖：本机 svn 命令行（TortoiseSVN 命令行工具 / SlikSVN / CollabNet 均可）。
运行：python svn_history_export.py
     python svn_history_export.py --url <URL> --dest <目录> [--username u --password p] [--insecure]
"""

import argparse
import ctypes
import locale
import os
import queue
import shutil
import subprocess
import sys
import threading
import time
import xml.etree.ElementTree as ET

import tkinter as tk
import tkinter.font as tkfont
from tkinter import filedialog, messagebox, ttk
from tkinter.scrolledtext import ScrolledText

APP_TITLE = "SVN 全版本导出工具"
DEFAULT_DEST = r"D:\SVN_History"

CREATE_NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0) if os.name == "nt" else 0

SVN_EXE = None
SVN_VERSION = ""


class Cancelled(Exception):
    """用户取消了导出任务。"""


class SvnError(Exception):
    """svn 命令执行失败。"""


def decode_output(data):
    """尽量正确地解码 svn 的字节输出。"""
    if not data:
        return ""
    encodings = ["utf-8", locale.getpreferredencoding(False), "gbk"]
    for enc in encodings:
        if not enc:
            continue
        try:
            return data.decode(enc)
        except (UnicodeDecodeError, LookupError):
            continue
    return data.decode("utf-8", errors="replace")


def find_svn():
    """在 PATH 与常见安装位置中查找 svn.exe。"""
    found = shutil.which("svn")
    if found:
        return found
    if os.name == "nt":
        program_dirs = [
            os.environ.get("ProgramFiles", r"C:\Program Files"),
            os.environ.get("ProgramFiles(x86)", r"C:\Program Files (x86)"),
        ]
        candidates = []
        for base in program_dirs:
            candidates.extend([
                os.path.join(base, "TortoiseSVN", "bin", "svn.exe"),
                os.path.join(base, "SlikSvn", "bin", "svn.exe"),
                os.path.join(base, "CollabNet", "Subversion Client", "svn.exe"),
            ])
        for path in candidates:
            if os.path.isfile(path):
                return path
    return None


def run_quiet(command, timeout=15):
    """执行一条不需要交互的辅助命令，返回 (returncode, stdout)。"""
    try:
        proc = subprocess.run(
            command,
            capture_output=True,
            stdin=subprocess.DEVNULL,
            creationflags=CREATE_NO_WINDOW,
            timeout=timeout,
        )
        return proc.returncode, decode_output(proc.stdout).strip()
    except (OSError, subprocess.SubprocessError):
        return -1, ""


def detect_svn():
    """定位 svn 并读取版本号。"""
    global SVN_EXE, SVN_VERSION
    SVN_EXE = find_svn()
    SVN_VERSION = ""
    if not SVN_EXE:
        return
    code, out = run_quiet([SVN_EXE, "--version", "--quiet"])
    if code == 0:
        SVN_VERSION = out


def svn_new_enough(major, minor):
    """判断当前 svn 版本是否不低于指定版本。"""
    if not SVN_VERSION:
        return False
    parts = SVN_VERSION.split(".")
    try:
        return (int(parts[0]), int(parts[1])) >= (major, minor)
    except (IndexError, ValueError):
        return False


def build_auth_args(username, password, insecure):
    """构造 svn 的认证相关参数。"""
    args = ["--non-interactive"]
    if username:
        args += ["--username", username]
        if password:
            args += ["--password", password]
    if insecure:
        args.append("--trust-server-cert")
        if svn_new_enough(1, 9):
            args.append(
                "--trust-server-cert-failures=unknown-ca,cn-mismatch,expired,not-yet-valid,other"
            )
    return args


class SvnJob:
    """封装一次可取消的 svn 命令执行过程。"""

    def __init__(self):
        self._proc = None
        self._lock = threading.Lock()
        self.cancelled = False

    def cancel(self):
        with self._lock:
            self.cancelled = True
            if self._proc is not None and self._proc.poll() is None:
                try:
                    self._proc.kill()
                except OSError:
                    pass

    def run(self, args):
        with self._lock:
            if self.cancelled:
                raise Cancelled()
            self._proc = subprocess.Popen(
                [SVN_EXE] + args,
                stdin=subprocess.DEVNULL,
                stdout=subprocess.PIPE,
                stderr=subprocess.PIPE,
                creationflags=CREATE_NO_WINDOW,
            )
            proc = self._proc
        stdout, stderr = proc.communicate()
        with self._lock:
            self._proc = None
            cancelled = self.cancelled
        if cancelled:
            raise Cancelled()
        return proc.returncode, stdout, stderr


def list_revisions(job, url, auth_args, emit):
    """读取 URL 路径的全部提交版本，按版本号升序返回。"""
    emit("status", "正在读取版本列表 …")
    emit("log", "读取版本列表: %s" % url)
    code, stdout, stderr = job.run(["log", "--xml"] + auth_args + [url])
    if code != 0:
        message = decode_output(stderr).strip() or decode_output(stdout).strip()
        raise SvnError("读取版本列表失败（svn log 返回 %d）：\n%s" % (code, message))
    try:
        root = ET.fromstring(stdout.lstrip())
    except ET.ParseError as exc:
        raise SvnError("解析 svn log 输出失败：%s" % exc)
    entries = []
    for node in root.findall("logentry"):
        entries.append({
            "revision": int(node.get("revision", "0")),
            "author": (node.findtext("author") or "").strip(),
            "date": (node.findtext("date") or "").strip(),
            "message": (node.findtext("msg") or "").strip(),
        })
    entries.sort(key=lambda item: item["revision"])
    return entries


def export_revision(job, url, revision, target, auth_args):
    """将指定版本完整导出到 target 目录。"""
    if not os.path.isdir(target):
        os.makedirs(target)
    code, stdout, stderr = job.run(
        ["export", "--quiet", "--force", "-r", str(revision)]
        + auth_args + [url, target]
    )
    if code != 0:
        message = decode_output(stderr).strip() or decode_output(stdout).strip()
        raise SvnError("导出 r%d 失败（svn export 返回 %d）：\n%s" % (revision, code, message))


def describe_entry(entry):
    """把提交信息压缩成一行日志。"""
    message = " ".join(entry["message"].split())
    if len(message) > 60:
        message = message[:60] + "…"
    parts = ["r%d" % entry["revision"]]
    if entry["author"]:
        parts.append(entry["author"])
    if entry["date"]:
        parts.append(entry["date"][:10])
    if message:
        parts.append(message)
    return "  ".join(parts)


def export_all(job, url, dest, username, password, insecure, emit):
    """执行完整的全版本导出，返回统计信息。"""
    dest = os.path.abspath(dest)
    os.makedirs(dest, exist_ok=True)
    auth_args = build_auth_args(username, password, insecure)

    emit("log", "导出目录: %s" % dest)
    entries = list_revisions(job, url, auth_args, emit)
    total = len(entries)
    if total == 0:
        raise SvnError("没有读取到任何版本，请确认 URL 是否正确。")

    emit("log", "共 %d 个版本（r%d ~ r%d）。" % (total, entries[0]["revision"], entries[-1]["revision"]))

    for index, entry in enumerate(entries, 1):
        if job.cancelled:
            raise Cancelled()
        target = os.path.join(dest, "Revision_%d" % index)
        emit("progress", (index - 1, total))
        emit("status", "正在导出 Revision_%d / %d（r%d）…" % (index, total, entry["revision"]))
        emit("log", "[%d/%d] %s -> %s" % (index, total, describe_entry(entry), os.path.basename(target)))
        export_revision(job, url, entry["revision"], target, auth_args)

    emit("progress", (total, total))
    emit("status", "导出完成")
    return {"total": total, "dest": dest}


def build_worker(emit, job, url, dest, username, password, insecure):
    """工作线程主体。"""

    def worker():
        try:
            start = time.time()
            result = export_all(job, url, dest, username, password, insecure, emit)
            result["elapsed"] = time.time() - start
            emit("done", result)
        except Cancelled:
            emit("cancelled", None)
        except Exception as exc:  # 拒绝的 URL、认证失败、磁盘错误等统一提示
            emit("error", str(exc))

    return worker


class SvnExportApp:
    """图形界面。"""

    def __init__(self, root):
        self.root = root
        self.queue = queue.Queue()
        self.job = None
        self.thread = None
        self.running = False
        self.started_at = 0.0

        self._init_window()
        self._build_ui()
        self._start_poll()

    def _init_window(self):
        self.root.title(APP_TITLE)
        self.root.geometry("780x640")
        self.root.minsize(700, 560)

        for name in ("TkDefaultFont", "TkTextFont", "TkMenuFont", "TkHeadingFont"):
            try:
                tkfont.nametofont(name).configure(family="Microsoft YaHei UI", size=9)
            except tk.TclError:
                pass

        style = ttk.Style()
        try:
            style.theme_use("vista")
        except tk.TclError:
            pass
        style.configure("Title.TLabel", font=("Microsoft YaHei UI", 15, "bold"))
        style.configure("Hint.TLabel", foreground="#6b7280")
        style.configure("Status.TLabel", foreground="#374151")
        style.configure("Error.TLabel", foreground="#b91c1c")

    def _build_ui(self):
        outer = ttk.Frame(self.root, padding=16)
        outer.pack(fill="both", expand=True)
        outer.columnconfigure(0, weight=1)

        header = ttk.Frame(outer)
        header.grid(row=0, column=0, sticky="ew")
        ttk.Label(header, text=APP_TITLE, style="Title.TLabel").pack(anchor="w")
        ttk.Label(
            header,
            text="导出仓库或项目路径下的全部版本，生成 Revision_1 … Revision_N 完整快照目录。",
            style="Hint.TLabel",
        ).pack(anchor="w", pady=(3, 12))

        form = ttk.LabelFrame(outer, text=" 连接设置 ", padding=12)
        form.grid(row=1, column=0, sticky="ew")
        form.columnconfigure(1, weight=1)

        self.url_var = tk.StringVar()
        self.dest_var = tk.StringVar(value=DEFAULT_DEST)
        self.user_var = tk.StringVar()
        self.pass_var = tk.StringVar()
        self.insecure_var = tk.BooleanVar(value=False)

        ttk.Label(form, text="仓库 URL").grid(row=0, column=0, sticky="w", pady=4)
        url_entry = ttk.Entry(form, textvariable=self.url_var)
        url_entry.grid(row=0, column=1, columnspan=2, sticky="ew", padx=(10, 0), pady=4)

        ttk.Label(form, text="导出目录").grid(row=1, column=0, sticky="w", pady=4)
        ttk.Entry(form, textvariable=self.dest_var).grid(
            row=1, column=1, sticky="ew", padx=(10, 8), pady=4
        )
        ttk.Button(form, text="浏览…", command=self._browse_dest).grid(
            row=1, column=2, sticky="w", pady=4
        )

        credentials = ttk.Frame(form)
        credentials.grid(row=2, column=1, columnspan=2, sticky="ew", padx=(10, 0), pady=4)
        credentials.columnconfigure(1, weight=1)
        credentials.columnconfigure(3, weight=1)
        ttk.Label(credentials, text="用户名").grid(row=0, column=0, sticky="w")
        ttk.Entry(credentials, textvariable=self.user_var).grid(
            row=0, column=1, sticky="ew", padx=(8, 18)
        )
        ttk.Label(credentials, text="密码").grid(row=0, column=2, sticky="w")
        ttk.Entry(credentials, textvariable=self.pass_var, show="*").grid(
            row=0, column=3, sticky="ew", padx=(8, 0)
        )

        ttk.Checkbutton(
            form, text="忽略 HTTPS 证书错误（自签名/过期证书）", variable=self.insecure_var
        ).grid(row=3, column=1, columnspan=2, sticky="w", padx=(10, 0), pady=4)

        ttk.Label(
            form,
            text="导出结构：<导出目录>\\Revision_1、Revision_2 …… Revision_N（按版本号升序）",
            style="Hint.TLabel",
        ).grid(row=4, column=0, columnspan=3, sticky="w", pady=(8, 0))

        action = ttk.Frame(outer)
        action.grid(row=2, column=0, sticky="ew", pady=(12, 6))
        self.start_btn = ttk.Button(action, text="开始导出", command=self._on_start)
        self.cancel_btn = ttk.Button(action, text="取消", command=self._on_cancel, state="disabled")
        self.start_btn.pack(side="left")
        self.cancel_btn.pack(side="left", padx=(8, 0))
        self.count_var = tk.StringVar(value="")
        ttk.Label(action, textvariable=self.count_var, style="Hint.TLabel").pack(side="right")

        progress_box = ttk.Frame(outer)
        progress_box.grid(row=3, column=0, sticky="new")
        self.progress = ttk.Progressbar(progress_box, mode="determinate", maximum=1, value=0)
        self.progress.pack(fill="x")
        self.status_var = tk.StringVar(value="就绪")
        self.status_label = ttk.Label(
            progress_box, textvariable=self.status_var, style="Status.TLabel"
        )
        self.status_label.pack(anchor="w", pady=(6, 0))

        log_box = ttk.LabelFrame(outer, text=" 日志 ", padding=8)
        log_box.grid(row=4, column=0, sticky="nsew", pady=(10, 0))
        outer.rowconfigure(4, weight=1)
        self.log_text = ScrolledText(
            log_box, height=12, wrap="word", font=("Consolas", 9),
            state="disabled", borderwidth=0, highlightthickness=0,
        )
        self.log_text.pack(fill="both", expand=True)
        self.log_text.tag_configure("info", foreground="#1f2937")
        self.log_text.tag_configure("ok", foreground="#15803d")
        self.log_text.tag_configure("err", foreground="#b91c1c")
        self.log_text.tag_configure("dim", foreground="#6b7280")

        if SVN_EXE:
            version_text = "svn 命令行: %s  (版本 %s)" % (SVN_EXE, SVN_VERSION or "未知")
            footer = ttk.Label(outer, text=version_text, style="Hint.TLabel")
        else:
            footer = ttk.Label(
                outer,
                text="未找到 svn 命令行，请安装 SVN 客户端并将其 bin 目录加入 PATH。",
                style="Error.TLabel",
            )
            self.start_btn.configure(state="disabled")
            self.status_var.set("未检测到 svn 命令行")
        footer.grid(row=5, column=0, sticky="w", pady=(8, 0))

        url_entry.focus_set()
        self.root.protocol("WM_DELETE_WINDOW", self._on_close)
        self.root.bind("<Return>", lambda event: self._on_start())

    # ---------- 界面事件 ----------

    def _browse_dest(self):
        current = self.dest_var.get().strip() or DEFAULT_DEST
        initial = current if os.path.isdir(current) else os.path.dirname(current) or "."
        if not os.path.isdir(initial):
            initial = os.getcwd()
        path = filedialog.askdirectory(title="选择导出根目录", initialdir=initial)
        if path:
            self.dest_var.set(os.path.normpath(path))

    def _on_start(self):
        if self.running:
            return
        url = self.url_var.get().strip()
        dest = self.dest_var.get().strip()
        if not url:
            messagebox.showwarning(APP_TITLE, "请填写仓库 URL。")
            return
        if not dest:
            messagebox.showwarning(APP_TITLE, "请填写导出目录。")
            return
        if not os.path.isabs(dest):
            messagebox.showwarning(APP_TITLE, "导出目录请使用绝对路径，例如 D:\\SVN_History。")
            return
        try:
            os.makedirs(dest, exist_ok=True)
        except OSError as exc:
            messagebox.showerror(APP_TITLE, "无法创建导出目录：\n%s" % exc)
            return

        self.log_text.configure(state="normal")
        self.log_text.delete("1.0", "end")
        self.log_text.configure(state="disabled")
        self.count_var.set("")
        self.progress.configure(maximum=1, value=0)

        self.running = True
        self.started_at = time.time()
        self.start_btn.configure(state="disabled")
        self.cancel_btn.configure(state="normal")
        self.status_var.set("准备中 …")

        self.job = SvnJob()
        worker = build_worker(
            emit=lambda kind, payload=None: self.queue.put((kind, payload)),
            job=self.job, url=url, dest=dest,
            username=self.user_var.get().strip(),
            password=self.pass_var.get(),
            insecure=self.insecure_var.get(),
        )
        self.thread = threading.Thread(target=worker, daemon=True)
        self.thread.start()

    def _on_cancel(self):
        if self.running and self.job is not None:
            self.cancel_btn.configure(state="disabled")
            self.status_var.set("正在取消 …")
            self.job.cancel()

    def _on_close(self):
        if self.running and self.job is not None:
            if not messagebox.askyesno(APP_TITLE, "导出正在进行，确定取消并退出吗？"):
                return
            self.job.cancel()
        self.root.destroy()

    # ---------- 队列消息处理 ----------

    def _start_poll(self):
        self.root.after(100, self._poll)

    def _poll(self):
        try:
            while True:
                kind, payload = self.queue.get_nowait()
                self._handle(kind, payload)
        except queue.Empty:
            pass
        try:
            if self.root.winfo_exists():
                self.root.after(100, self._poll)
        except tk.TclError:
            pass

    def _handle(self, kind, payload):
        if kind == "log":
            self._append_log(payload, "info")
        elif kind == "log_ok":
            self._append_log(payload, "ok")
        elif kind == "log_err":
            self._append_log(payload, "err")
        elif kind == "status":
            self.status_var.set(payload)
        elif kind == "progress":
            done, total = payload
            self.progress.configure(maximum=total, value=done)
            self.count_var.set("%d / %d" % (done, total))
        elif kind == "done":
            self._finish_success(payload)
        elif kind == "cancelled":
            self._finish_cancelled()
        elif kind == "error":
            self._finish_error(payload)

    def _append_log(self, text, tag="info"):
        stamp = time.strftime("%H:%M:%S")
        self.log_text.configure(state="normal")
        self.log_text.insert("end", "[%s] %s\n" % (stamp, text), tag)
        self.log_text.see("end")
        self.log_text.configure(state="disabled")

    def _reset_buttons(self):
        self.running = False
        self.start_btn.configure(state="normal")
        self.cancel_btn.configure(state="disabled")

    def _finish_success(self, result):
        elapsed = time.time() - self.started_at
        self._reset_buttons()
        self.status_var.set("导出完成")
        self._append_log(
            "完成：共 %d 个版本，耗时 %.1f 秒，输出目录 %s"
            % (result["total"], elapsed, result["dest"]),
            "ok",
        )
        self.count_var.set("%d / %d" % (result["total"], result["total"]))
        messagebox.showinfo(
            APP_TITLE,
            "导出完成。\n\n版本数：%d\n输出目录：%s\n耗时：%.1f 秒"
            % (result["total"], result["dest"], elapsed),
        )

    def _finish_cancelled(self):
        self._reset_buttons()
        self.status_var.set("已取消")
        self._append_log("用户取消了导出，已生成的目录保留在磁盘上。", "err")

    def _finish_error(self, message):
        self._reset_buttons()
        self.status_var.set("导出失败")
        self._append_log(message, "err")
        messagebox.showerror(APP_TITLE, "导出失败：\n\n%s" % message)


def run_cli(args):
    """命令行模式（也用于自动化验证）。"""
    if not SVN_EXE:
        print("错误：未找到 svn 命令行，请安装 SVN 客户端并加入 PATH。", file=sys.stderr)
        return 2

    job = SvnJob()

    def emit(kind, payload=None):
        if kind in ("log", "log_ok", "log_err"):
            print(payload, flush=True)
        elif kind == "status":
            print(payload, flush=True)
        elif kind == "progress":
            done, total = payload
            if total:
                print("进度: %d/%d" % (done, total), flush=True)

    try:
        start = time.time()
        result = export_all(
            job, args.url, args.dest, args.username, args.password, args.insecure, emit
        )
    except KeyboardInterrupt:
        job.cancel()
        print("已取消。", file=sys.stderr)
        return 130
    except Cancelled:
        print("已取消。", file=sys.stderr)
        return 130
    except Exception as exc:
        print("错误：%s" % exc, file=sys.stderr)
        return 1

    print(
        "完成：共 %d 个版本，耗时 %.1f 秒，输出目录 %s"
        % (result["total"], time.time() - start, result["dest"]),
        flush=True,
    )
    return 0


def main():
    parser = argparse.ArgumentParser(description=APP_TITLE)
    parser.add_argument("--url", help="仓库或项目 URL")
    parser.add_argument("--dest", help="导出根目录（其下生成 Revision_1 … Revision_N）")
    parser.add_argument("--username", help="SVN 用户名（可选）")
    parser.add_argument("--password", help="SVN 密码（可选）")
    parser.add_argument("--insecure", action="store_true", help="忽略 HTTPS 证书错误")
    parser.add_argument("--gui", action="store_true", help="强制启动图形界面")
    args = parser.parse_args()

    if os.name == "nt":
        try:
            ctypes.windll.shcore.SetProcessDpiAwareness(1)
        except (AttributeError, OSError):
            pass

    detect_svn()

    if not args.gui and args.url and args.dest:
        return run_cli(args)

    root = tk.Tk()
    SvnExportApp(root)
    root.mainloop()
    return 0


if __name__ == "__main__":
    sys.exit(main())
