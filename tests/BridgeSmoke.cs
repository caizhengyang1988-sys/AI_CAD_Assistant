// Use a managed test double for the automation interface. No SOLIDWORKS
// installation, real CAD files, credentials or executable macros are used.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

public sealed class TestSolidWorks
{
    public int Calls;
    public string Last;
    public int GetProcessID() { return Process.GetCurrentProcess().Id; }
    public string RevisionNumber() { return "fixture"; }
    public string[] GetMacroMethods(string file, int filter)
    {
        if (filter != 1) throw new Exception("Expected no-argument methods only.");
        return new[] { "Module1.main" };
    }
    public bool RunMacro2(string file, string module, string procedure, int option, out int error)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new Exception("Expected a dedicated STA.");
        Calls++;
        Last = Path.GetFileName(file) + "|" + module + "|" + procedure + "|" + option;
        error = 0;
        return true;
    }
}

internal static class BridgeSmoke
{
    internal static async Task Run(Assembly assembly, string root)
    {
        var fixture = new TestSolidWorks();
        var type = assembly.GetType("CadAssistant.SolidWorksBridge", true);
        var macroType = assembly.GetType("CadAssistant.MacroConfig", true);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        Func<object> attach = () => fixture;
        object macro = Activator.CreateInstance(macroType, true);
        string file = Path.Combine(root, "test.swp");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(file, new byte[0]);
        macroType.GetProperty("path").SetValue(macro, file);
        var storeType = assembly.GetType("CadAssistant.SettingsStore", true);
        var store = Activator.CreateInstance(storeType, flags, null, new object[] {root}, null);
        storeType.GetMethod("SaveMacro",flags).Invoke(store, new[] {macro});
        macro = storeType.GetMethod("Macro", flags).Invoke(store, null);
        if ((string)macroType.GetProperty("path").GetValue(macro) != file) throw new Exception("Macro restore failed.");
        using (var bridge = (IDisposable)Activator.CreateInstance(type, flags, null, new object[] {attach}, null))
        {
            await (Task)type.GetMethod("Connect", flags).Invoke(bridge, null);
            var methods = await (Task<string[]>)type.GetMethod("Entries", flags).Invoke(bridge, new object[] {file});
            if (methods.Length != 1 || methods[0] != "Module1.main" || fixture.Calls != 0)
                throw new Exception("Reading methods must never run macros.");
            var run = type.GetMethod("RunConfirmed", flags);
            try
            {
                await (Task)run.Invoke(bridge, new object[] {macro, -1});
                throw new Exception("Wrong PID was accepted.");
            }
            catch (InvalidOperationException) { }
            await (Task)run.Invoke(bridge, new object[] {macro, fixture.GetProcessID()});
            if (fixture.Calls != 1 || fixture.Last != "test.swp|Module1|main|1")
                throw new Exception("Unexpected macro arguments.");
            await (Task)type.GetMethod("Disconnect", flags).Invoke(bridge, null);
            Console.WriteLine("PASS Test double: STA, encrypted config, entry filter, PID check, RunMacro2 arguments");
        }
    }
}
