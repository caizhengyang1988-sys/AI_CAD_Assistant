using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;

namespace CadAssistant
{
    internal sealed class CadDialogs : ICadDialogs
    {
        private readonly Form owner;
        private readonly SolidWorksBridge sw;
        internal CadDialogs(Form parent,SolidWorksBridge bridge){owner=parent;sw=bridge;}
        public bool CloseUncertain() => MessageBox.Show(owner,"请先在 SOLIDWORKS 中核对文档。关闭此记录不会重发、撤销或判为成功。已人工核对并结束此任务？",
                                "结束待核对任务",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        public bool Export(CadJob job)
        {
            using(var picker=new SaveFileDialog{Title="导出 SOLIDWORKS 脚本",FileName=job.plan.shape+"-"+job.id.Substring(0,8)+".swb",
                Filter="SWBasic 脚本 (*.swb)|*.swb",AddExtension=true,OverwritePrompt=true,RestoreDirectory=true})
            {
                if(picker.ShowDialog(owner)!=DialogResult.OK)return false;
                if(!picker.FileName.EndsWith(".swb",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("请导出为 .swb 文件。");
                File.WriteAllBytes(picker.FileName,System.Text.Encoding.ASCII.GetBytes(job.Code()));
                return true;
            }
        }

        public bool Confirm(CadJob job,string code)
        {
            using(var form=new Form {Text="确认运行 SOLIDWORKS 脚本",ShowInTaskbar=false,
                StartPosition=FormStartPosition.CenterParent,Font=SystemFonts.MessageBoxFont,
                AutoScaleMode=AutoScaleMode.Dpi,AutoScaleDimensions=new SizeF(96,96),
                ClientSize=new Size(610,470),MinimizeBox=false,MaximizeBox=false})
            using(var mono=new Font("Consolas",10))
            {
                var header=new TextBox{Dock=DockStyle.Top,Height=130,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
                    Text="新建未保存"+job.plan.Name+"   "+job.plan.Size+"\r\n仅新建零件，不保存。请核对下方模板、脚本与任务卡参数。\r\n"+
                    "SOLIDWORKS "+job.revision+"   PID "+sw.Pid+"   "+job.entry.TrimStart('.')+"\r\n模板 "+job.template+"\r\nSHA-256 "+job.hash};
                var source=new TextBox{Multiline=true,ReadOnly=true,WordWrap=false,ScrollBars=ScrollBars.Both,
                    Dock=DockStyle.Fill,Font=mono,Text=code,BackColor=Color.White};
                var buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=45,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(4)};
                var no=new Button{Text="取消",Width=90,Height=30,DialogResult=DialogResult.Cancel};
                var yes=new Button{Text="确认并运行",Width=130,Height=30,DialogResult=DialogResult.Yes};
                buttons.Controls.AddRange(new Control[]{no,yes});
                form.Controls.AddRange(new Control[]{source,header,buttons});
                form.CancelButton=no;form.ActiveControl=no;
                return form.ShowDialog(owner)==DialogResult.Yes;
            }
        }

    }
}
