"""Adapt only legacy syntax and the .NET-reserved GetType name for the VB test double.
Run after dotnet run --project tests/Harness -- --fixtures artifacts/harness.
This is a call/parameter test, not a SOLIDWORKS macro loader.
"""
from pathlib import Path
import re
import subprocess

root = Path(__file__).resolve().parents[1]
folder = root/'artifacts/harness'
modules = ['Imports System.Math']
examples = sorted(folder.glob('*-v2.swb'))
assert len(examples) >= 9
for path in [folder/(n+'.swb') for n in ('cube','box','cylinder')] + examples:
    name = path.stem.replace('-v2','V2')
    script = path.read_text(encoding='ascii')
    assert max(map(len,script.splitlines())) < 1023
    assert 'Shell(' not in script and 'SaveAs' not in script
    if path in examples:
        script = script.replace('Application.SldWorks','ConceptApp.SldWorks')
    script = re.sub(r'(?m)^(\s*)Set ', r'\1', script).replace(' As Variant',' As Object')
    script = re.sub(r'(?m)^(\s*)((?:doc|sk)\.(?:InsertSketch|ClearSelection2|ShowNamedView2)|MsgBox) (.+)$',r'\1\2(\3)',script)
    script = script.replace('doc.GetType ', 'doc.DocumentType ').replace('MsgBox(', 'Failure(')
    modules.append('Module Part'+name.title()+'\n'+script+'\nEnd Module\n')
(folder/'Generated.vb').write_text('\n'.join(modules),encoding='ascii')
subprocess.run(['dotnet','run','--project','tests/ScriptCheck'],cwd=root,check=True)
