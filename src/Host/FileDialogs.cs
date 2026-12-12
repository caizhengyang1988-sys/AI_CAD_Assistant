using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace CadAssistant
{
    internal static class FileDialogs
    {
        private const string Cad = "*.sldprt;*.sldasm;*.slddrw;*.step;*.stp;*.stl;*.iges;*.igs;*.x_t;*.x_b;*.3dm;*.sat;*.dxf;*.dwg;*.obj;*.3mf";
        private const string Docs = "*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.pdf;*.doc;*.docx;*.xlsx;*.xls;*.txt;*.md;*.csv";

        internal static object Pick(IWin32Window owner, bool cad)
        {
            using (var dialog = new OpenFileDialog
            {
                Title = "打开", CheckFileExists = true, Multiselect = true, RestoreDirectory = true,
                AutoUpgradeEnabled = true,
                Filter = cad
                    ? "CAD 文件|" + Cad + "|SOLIDWORKS 零件与装配体|*.sldprt;*.sldasm|STEP 与 IGES|*.step;*.stp;*.igs;*.iges|网格|*.stl;*.obj;*.3mf|所有文件|*.*"
                    : "图片或文档|" + Docs + "|所有文件|*.*"
            })
            {
                if (dialog.ShowDialog(owner) != DialogResult.OK) return Array.Empty<object>();
                if (dialog.FileNames.Length > 12) throw new InvalidOperationException("一次最多选择 12 个文件。");
                // The preview never exposes absolute paths or opens the CAD contents.
                return dialog.FileNames.Select(path => new FileInfo(path))
                    .Select(f => new { name = f.Name, size = f.Length, modified = f.LastWriteTimeUtc.Ticks.ToString() })
                    .ToArray();
            }
        }

        internal static bool SaveTranscript(IWin32Window owner, string content)
        {
            using (var dialog = new SaveFileDialog
            {
                Title = "导出演示记录", DefaultExt = "txt", AddExtension = true,
                Filter = "文本文件 (*.txt)|*.txt", FileName = "AI建模助手-演示记录.txt",
                RestoreDirectory = true, OverwritePrompt = true
            })
            {
                if (dialog.ShowDialog(owner) != DialogResult.OK) return false;
                if (!string.Equals(Path.GetExtension(dialog.FileName), ".txt", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("仅支持导出为 .txt 文本文件。");
                File.WriteAllText(dialog.FileName, content, new UTF8Encoding(true));
                return true;
            }
        }
    }
}
