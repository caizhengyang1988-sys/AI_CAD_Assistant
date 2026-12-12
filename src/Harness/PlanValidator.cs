using System;
using System.Linq;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace CadAssistant
{
    // Independent host-side check only. Planning, tool selection, retries
    // and operation ordering are driven by the bundled DSH agent loop.
    internal static class PlanValidator
    {
        internal static PartPlan ValidateCandidate(string text, PartPlan expected)
        {
            text = (text ?? "").Trim();
            if (text.StartsWith("\u0060\u0060\u0060") && text.EndsWith("\u0060\u0060\u0060") && text.Length > 6)
                text = text.Substring(3, text.Length - 6).Trim();
            if (text.StartsWith("json", StringComparison.OrdinalIgnoreCase)) text = text.Substring(4).Trim();
            Map m;
            try { m = new JavaScriptSerializer { MaxJsonLength = 2048, RecursionLimit = 5 }.DeserializeObject(text) as Map; }
            catch (Exception) { return null; }
            string action = ChatProtocol.Text(m, "intent");
            if (action == "clarify") throw new InvalidOperationException("模型认为需求尚不明确。请核对形状、单位和尺寸，并仅描述一个新实体。");
            if ((action != "preview" && action != "build") || m.Count != 3) return null;
            var items = ChatProtocol.Items(ChatProtocol.Get(m, "mm"));
            if (items.Length != expected.mm.Length || items.Any(x => !(x is int || x is decimal || x is double))) return null;
            PartPlan candidate;
            try
            {
                candidate = new PartPlan
                {
                    shape = ChatProtocol.Text(m, "shape"),
                    mm = items.Select(x => Convert.ToDecimal(x)).ToArray(),
                    preview = expected.preview || action == "preview"
                };
            }
            catch (OverflowException) { return null; }
            if (!expected.Same(candidate)) return null;
            candidate.Validate();
            return candidate;
        }
    }
}
