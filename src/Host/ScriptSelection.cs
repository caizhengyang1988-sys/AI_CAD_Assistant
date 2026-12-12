using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CadAssistant
{
    // One native file selection, independent of the saved macro configuration.
    // Only an opaque ticket and a display name cross the WebView boundary.
    internal sealed class ScriptSelection
    {
        private readonly string original;
        private readonly bool text;
        private readonly byte[] fingerprint;
        internal readonly string Ticket = Guid.NewGuid().ToString("N");
        internal string Name => Path.GetFileName(original);

        internal ScriptSelection(string path)
        {
            var extension = Path.GetExtension(path);
            text = string.Equals(extension, ".swb", StringComparison.OrdinalIgnoreCase);
            if (!text && !string.Equals(extension, ".swp", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请选择 SOLIDWORKS 脚本（.swb）或 VBA 宏工程（.swp）。");
            original = Path.GetFullPath(path);
            fingerprint = Digest(original);
        }

        private static byte[] Digest(string path)
        {
            using (var file = File.OpenRead(path))
            using (var hash = SHA256.Create())
            {
                if (file.Length == 0) throw new InvalidOperationException("脚本文件为空。");
                return hash.ComputeHash(file);
            }
        }

        internal static ScriptSelection Pick(Form owner)
        {
            string samples = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "examples");
            using (var picker = new OpenFileDialog {
                Title = "运行SOLIDWORKS脚本",
                Filter = "SOLIDWORKS 脚本 (*.swb;*.swp)|*.swb;*.swp|SWBasic 文本脚本 (*.swb)|*.swb|VBA 宏工程 (*.swp)|*.swp",
                InitialDirectory = Directory.Exists(samples) ? samples : "",
                CheckFileExists = true, Multiselect = false, RestoreDirectory = true
            })
                return picker.ShowDialog(owner) == DialogResult.OK ? new ScriptSelection(picker.FileName) : null;
        }

        private static string SelectEntry(Form owner, string[] choices)
        {
            if (choices.Length == 1) return choices[0];
            var main = choices.Where(x => x.EndsWith(".main", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (main.Length == 1) return main[0];
            if (choices.Length == 0)
                throw new InvalidOperationException("未读到无参数入口。请在左下角的 VBA 配置中浏览 .swp 文件，填写实际模块名和过程名后运行。");
            using (var form = new Form {
                Text = "选择脚本入口", FormBorderStyle = FormBorderStyle.FixedDialog,
                ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false,
                Font = SystemFonts.MessageBoxFont, StartPosition = FormStartPosition.CenterParent,
                AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96,96),
                ClientSize = new Size(410,122)
            })
            {
                var entries = new ComboBox { Left = 16, Top = 16, Width = 378, DropDownStyle = ComboBoxStyle.DropDownList };
                entries.Items.AddRange(choices);
                var cancel = new Button { Left = 304, Top = 72, Width = 90, Height = 32, Text = "取消", DialogResult = DialogResult.Cancel };
                var ok = new Button { Left = 206, Top = 72, Width = 90, Height = 32, Text = "确定", Enabled = false, DialogResult = DialogResult.OK };
                entries.SelectedIndexChanged += (_, __) => ok.Enabled = entries.SelectedIndex >= 0;
                form.Controls.AddRange(new Control[] { entries, ok, cancel });
                form.AcceptButton = ok;
                form.CancelButton = cancel;
                return form.ShowDialog(owner) == DialogResult.OK ? (string)entries.SelectedItem : null;
            }
        }

        internal async Task<object> Run(SolidWorksBridge sw, Form owner, Func<string,string,int,bool> authorize)
        {
            int pid = sw.Pid;
            if (pid <= 0) throw new InvalidOperationException("请先连接 SOLIDWORKS。");
            string folder = null, target = original;
            try
            {
                // SWBasic can create a same-name .swp during conversion. Isolate
                // that side effect from the user's originals and any sibling file.
                if (text)
                {
                    string temp = Path.Combine(Path.GetTempPath(), "CadScript-" + Guid.NewGuid().ToString("N"));
                    target = Path.Combine(temp, Name);
                    Directory.CreateDirectory(temp);
                    File.Copy(original, target);
                    folder = temp;
                }
                if (!fingerprint.SequenceEqual(Digest(target)))
                    throw new InvalidOperationException("脚本自选择后已更改，请重新选择。");

                string[] methods = await sw.Entries(target);
                var entries = methods.Where(x => x.Split('.').Length == 2 && x.All(c => !char.IsControl(c)))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                // Some releases report no module for plain SWBasic. Request
                // only Sub main in that case. Never try a second execution.
                string entry = text && entries.Length == 0 ? ".main" : SelectEntry(owner, entries);
                if (entry == null) return new { ran = false };
                var parts = entry.Split('.');
                var macro = new MacroConfig { path = target, module = parts[0], procedure = parts[1], unload = true };
                macro.ValidateForRun();
                var display = entry.TrimStart('.');
                if (!fingerprint.SequenceEqual(Digest(target)))
                    throw new InvalidOperationException("脚本已更改，请重新选择。");
                if (!authorize(original,display,pid)) return new { ran = false };
                if (!fingerprint.SequenceEqual(Digest(target)))
                    throw new InvalidOperationException("脚本在确认期间被修改，本次未运行。");
                await sw.RunConfirmed(macro,pid);
                return new { ran = true, name = Name, entry = display, pid };
            }
            finally
            {
                if (folder != null)
                {
                    // Remove only our known copies, not other output from a macro.
                    try { File.Delete(target); File.Delete(Path.ChangeExtension(target,".swp")); Directory.Delete(folder); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
    }
}
