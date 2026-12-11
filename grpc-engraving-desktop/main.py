"""独立桌面入口，不启动服务端、不安装依赖、不修改原 Demo。"""
import sys

sys.dont_write_bytecode = True


def main():
    try:
        import tkinter as tk
        from tkinter import messagebox
    except ImportError:
        print("当前 Python 未提供 Tkinter，请使用带 Tcl/Tk 的 Python（建议原 Demo 的 .venv）。", file=sys.stderr)
        return 1
    root = tk.Tk()
    root.withdraw()
    app = None
    try:
        from app import DesktopApp
        app = DesktopApp(root)
        root.deiconify()
        root.mainloop()
        return 0
    except (Exception, SystemExit) as error:
        message = "桌面端启动失败：{}\n\n请使用 grpc-engraving-demo\\.venv\\Scripts\\python.exe 运行本目录 main.py。\n需要原 Demo 已有的 grpcio / protobuf 与生成的协议模块；本程序不会自动安装。".format(error)
        print(message, file=sys.stderr)
        messagebox.showerror("启动失败", message, parent=root)
        return 1
    finally:
        if app is not None and not app.closing:
            app.worker.close()
        try:
            root.destroy()
        except tk.TclError:
            pass


if __name__ == "__main__":
    raise SystemExit(main())
