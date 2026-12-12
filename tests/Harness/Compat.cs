#if NET10_0_OR_GREATER
// The Linux runner does not have WPF/Windows DPAPI, COM, or System.Web.
// These adapters are excluded from the Windows tests and the shipped EXE.
using System;
using System.Text.Json;
using System.Linq;
namespace System.Web.Script.Serialization
{
    internal sealed class JavaScriptSerializer
    {
        public int MaxJsonLength{get;set;}=2097152;
        public int RecursionLimit{get;set;}=100;
        public T Deserialize<T>(string text)=>JsonSerializer.Deserialize<T>(text);
        public string Serialize(object data)=>JsonSerializer.Serialize(data);
        public object DeserializeObject(string text)
        {
            if(text.Length>MaxJsonLength)throw new Exception();
            using var doc=JsonDocument.Parse(text,new JsonDocumentOptions{MaxDepth=RecursionLimit});
            return ConvertValue(doc.RootElement);
        }
        private static object ConvertValue(JsonElement e) => e.ValueKind switch {
            JsonValueKind.Array=>e.EnumerateArray().Select(ConvertValue).ToArray(),
            JsonValueKind.Object=>e.EnumerateObject().ToDictionary(p=>p.Name,p=>ConvertValue(p.Value)),
            JsonValueKind.String=>e.GetString(),
            JsonValueKind.Number=>e.GetDecimal(),
            JsonValueKind.True=>true,JsonValueKind.False=>false,_=>null
        };
    }
}
namespace CadAssistant
{
    internal static class Marshal
    {
        internal static object GetActiveObject(string key)=>throw new NotSupportedException();
        internal static bool IsComObject(object obj)=>false;
        internal static void ReleaseComObject(object obj)=>throw new NotSupportedException();
        internal static string PtrToStringUni(IntPtr p)=>System.Runtime.InteropServices.Marshal.PtrToStringUni(p);
    }
    internal enum DataProtectionScope {CurrentUser}
    internal static class ProtectedData
    {
        internal static byte[] Protect(byte[] b,byte[] entropy,DataProtectionScope s)=>b;
        internal static byte[] Unprotect(byte[] b,byte[] entropy,DataProtectionScope s)=>b;
    }
}
#endif
