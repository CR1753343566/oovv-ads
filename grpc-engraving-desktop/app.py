"""Tkinter 桌面界面；网络调用均交给后台 asyncio 线程。"""
from dataclasses import asdict
from datetime import datetime
import json
from pathlib import Path
import tkinter as tk
from tkinter import filedialog, messagebox, ttk
from tkinter.scrolledtext import ScrolledText
import uuid

from backend import Archive, ConnectionSettings, NetworkWorker, atomic_json, ensure_output_path
from demo_bridge import PROJECT_DIR, TERMINAL_STATES, json_format, message_json, pb
from request_model import (
    BASIC_FIELDS, CONFIG_FIELDS, TEST_FIELDS, TESTS, UNSET, TRUE, FALSE,
    curve_summary, default_request, form_values, from_form, load_curve, parse_request, read_text,
)


class ScrollForm(ttk.Frame):
    def __init__(self, master):
        super().__init__(master)
        canvas = tk.Canvas(self, highlightthickness=0)
        scrollbar = ttk.Scrollbar(self, orient="vertical", command=canvas.yview)
        canvas.configure(yscrollcommand=scrollbar.set)
        scrollbar.pack(side="right", fill="y")
        canvas.pack(side="left", fill="both", expand=True)
        self.body = ttk.Frame(canvas, padding=12)
        window = canvas.create_window((0, 0), window=self.body, anchor="nw")
        self.body.bind("<Configure>", lambda event: canvas.configure(scrollregion=canvas.bbox("all")))
        canvas.bind("<Configure>", lambda event: canvas.itemconfigure(window, width=event.width))


