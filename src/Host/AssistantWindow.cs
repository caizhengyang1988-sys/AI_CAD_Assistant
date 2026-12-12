using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CadAssistant
{
    internal sealed class AssistantWindow : Form
    {
        private readonly WebView2 view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.White };
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
        private readonly SettingsController settings;
        private readonly ChatController chat;
        private readonly string dataRoot;
        private int frame;
        private bool showingDialog;
        private const int HitTest = 0x84, LeftButtonDown = 0xA1, Caption = 2;

        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int prop, ref int v, int size);
        [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins m);
        [StructLayout(LayoutKind.Sequential)]
        private struct Margins { public int Left, Right, Top, Bottom; }

        internal AssistantWindow() : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AI_CAD_Assistant")) { }

        // Tests supply an isolated profile without touching the user's API settings.
        internal AssistantWindow(string root)
        {
            Text = "AI 建模助手";
            dataRoot = root;
            settings = new SettingsController(this, Reply, dataRoot);
            chat = new ChatController(dataRoot, Reply);
            FormClosed += (_, __) => { chat.Dispose(); settings.Dispose(); };
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            TopMost = true;
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Color.White;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Controls.Add(view);
            DpiChanged += (_, e) => UpdateFrame(e.DeviceDpiNew);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var options = base.CreateParams;
                options.Style |= 0x20000; // WS_MINIMIZEBOX for taskbar minimize/restore
                return options;
            }
        }

        private void UpdateFrame(int dpi)
        {
            frame = Math.Max(4, 4 * dpi / 96);
            Padding = new Padding(frame);
            var work = Screen.FromHandle(Handle).WorkingArea;
            MinimumSize = new Size(Math.Min(360 * dpi / 96, work.Width), Math.Min(460 * dpi / 96, work.Height));
            MaximumSize = work.Size;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            UpdateFrame(DeviceDpi);
            var work = Screen.FromHandle(Handle).WorkingArea;
            int gap = 20 * DeviceDpi / 96;
            Width = Math.Min(556 * DeviceDpi / 96, work.Width - 2 * gap);
            Height = Math.Min(823 * DeviceDpi / 96, work.Height - 2 * gap);
            Location = new Point(work.Right - Width - gap, work.Bottom - Height - gap);
            int rounded = 2;
            DwmSetWindowAttribute(Handle, 33, ref rounded, sizeof(int));
            var margins = new Margins { Left = 1, Right = 1, Top = 1, Bottom = 1 };
            DwmExtendFrameIntoClientArea(Handle, ref margins);
        }

        // The WebView fills the interior. The four outer edges use Win32 resizing.
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == HitTest && WindowState == FormWindowState.Normal && frame > 0)
            {
                var p = PointToClient(new Point(unchecked((int)m.LParam.ToInt64())));
                bool left = p.X < frame, right = p.X >= ClientSize.Width - frame;
                bool top = p.Y < frame, bottom = p.Y >= ClientSize.Height - frame;
                int hit = top ? (left ? 13 : right ? 14 : 12) :
                    bottom ? (left ? 16 : right ? 17 : 15) : left ? 10 : right ? 11 : 0;
                if (hit != 0) { m.Result = (IntPtr)hit; return; }
            }
            base.WndProc(ref m);
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                var profile = Path.Combine(dataRoot, "WebView2");
                var env = await CoreWebView2Environment.CreateAsync(null, profile);
                if (IsDisposed) return;
                await view.EnsureCoreWebView2Async(env);
                if (IsDisposed) return;
                var core = view.CoreWebView2;
                LocalPage.Configure(core, env);
                core.WebMessageReceived += OnMessage;
                core.Navigate(LocalPage.Url);
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                MessageBox.Show(this, "界面初始化失败。请检查 Microsoft Edge WebView2 运行时和程序包中的 DLL 文件。\n\n" +
                    ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                Close();
            }
        }

        private sealed class Command
        {
            public string action { get; set; }
            public string value { get; set; }
        }

        private void Reply(string type, object value)
        {
            if (!IsDisposed) view.CoreWebView2.PostWebMessageAsJson(serializer.Serialize(new { type, value }));
        }

        private void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (e.Source != LocalPage.Url || IsDisposed) return;
            Command cmd;
            try { cmd = serializer.Deserialize<Command>(e.WebMessageAsJson); }
            catch (Exception) { Reply("error", "无效的窗口请求。"); return; }
            if (cmd == null) return;
            // Defer modal UI until the WebView2 event handler has unwound.
            BeginInvoke(new Action(() => Dispatch(cmd)));
        }

        private void Dispatch(Command cmd)
        {
            if (IsDisposed || showingDialog) return;
            try
            {
                switch (cmd.action)
                {
                    case "drag":
                        if (Control.MouseButtons != MouseButtons.Left) return;
                        ReleaseCapture();
                        SendMessage(Handle, LeftButtonDown, (IntPtr)Caption, IntPtr.Zero);
                        break;
                    case "minimize": WindowState = FormWindowState.Minimized; break;
                    case "close": Close(); break;
                    case "pin": TopMost = !TopMost; Reply("pin", TopMost); break;
                    case "ready": Reply("pin", TopMost); break;
                    case "chat": chat.Receive(cmd.value); break;
                    case "cancelChat": chat.Cancel(cmd.value); break;
                    case "dsh": settings.ReceiveDsh(cmd.value); break;
                    case "settings": settings.Receive(cmd.value); break;
                    case "pick":
                        showingDialog = true;
                        Reply("files", FileDialogs.Pick(this, cmd.value == "cad"));
                        break;
                    case "export":
                        showingDialog = true;
                        Reply("saved", FileDialogs.SaveTranscript(this, cmd.value));
                        break;
                    case "copy":
                        if (!string.IsNullOrEmpty(cmd.value)) Clipboard.SetText(cmd.value);
                        Reply("copied", true);
                        break;
                }
            }
            catch (Exception ex) { Reply("error", ex.Message); }
            finally { showingDialog = false; }
        }
    }
}
