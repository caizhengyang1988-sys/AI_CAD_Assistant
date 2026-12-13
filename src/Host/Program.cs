using System;
using System.Windows.Forms;

namespace CadAssistant
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length == 1 && (args[0] == "--cad-kb" || args[0] == "--cad-mcp")) { CadKnowledge.Serve(); return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                using (var window = new AssistantWindow())
                    Application.Run(window);
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法启动。请完整解压程序包，并检查 WebView2 运行时。\n\n" + ex.Message,
                    "AI 建模助手", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