class DesktopApp:
    PAGE_SIZE = 200

    def __init__(self, root, worker=None, config_path=None):
        self.root = root
        self.worker = worker or NetworkWorker()
        self.config_path = config_path or PROJECT_DIR / "data" / "preferences.json"
        self.busy = False
        self.watching = False
        self.closing = False
        self.snapshot_document = None
        self.snapshot_target = ""
        self.snapshot_text = ""
        self.page = 0
        self.field_vars = {}
        self.connection_vars = {}
        self.locked_widgets = []
        self.buttons = {}
        self.history_paths = {}
        self.base_request = default_request()
        self.job_id = tk.StringVar(value=self.base_request.job_id)
        self.source = tk.StringVar(value="form")
        self.local_validation = tk.BooleanVar(value=True)
        self.debug_test = tk.StringVar(value="无")
        self.curve_name = tk.StringVar()
        self.curve_status = tk.StringVar()
        self.state_text = tk.StringVar(value="尚未通信。界面默认值来自原 Demo 示例；不代表设备实际参数。")
        self.result_summary = tk.StringVar(value="没有结果。")
        self.page_text = tk.StringVar(value="0 条蛙跳")
        self.monitor_id = ""
        self.root.title("雕刻解析 gRPC 桌面客户端 · API 1.2")
        width = min(1100, root.winfo_screenwidth() - 40)
        height = min(820, root.winfo_screenheight() - 80)
        root.geometry("{}x{}".format(width, height))
        root.minsize(880, 600)
        style = ttk.Style(root)
        if "vista" in style.theme_names():
            style.theme_use("vista")
        style.configure("TButton", padding=(8, 7))
        style.configure("TNotebook.Tab", padding=(12, 6))
        style.configure("Treeview", rowheight=25)
        self._build()
        self._set_form(self.base_request)
        self._replace_text(self.json_editor, message_json(self.base_request))
        self._load_preferences()
        try:
            self._refresh_history()
        except Exception as error:
            self._log("本机历史暂不可用，请检查连接配置：{}".format(error))
        self._update_buttons()
        root.protocol("WM_DELETE_WINDOW", self.close)
        root.report_callback_exception = self._callback_error
        root.after(80, self._poll)

    def _build(self):
        outer = ttk.Frame(self.root, padding=10)
        outer.pack(fill="both", expand=True)
        ttk.Label(outer, text="雕刻解析客户端  |  TLS 可选 · API 1.2", font=("Microsoft YaHei UI", 15, "bold")).pack(anchor="w")
        ttk.Label(outer, text="仅请求服务端解析，不控制 PLC / 激光。停止订阅 ≠ 取消作业；取消作业 ≠ 设备停机。").pack(anchor="w", pady=(2, 8))
        job = ttk.Frame(outer)
        job.pack(fill="x")
        ttk.Label(job, text="作业 ID").pack(side="left", padx=(0, 8))
        entry = ttk.Entry(job, textvariable=self.job_id, width=42)
        entry.pack(side="left", fill="x", expand=True)
        self.locked_widgets.append((entry, "normal"))
        self.new_id_button = ttk.Button(job, text="新 UUID", command=self._new_id)
        self.new_id_button.pack(side="left", padx=6)
        self.pending_button = ttk.Button(job, text="恢复本机上次 ID", command=lambda: self._guard(self._restore_pending))
        self.pending_button.pack(side="left")
        actions = ttk.Frame(outer)
        actions.pack(fill="x", pady=8)
        for action, title in (("info", "服务器信息"), ("submit", "仅提交"), ("submit_watch", "提交并订阅"),
                              ("get", "查询 ID"), ("current", "当前记录"), ("watch", "订阅 ID"),
                              ("stop", "停止订阅"), ("cancel", "取消作业")):
            button = ttk.Button(actions, text=title, command=lambda value=action: self._guard(lambda: self._action(value)))
            button.pack(side="left", padx=(0, 4))
            self.buttons[action] = button
        ttk.Label(outer, textvariable=self.state_text, wraplength=980, foreground="#805000").pack(anchor="w", fill="x", pady=(0, 8))
        self.tabs = ttk.Notebook(outer)
        self.tabs.pack(fill="both", expand=True)
        self.request_tab = ttk.Frame(self.tabs, padding=8)
        self.result_tab = ttk.Frame(self.tabs, padding=8)
        connection_tab = ScrollForm(self.tabs)
        history_tab = ttk.Frame(self.tabs, padding=8)
        help_tab = ttk.Frame(self.tabs, padding=8)
        for frame, title in ((self.request_tab, "请求参数"), (self.result_tab, "结果 / 日志"),
                             (connection_tab, "连接设置"), (history_tab, "本机历史"), (help_tab, "参数来源 / 使用说明")):
            self.tabs.add(frame, text=title)
        self._build_request()
        self._build_result()
        self._build_connection(connection_tab.body)
        self._build_history(history_tab)
        help_text = ScrolledText(help_tab, wrap="word", font=("Microsoft YaHei UI", 10))
        help_text.pack(fill="both", expand=True)
        self._replace_text(help_text, HELP_TEXT, readonly=True)

    def _build_request(self):
        line = ttk.Frame(self.request_tab)
        line.pack(fill="x")
        ttk.Label(line, text="提交数据来源：").pack(side="left")
        ttk.Radiobutton(line, text="表单", variable=self.source, value="form").pack(side="left")
        ttk.Radiobutton(line, text="原始 JSON", variable=self.source, value="json").pack(side="left", padx=8)
        ttk.Checkbutton(line, text="提交前业务校验（关闭仅用于负例测试）", variable=self.local_validation).pack(side="left", padx=12)
        toolbar = ttk.Frame(self.request_tab)
        toolbar.pack(fill="x", pady=8)
        for title, command in (("载入默认示例", self._load_default), ("导入请求 JSON", self._import_request),
                               ("导出当前请求", self._export_request), ("表单 → JSON", self._form_to_json),
                               ("JSON → 表单", self._json_to_form), ("校验 / 预览", self._preview)):
            ttk.Button(toolbar, text=title, command=lambda callback=command: self._guard(callback)).pack(side="left", padx=(0, 5))
        ttk.Label(self.request_tab, text="提交统一使用顶部作业 ID；不会自动生成第二个任务。JSON 与表单仅在点击同步按钮时互相覆盖。").pack(anchor="w", pady=(0, 6))
        self.request_tabs = ttk.Notebook(self.request_tab)
        self.request_tabs.pack(fill="both", expand=True)
        for title, fields in (("基础参数", BASIC_FIELDS), ("系统配置", CONFIG_FIELDS), ("调试测试", TEST_FIELDS)):
            frame = ScrollForm(self.request_tabs)
            self.request_tabs.add(frame, text=title)
            offset = 0
            if fields is TEST_FIELDS:
                ttk.Label(frame.body, text="debug_test（oneof）").grid(row=0, column=0, sticky="w", padx=6, pady=6)
                ttk.Combobox(frame.body, textvariable=self.debug_test, values=TESTS, state="readonly", width=34).grid(row=0, column=1, sticky="ew", padx=6)
                ttk.Label(frame.body, text="正式模式选“无”；测试需 DEBUG。OFFSET / DELAY 需双光。拖影无参数。\nDELAY 仍使用协议字段 start_mm / step_mm，实际延迟单位须与工艺端确认。", wraplength=750).grid(row=1, column=0, columnspan=2, sticky="w", padx=6, pady=10)
                offset = 2
            frame.body.columnconfigure(1, weight=1)
            for row, field in enumerate(fields, offset):
                var = tk.StringVar()
                self.field_vars[field.path] = var
                ttk.Label(frame.body, text=field.label).grid(row=row, column=0, sticky="w", padx=6, pady=7)
                if field.kind in ("enum", "optional_bool"):
                    choices = field.choices if field.kind == "enum" else (UNSET, TRUE, FALSE)
                    widget = ttk.Combobox(frame.body, textvariable=var, values=choices, state="readonly", width=43)
                else:
                    widget = ttk.Entry(frame.body, textvariable=var, width=43)
                widget.grid(row=row, column=1, sticky="ew", padx=6, pady=5)
        curve_tab = ttk.Frame(self.request_tabs, padding=14)
        self.request_tabs.add(curve_tab, text="曲线文件")
        ttk.Label(curve_tab, text="曲线名称").pack(anchor="w")
        ttk.Entry(curve_tab, textvariable=self.curve_name).pack(fill="x", pady=8)
        ttk.Button(curve_tab, text="导入曲线文件并计算 SHA-256", command=lambda: self._guard(self._import_curve)).pack(anchor="w")
        ttk.Label(curve_tab, textvariable=self.curve_status, wraplength=800).pack(anchor="w", pady=15)
        ttk.Label(curve_tab, text="这里上传的是文件原始字节；客户端不解析曲线工艺含义。默认曲线是占位文本，不是真实工艺曲线。\n导入曲线只更新表单；使用 JSON 提交时请先点击“表单 → JSON”。", wraplength=800).pack(anchor="w")
        json_tab = ttk.Frame(self.request_tabs)
        self.request_tabs.add(json_tab, text="原始请求 JSON")
        self.json_editor = ScrolledText(json_tab, wrap="none", undo=True, font=("Consolas", 10))
        self.json_editor.pack(fill="both", expand=True)

    def _build_result(self):
        ttk.Label(self.result_tab, textvariable=self.result_summary, wraplength=970, justify="left").pack(anchor="w", fill="x", pady=(0, 8))
        row = ttk.Frame(self.result_tab)
        row.pack(fill="x", pady=(0, 6))
        ttk.Button(row, text="导出完整快照", command=lambda: self._guard(self._export_snapshot)).pack(side="left")
        ttk.Label(row, text="终态自动保存；单次查询不是持续实时监控。", padding=(12, 0)).pack(side="left")
        notebook = ttk.Notebook(self.result_tab)
        notebook.pack(fill="both", expand=True)
        leaps_tab = ttk.Frame(notebook, padding=6)
        notebook.add(leaps_tab, text="累计蛙跳")
        pager = ttk.Frame(leaps_tab)
        pager.pack(fill="x")
        ttk.Button(pager, text="上一页", command=lambda: self._change_page(-1)).pack(side="left")
        ttk.Label(pager, textvariable=self.page_text, padding=(12, 0)).pack(side="left")
        ttk.Button(pager, text="下一页", command=lambda: self._change_page(1)).pack(side="left")
        table = ttk.Frame(leaps_tab)
        table.pack(fill="both", expand=True, pady=6)
        self.leap_table = ttk.Treeview(table, columns=("index", "start", "end", "count"), show="headings")
        for name, title in (("index", "序号"), ("start", "start_col（含）"), ("end", "end_col（含）"), ("count", "列数")):
            self.leap_table.heading(name, text=title)
            self.leap_table.column(name, width=120, anchor="center")
        bar = ttk.Scrollbar(table, command=self.leap_table.yview)
        self.leap_table.configure(yscrollcommand=bar.set)
        bar.pack(side="right", fill="y")
        self.leap_table.pack(fill="both", expand=True)
        for attr, title in (("snapshot_view", "完整快照 JSON"), ("reply_view", "提交 / 取消响应"),
                            ("server_view", "服务器信息"), ("log_view", "运行日志")):
            frame = ttk.Frame(notebook)
            notebook.add(frame, text=title)
            widget = ScrolledText(frame, wrap="word", font=("Consolas", 10), state="disabled")
            widget.pack(fill="both", expand=True)
            setattr(self, attr, widget)

    def _build_connection(self, frame):
        defaults = asdict(ConnectionSettings())
        frame.columnconfigure(1, weight=1)
        labels = {"target": "服务端 host:port", "ca_cert": "受信任 CA 证书", "client_cert": "客户端证书",
                  "client_key": "客户端私钥文件", "timeout": "单次 RPC 超时 / 秒", "idle_timeout": "流静默超时 / 秒",
                  "reconnect_attempts": "订阅恢复次数 / 0～20", "result_dir": "本机归档目录"}
        for row, (key, label) in enumerate(labels.items()):
            var = tk.StringVar(value=str(defaults[key]))
            self.connection_vars[key] = var
            ttk.Label(frame, text=label).grid(row=row, column=0, sticky="w", padx=5, pady=9)
            entry = ttk.Entry(frame, textvariable=var, width=58)
            entry.grid(row=row, column=1, sticky="ew", padx=5)
            self.locked_widgets.append((entry, "normal"))
            if key in ("ca_cert", "client_cert", "client_key", "result_dir"):
                button = ttk.Button(frame, text="浏览", command=lambda name=key: self._browse_connection(name))
                button.grid(row=row, column=2)
                self.locked_widgets.append((button, "normal"))
        tls_var = tk.BooleanVar(value=True)
        self.connection_vars["tls"] = tls_var
        tls_check = ttk.Checkbutton(frame, text="启用 TLS（双向证书认证；取消勾选为明文，仅用于调试，忽略证书路径）", variable=tls_var)
        tls_check.grid(row=8, column=0, columnspan=3, sticky="w", pady=8)
        self.locked_widgets.append((tls_check, "normal"))
        var = tk.BooleanVar(value=False)
        self.connection_vars["without_client_certificate"] = var
        check = ttk.Checkbutton(frame, text="TLS 负例：不携带客户端证书（正常服务端应拒绝；仍校验服务器证书）", variable=var)
        check.grid(row=9, column=0, columnspan=3, sticky="w", pady=8)
        self.locked_widgets.append((check, "normal"))
        ttk.Button(frame, text="保存连接偏好（只保存路径，不保存密钥内容）", command=lambda: self._guard(self._save_preferences)).grid(row=10, column=0, columnspan=3, sticky="w", pady=8)
        ttk.Label(frame, text="订阅 / RPC 期间锁定地址、证书及作业 ID，防止操作发往不同服务器。\n没有全程流 deadline；只有静默超时，超时后 GetJob 兜底并按原 ID 重订阅。\nTLS 模式不绕过服务器身份校验；明文模式无加密和身份验证，两端模式必须一致。", wraplength=800).grid(row=11, column=0, columnspan=3, sticky="w", pady=12)

    def _build_history(self, frame):
        toolbar = ttk.Frame(frame)
        toolbar.pack(fill="x")
        for title, callback in (("刷新", self._refresh_history), ("打开所选记录", self._open_history),
                                ("恢复未确认 ID", self._restore_pending)):
            ttk.Button(toolbar, text=title, command=lambda fn=callback: self._guard(fn)).pack(side="left", padx=(0, 6))
        ttk.Label(frame, text="仅显示当前连接地址的本地请求 / 终态，最近 300 份。打开记录不向服务器发送任何请求。", wraplength=900).pack(anchor="w", pady=8)
        self.history_table = ttk.Treeview(frame, columns=("time", "kind", "id"), show="headings")
        for name, label, width in (("time", "本机修改时间", 160), ("kind", "类型", 90), ("id", "作业 ID", 420)):
            self.history_table.heading(name, text=label)
            self.history_table.column(name, width=width)
        self.history_table.pack(fill="both", expand=True)
        self.history_table.bind("<Double-1>", lambda event: self._guard(self._open_history))

    def _settings(self):
        values = {key: var.get() for key, var in self.connection_vars.items()}
        values["timeout"] = float(values["timeout"])
        values["idle_timeout"] = float(values["idle_timeout"])
        values["reconnect_attempts"] = int(values["reconnect_attempts"])
        settings = ConnectionSettings(**values)
        settings.validate()
        return settings

    def _idle_required(self):
        if self.busy or self.watching:
            raise ValueError("请等待当前 RPC 完成并停止本机订阅，再切换作业或导入记录。")

    def _set_form(self, request):
        self.base_request = request
        values = form_values(request)
        for key, var in self.field_vars.items():
            var.set(values[key])
        self.debug_test.set(values["debug_test"])
        self.curve_name.set(request.params.curve.name)
        self.curve_status.set(curve_summary(request))

    def _form_request(self, validate):
        values = {key: var.get() for key, var in self.field_vars.items()}
        values["debug_test"] = self.debug_test.get()
        request = from_form(self.base_request, values, self.job_id.get())
        request.params.curve.name = self.curve_name.get().strip()
        return parse_request(message_json(request), validate=validate)

    def _json_request(self, validate):
        document = json.loads(self.json_editor.get("1.0", "end-1c"))
        if not isinstance(document, dict):
            raise ValueError("请求必须是 JSON 对象。")
        if not self.job_id.get().strip():
            raise ValueError("请填写作业 ID，或点击“新 UUID”。")
        document.pop("jobId", None)
        document["job_id"] = self.job_id.get().strip()
        return parse_request(json.dumps(document), validate=validate)

    def _request(self, validate=None):
        if validate is None:
            validate = self.local_validation.get()
        return self._json_request(validate) if self.source.get() == "json" else self._form_request(validate)

    def _new_id(self):
        self._idle_required()
        self.job_id.set(str(uuid.uuid4()))
        self.state_text.set("已生成新 UUID，仅修改本机草稿，尚未提交。")

    def _load_default(self):
        self._idle_required()
        if not messagebox.askyesno("载入示例", "用默认示例替换当前表单和 JSON 草稿，并生成新 UUID？", parent=self.root):
            return
        self._load_request(default_request())

    def _load_request(self, request):
        self.job_id.set(request.job_id)
        self._set_form(request)
        self._replace_text(self.json_editor, message_json(request))
        self.source.set("form")
        self.state_text.set("已载入本机草稿，尚未提交。")

    def _import_request(self):
        self._idle_required()
        path = filedialog.askopenfilename(title="导入 SubmitJobRequest JSON", filetypes=[("JSON", "*.json"), ("所有文件", "*.*")], parent=self.root)
        if path:
            request = parse_request(read_text(path), validate=False)
            if messagebox.askyesno("替换草稿", "导入会替换当前表单、JSON 和作业 ID，继续？", parent=self.root):
                self._load_request(request)
                # 未通过业务校验的 JSON 仍可保留原始结构用于负例测试。
                self.source.set("json")

    def _export_request(self):
        request = self._request(validate=False)
        self._save_json_dialog(json.loads(message_json(request)), request.job_id + ".json")

    def _form_to_json(self):
        request = self._form_request(validate=False)
        if messagebox.askyesno("覆盖 JSON 草稿", "用当前表单覆盖 JSON 编辑器内容？", parent=self.root):
            self._replace_text(self.json_editor, message_json(request))
            self.source.set("json")

    def _json_to_form(self):
        request = self._json_request(validate=False)
        if messagebox.askyesno("覆盖表单草稿", "用 JSON 内容覆盖表单及曲线？", parent=self.root):
            self._set_form(request)
            self.source.set("form")

    def _import_curve(self):
        path = filedialog.askopenfilename(title="选择曲线原始文件", parent=self.root)
        if path:
            self.base_request = load_curve(self.base_request, path)
            self.curve_name.set(self.base_request.params.curve.name)
            self.curve_status.set(curve_summary(self.base_request))

    def _preview(self):
        request = self._request(validate=True)
        self._preview_window(request, confirm=False)

    def _preview_window(self, request, confirm):
        window = tk.Toplevel(self.root)
        window.title("确认冻结请求" if confirm else "请求校验通过")
        window.geometry("820x600")
        window.transient(self.root)
        accepted = [False]
        ttk.Label(window, text="job_id：{}\n消息：{} bytes | 来源：{} | 业务校验：{}\n服务器：{}\n此操作只提交解析任务，不启动 PLC / 激光。".format(
            request.job_id, request.ByteSize(), self.source.get(), self.local_validation.get(),
            self._settings().target + ("（mTLS）" if self._settings().tls else "（明文，无加密 / 身份验证）")), padding=12).pack(anchor="w")
        text = ScrolledText(window, wrap="word", font=("Consolas", 10))
        text.pack(fill="both", expand=True, padx=12)
        self._replace_text(text, message_json(request), readonly=True)
        row = ttk.Frame(window, padding=12)
        row.pack(fill="x")
        def accept():
            accepted[0] = True
            window.destroy()
        if confirm:
            ttk.Button(row, text="确认提交一次", command=accept).pack(side="right")
        ttk.Button(row, text="返回", command=window.destroy).pack(side="right", padx=8)
        window.grab_set()
        self.root.wait_window(window)
        return accepted[0]

    def _action(self, action):
        if action == "stop":
            self.worker.stop_monitor()
            return
        if self.busy:
            return
        settings = self._settings()
        request = None
        if action.startswith("submit"):
            self._idle_required()
            request = self._request()
            if not self._preview_window(request, confirm=True):
                return
        if action == "cancel":
            if not messagebox.askyesno("取消解析作业", "向 {} 请求取消作业 {}？\n这不会向 PLC 发送停机指令。".format(settings.target, self.job_id.get()), parent=self.root):
                return
        self.busy = True
        self.state_text.set("正在执行 {}，等待服务端确认……".format(action))
        self._update_buttons()
        self.worker.dispatch("submit" if action == "submit_watch" else action, settings,
                             job_id=self.job_id.get().strip(), request=request,
                             auto_watch=action == "submit_watch", validate=self.local_validation.get())
        self.tabs.select(self.result_tab)

    def _browse_connection(self, name):
        if name == "result_dir":
            path = filedialog.askdirectory(parent=self.root)
        else:
            path = filedialog.askopenfilename(parent=self.root)
        if path:
            self.connection_vars[name].set(path)

    def _load_preferences(self):
        if not Path(self.config_path).exists():
            return
        try:
            values = json.loads(read_text(self.config_path))
            for key, value in values.items():
                if key in self.connection_vars and key != "without_client_certificate":
                    self.connection_vars[key].set(value)
        except Exception as error:
            self._log("连接偏好读取失败，使用默认值：{}".format(error))

    def _save_preferences(self):
        atomic_json(self.config_path, asdict(self._settings()))
        self._log("已保存连接路径与超时配置；没有保存证书或私钥内容。TLS 负例开关重启后自动关闭。")

    def _restore_pending(self):
        self._idle_required()
        pending = Archive(self._settings()).pending()
        if not pending:
            raise ValueError("当前服务端没有本机提交记录。")
        self.job_id.set(pending["job_id"])
        self.state_text.set("恢复本机 ID {}。请查询 / 订阅确认远端状态；不会自动提交。".format(pending["job_id"]))

    def _refresh_history(self):
        root = Archive(self._settings()).root
        paths = sorted(list(root.glob("*.request.json")) + list(root.glob("*.snapshot.json")),
                       key=lambda path: path.stat().st_mtime, reverse=True)[:300]
        self.history_table.delete(*self.history_table.get_children())
        self.history_paths.clear()
        for index, path in enumerate(paths):
            identifier = str(index)
            self.history_paths[identifier] = path
            self.history_table.insert("", "end", iid=identifier, values=(
                datetime.fromtimestamp(path.stat().st_mtime).strftime("%Y-%m-%d %H:%M:%S"),
                "请求" if ".request." in path.name else "终态", path.name.split(".")[0]))

    def _open_history(self):
        self._idle_required()
        selected = self.history_table.selection()
        if not selected:
            return
        path = self.history_paths[selected[0]]
        if path.stat().st_size > 16 * 1024 * 1024:
            raise ValueError("本地记录异常：超过 16 MiB。")
        document = json.loads(path.read_text(encoding="utf-8"))
        if document["target"] != self._settings().target:
            raise ValueError("此记录与当前服务端地址不匹配，请刷新历史列表。")
        if "request" in document:
            request = parse_request(json.dumps(document["request"]), validate=False)
            if messagebox.askyesno("打开历史请求", "替换当前草稿和 ID？不会提交。", parent=self.root):
                self._load_request(request)
                self.source.set("json")
                self.tabs.select(self.request_tab)
        else:
            self.snapshot_document = None
            self._show_snapshot(json.dumps(document["snapshot"], ensure_ascii=False, indent=2), document["target"], "本机历史（非实时）")
            self.state_text.set("正在查看本机历史，不代表当前服务器状态。")
            self.tabs.select(self.result_tab)

    def _save_json_dialog(self, document, filename):
        path = filedialog.asksaveasfilename(parent=self.root, initialfile=filename, defaultextension=".json", filetypes=[("JSON", "*.json")], confirmoverwrite=True)
        if path:
            atomic_json(path, document)
            self._log("已导出：" + str(ensure_output_path(path)))

    def _export_snapshot(self):
        if not self.snapshot_document:
            raise ValueError("还没有快照。")
        self._save_json_dialog({"target": self.snapshot_target, "snapshot": self.snapshot_document},
                              self.snapshot_document["job_id"] + ".snapshot.json")

    def _show_snapshot(self, text, target, source):
        document = json.loads(text)
        previous = self.snapshot_document
        same_job = previous and previous.get("job_id") == document["job_id"] and self.snapshot_target == target
        if same_job and int(document["revision"]) < int(previous["revision"]):
            return
        changed = not same_job or document != previous
        self.snapshot_document = document
        self.snapshot_target = target
        self.snapshot_text = text
        self.job_id.set(document["job_id"])
        initial = document.get("initial_result", {})
        self.result_summary.set("{} | ID：{}\n状态：{} | 进度：{} | revision：{} | 已确认列：{}\n初始参数：{}\n{} · {} · {}".format(
            target, document["job_id"], document.get("state", "未知"),
            str(document["progress_percent"]) + "%" if "progress_percent" in document else "未提供",
            document.get("revision", "未知"), document.get("parsed_through_col", "未提供"),
            json.dumps(initial, ensure_ascii=False) if initial else "尚未发布",
            source, datetime.now().strftime("%H:%M:%S"), document.get("job_error", "")))
        self.state_text.set("已收到 {} 的完整快照；{}".format(source, "正在订阅。" if self.watching else "单次 / 历史结果，非持续实时状态。"))
        if changed:
            if not same_job:
                self.page = 0
            self._replace_text(self.snapshot_view, text, readonly=True)
            self._render_leaps()

    def _render_leaps(self):
        leaps = (self.snapshot_document or {}).get("leaps", [])
        pages = max(1, (len(leaps) + self.PAGE_SIZE - 1) // self.PAGE_SIZE)
        self.page = max(0, min(self.page, pages - 1))
        self.page_text.set("共 {} 条 · {}/{} 页 · 每页 {} 条（导出保留全部）".format(len(leaps), self.page + 1, pages, self.PAGE_SIZE))
        self.leap_table.delete(*self.leap_table.get_children())
        begin = self.page * self.PAGE_SIZE
        for index, leap in enumerate(leaps[begin:begin + self.PAGE_SIZE], begin + 1):
            start, end = leap.get("start_col", 0), leap.get("end_col", 0)
            self.leap_table.insert("", "end", values=(index, start, end, end - start + 1))

    def _change_page(self, delta):
        self.page += delta
        self._render_leaps()

    def _update_buttons(self):
        for action, button in self.buttons.items():
            enabled = not self.busy and (not self.watching or action in ("cancel", "info"))
            if action == "stop":
                enabled = self.watching
            button.configure(state="normal" if enabled else "disabled")
        locked = self.busy or self.watching
        for widget, normal_state in self.locked_widgets:
            widget.configure(state="disabled" if locked else normal_state)
        for button in (self.new_id_button, self.pending_button):
            button.configure(state="disabled" if locked else "normal")

    def _poll(self):
        events, dropped = self.worker.mailbox.drain()
        if dropped:
            self._log("界面日志过多，省略 {} 条较早消息；作业完整结果未截断。".format(dropped))
        for event in events:
            kind = event["kind"]
            if kind == "snapshot":
                self._show_snapshot(event["json"], event["target"], event["event_type"])
            elif kind == "server_info":
                self._replace_text(self.server_view, event["target"] + "\n" + event["json"], readonly=True)
            elif kind == "reply":
                self._replace_text(self.reply_view, event["action"] + "\n" + event["json"], readonly=True)
            elif kind == "monitor_started":
                self.watching = True
                self.monitor_id = event["job_id"]
                self._log("开始订阅：" + self.monitor_id)
            elif kind == "monitor_done":
                self.watching = False
                self.state_text.set("订阅已结束；显示最后接收的快照，不再实时更新。")
            elif kind == "operation_done":
                self.busy = False
                if self.state_text.get().startswith("正在执行"):
                    self.state_text.set("{} 操作完成；详细响应见结果页。".format(event["action"]))
            elif kind == "submitted_id":
                self.job_id.set(event["job_id"])
            elif kind in ("error", "uncertain"):
                self.state_text.set("通信 / 操作未确认：{}。当前远端状态未知。".format(event["message"]))
                self.result_summary.set("当前远端状态未知。下方仅保留上次接收的内容供排查，不代表实时状态。")
                self._log(event["message"])
            elif kind == "log":
                self._log(event["message"])
            elif kind == "archive_changed":
                try:
                    self._refresh_history()
                except Exception as error:
                    self._log("历史刷新失败：" + str(error))
        self._update_buttons()
        if not self.closing:
            self.root.after(80, self._poll)

    @staticmethod
    def _replace_text(widget, text, readonly=False):
        widget.configure(state="normal")
        widget.delete("1.0", "end")
        widget.insert("1.0", text)
        if readonly:
            widget.configure(state="disabled")

    def _log(self, message):
        self.log_view.configure(state="normal")
        self.log_view.insert("end", "[{}] {}\n".format(datetime.now().strftime("%H:%M:%S"), message))
        lines = int(self.log_view.index("end-1c").split(".")[0])
        if lines > 1000:
            self.log_view.delete("1.0", "{}.0".format(lines - 1000))
        self.log_view.see("end")
        self.log_view.configure(state="disabled")

    def _guard(self, callback):
        try:
            return callback()
        except Exception as error:
            self._log(str(error))
            messagebox.showerror("操作未完成", str(error), parent=self.root)
            return None

    def _callback_error(self, exception, value, traceback):
        self._log("界面错误：{}：{}".format(exception.__name__, value))
        messagebox.showerror("界面错误", str(value), parent=self.root)

    def close(self):
        if self.closing:
            return
        if (self.busy or self.watching) and not messagebox.askyesno("退出客户端", "退出只关闭本机通信，不取消远端作业。\n未确认提交可用本机记录中的原 ID 恢复。确定退出？", parent=self.root):
            return
        self.closing = True
        self.worker.close()
        self.root.destroy()


HELP_TEXT = """一、参数究竟从哪里来

原命令行客户端默认读取 grpc-engraving-demo/examples/request.json，然后用命令行参数覆盖模式、激光、文件名等；缺少 job_id 时生成 UUID。新桌面端启动也载入这一份样例，但编辑内容只留在新程序里，不会修改它。

输入：类型、模式、DPI、直径、面长、起点、转速、扫描方式、曲线及系统配置，由你在表单或 JSON 中填写。image_name 是服务端固定数据目录中的文件名，不是本机图像路径；本客户端不上传图像文件。curve.content 才是随请求发送的曲线文件原始字节。

服务端计算：advance_mm = 25.4 / dpi_x；line_speed_mps = π × roller_diameter_mm × speed_rpm / 60000。

模拟数据：当前 Python Demo 的图像宽高、总列数、columns_laser1、offset_columns、蛙跳列表来自 server_files/demo.mock.json。它不解析真实雕刻文件；offset_columns 不是由 offset_mm 实际计算出来的。进度及 READY/SUCCEEDED 是模拟解析进度，绝不代表设备运动完成。

二、最短使用路径

1. 先按原 Demo 文档启动服务端。本程序不自动启动服务端或生成证书。
2. 在“连接设置”选择 host:port 和 TLS 模式。服务端默认 mTLS，需选择正确 CA、客户端证书和私钥；服务端用 --tls false 启动时，取消勾选“启用 TLS”，不需要证书。
3. 点击“服务器信息”，检查连接与 API 1.2。明文模式没有加密及身份验证，仅用于调试。
4. 在“请求参数”修改默认示例。正式模式选“无”测试；调试选择 DEBUG；OFFSET/DELAY 必须双光。双光 offset_mm 必须显式填写。
5. 选择表单或 JSON 来源，点击“校验 / 预览”，再“提交并订阅”。确认弹窗显示实际冻结请求；只提交一次。
6. 查看完整快照、初始参数、累计蛙跳和日志。终态自动保存到新目录 data/results；也可手动导出完整快照。

三、完整客户端操作

服务器信息 = GetServerInfo
仅提交 / 提交并订阅 = SubmitJob（后者继续 WatchJob）
查询 ID = GetJob
当前记录 = GetCurrentJob（服务端仅保留最近一条）
订阅 ID = WatchJob；首条是完整快照，更新和心跳也带完整快照
取消作业 = CancelJob，并立即 GetJob 核查；若仍处理中，继续订阅/查询确认
停止订阅 = 只停止本机 WatchJob，不调用 CancelJob

四、数据编辑约定

顶部 job_id 是提交、查询、取消与订阅使用的 ID，提交时覆盖原始 JSON 中的 ID。
表单和 JSON 不自动互相覆盖，使用两个同步按钮明确切换。新 UUID 不自动提交；同 ID 的新参数会被服务端忽略，因此本机禁止同 ID 改参数重交。
optional 布尔有“未设置 / true / false”三种值；optional 数值留空与填写 0 不同。
曲线导入计算 SHA-256，不校验曲线工艺含义。默认曲线仅为占位文本。
关闭业务校验可测试服务端参数错误；UUID、消息容量及 JSON 语法仍会校验。TLS 负例开关只省略客户端证书，不关闭服务器验证。

五、掉线与恢复

断流后原客户端逻辑按原 ID GetJob 兜底，并有限次数重订阅，不自动提交新任务。失联时页面显示未知，旧 JSON 仅供排查。
提交前先原子保存完整请求和 ID；响应未知时只查询原 ID。重启后点击“恢复本机上次 ID”，再查询/订阅。未确认的任务会阻止换 ID 提交新任务。
若服务端重启丢失记录，JOB_NOT_FOUND 不能证明旧任务从未执行；本程序不会自动清除这项未确认记录，需要由操作人员核对真实状态后处理本机 pending.json。
服务端接受新任务会替换上条记录，桌面端提交前会先保存上条终态；保存失败则不提交。
本机历史不是实时状态。切换服务器前应停止订阅；记录按 host:port 隔离，同一服务器不同地址别名不会自动合并。

六、边界

这是独立的协议测试 / 解析客户端，不是生产控制软件。没有 ADS、PLC 写入、激光使能、实时控制或安全联锁。所有安全联锁留在设备端。
"""
