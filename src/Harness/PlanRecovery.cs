using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace CadAssistant
{
    // Isolated to one session. Model text never becomes script or an unrestricted patch.
    internal sealed class PlanRecovery
    {
        private readonly Action<string> progress;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { RecursionLimit = 24 };
        private Design design;
        private string working, previous, review;
        private int target, failures, malformed, repeats, part, unchanged;
        private string lastGeometry;
        private List<object> committed;
        private readonly Queue<string> recent = new Queue<string>();
        private readonly Action<PartPlan,string> show;
        internal PlanRecovery(Action<string> progress, Action<PartPlan,string> show=null)
        {
            this.progress = progress; this.show = show;
        }
        // Preview the independently validated prefix only. It is never a dispatchable job.
        private void ShowPrefix(int n)
        {
            if (n < 1 || show == null || working == null) return;
            try
            {
                var m = PlanValidator.Parse(working);
                var rows = PlanValidator.List(m, "steps", 1, 128);
                n = Math.Min(n, rows.Length);
                m["steps"] = rows.Take(n).ToArray();
                var prefix = PlanValidator.ReadPlan(design,m,true,true);
                show(prefix,"局部草案 · 前 " + n + " 步已校验");
            }
            catch (InvalidOperationException) { /* Retain the last verified view. */ }
        }
        internal void Start(Design d)
        {
            design = d; working = lastGeometry = review = null;
            committed = null; unchanged = part = 0; Reset();
        }
        private void Reset()
        {
            target = failures = malformed = repeats = 0; previous = null; recent.Clear();
        }
        internal void Reviewed(string geometry, string issues, int repairStep = 0)
        {
            working = geometry; review = issues;
            committed = null; target = repairStep; failures = malformed = 0;
            Remember(issues);
            unchanged = geometry == lastGeometry ? unchanged + 1 : 0;
            lastGeometry = geometry;
            if (unchanged >= 2 || repeats >= 2 || (unchanged >= 1 && issues.Contains("分离的实体")))
            {
                progress("多轮复核仍有相同问题 · 按部件重建接触关系");
                committed = new List<object>(); part = 0; unchanged = target = 0;
            }
        }
        private void Remember(string problem)
        {
            repeats = previous == problem ? repeats + 1 : 0;
            previous = problem;
            if (recent.Count == 3) recent.Dequeue();
            recent.Enqueue(problem.Substring(0, Math.Min(520, problem.Length)));
        }

        // Recover only common representation errors. Never pretend that a truncated
        // list was complete or synthesize missing coordinates. Formula is a closed grammar.
        internal static Map Decode(string text, Action<string> log)
        {
            string s = (text ?? "").Trim();
            if (s.Length > 96000) throw new InvalidOperationException("JSON 过长，请按部件分段。");
            try { return PlanValidator.Parse(s); }
            catch (InvalidOperationException) { }
            if (s.Length == 0) throw new InvalidOperationException("未收到 JSON 正文，请缩短输出。");
            if (s.StartsWith("~~~") || s.StartsWith("```"))
                s = Regex.Replace(s, @"^(?:~~~|```)(?:json)?\s*|\s*(?:~~~|```)$", "", RegexOptions.IgnoreCase);
            var result = new StringBuilder();
            bool value = false;
            int depth = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"')
                {
                    result.Append(c);
                    while (++i < s.Length)
                    {
                        result.Append(s[i]);
                        if (s[i] == '"') break;
                        if (s[i] == '\\' && i + 1 < s.Length) result.Append(s[++i]);
                    }
                    value = false;
                    continue;
                }
                if (c == '{' || c == '[') depth++;
                if (c == '}' || c == ']') depth--;
                if (c == ',')
                {
                    int j = i + 1;
                    while (j < s.Length && char.IsWhiteSpace(s[j])) j++;
                    if (j < s.Length && (s[j] == ']' || s[j] == '}')) continue;
                }
                if (value && !char.IsWhiteSpace(c) && "{}[],:".IndexOf(c) < 0)
                {
                    int start = i, nesting = 0;
                    for (; i < s.Length; i++)
                    {
                        if ("{}[]:\"".IndexOf(s[i]) >= 0 || (s[i] == ',' && nesting == 0)) break;
                        if (s[i] == '(') nesting++;
                        if (s[i] == ')') nesting--;
                    }
                    string token = s.Substring(start, i-start).Trim();
                    if (token.Length <= 120 && Regex.IsMatch(token, @"^[A-Za-z0-9_()+*/.,\s-]+$") &&
                        !Regex.IsMatch(token, @"^(?:true|false|null|-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)$"))
                        result.Append('"').Append(Regex.Replace(token, @"\s+", " ")).Append('"');
                    else result.Append(token);
                    i--; value = false; continue;
                }
                result.Append(c);
                if (!char.IsWhiteSpace(c)) value = c == ':' || c == '[' || c == ',';
            }
            Map fixedJson;
            try { fixedJson = PlanValidator.Parse(result.ToString()); }
            catch (InvalidOperationException)
            {
                throw new InvalidOperationException("JSON " + (depth > 0 || !s.EndsWith("}") ? "结尾不完整，疑似截断" : "结构或引号异常") +
                    "（" + s.Length + " 字符）。只返回完整对象，公式整体用英文双引号包裹，禁止拼接或省略号。");
            }
            log("已规范 JSON 尾逗号或公式引号 · 继续严格校验");
            return fixedJson;
        }

        private void Normalize(Map m)
        {
            if (m.TryGetValue("addParts", out object more) && more is object[] extra)
            {
                var ids = new HashSet<string>(design.parts.Select(x => x.id));
                var fresh = new List<object>();
                foreach (var row in extra)
                {
                    var p = PlanValidator.Object(row);
                    var id = PlanValidator.Text(p, "id");
                    if (ids.Add(id)) { fresh.Add(row); continue; }
                    var old = design.parts.FirstOrDefault(x => x.id == id);
                    var label = PlanValidator.Text(p, "name");
                    if (old == null || (label.Length != 0 && label != old.name) ||
                        p.Keys.Except(PlanContract.PartFields.Split(' ')).Any() ||
                        (p.ContainsKey("contact") && PlanValidator.Text(p,"contact") != old.contact) ||
                        new[]{"after","joins"}.Any(k => p.ContainsKey(k) && !PlanValidator.List(p,k).SequenceEqual(k == "after" ? old.after : old.joins)) ||
                        (p.ContainsKey("minBodies") && PlanValidator.Get(p,"minBodies")?.ToString() != old.minBodies.ToString()))
                        throw new InvalidOperationException("addParts 重复声明 " + id + " 且定义冲突。现有组直接在 steps 引用，新增组另取唯一 id。");
                    progress("复用已声明部件 " + id + " · 删除重复的 addParts 声明");
                }
                m["addParts"] = fresh.ToArray();
            }
            foreach (var row in PlanValidator.List(m, "steps", 1, 128))
            {
                var step = PlanValidator.Object(row);
                void Alias(string name, string canonical)
                {
                    if (!step.TryGetValue(name,out var value) || step.ContainsKey(canonical)) return;
                    step.Remove(name); step[canonical] = value;
                    progress("字段预检 · " + name + " → " + canonical);
                }
                if (!(step.ContainsKey("position") && step.ContainsKey("center")))
                {
                    Alias("position","at");
                    if (new[]{"box","tube","cylinder"}.Contains(PlanValidator.Text(step,"op"))) Alias("center","at");
                }
                if (new[]{"box","tube","cylinder"}.Contains(PlanValidator.Text(step,"op")))
                    Alias("dimensions","size");
                if (PlanValidator.Get(step,"at") is Map coords && coords.Count == 3)
                {
                    var keys = new[] {"x","y","z"};
                    if (coords.ContainsKey("X")) keys = new[] {"X","Y","Z"};
                    if (keys.All(coords.ContainsKey))
                    {
                        step["at"] = keys.Select(k=>coords[k]).ToArray();
                        progress("已将具名坐标转换为 [X,Y,Z]");
                    }
                }
            }
        }
        internal Map Read(string raw)
        {
            Map m;
            try { m = Decode(raw,progress); }
            catch (InvalidOperationException) { malformed++; throw; }
            if (m.ContainsKey("tool") || PlanValidator.Text(m,"intent") == "clarify") return m;
            if (design == null)
            {
                if (m.ContainsKey("parameters") && m.ContainsKey("parts")) working = json.Serialize(m);
                return m;
            }
            // If the model returns just the requested replacement without its index,
            // bind it only when the component is unambiguous. Never drop the other steps.
            if (target > 0 && working != null && committed == null && m.Count == 1 &&
                PlanValidator.Get(m,"steps") is object[] patch && patch.Length == 1)
            {
                var rows = PlanValidator.List(PlanValidator.Parse(working),"steps",1,128);
                if (rows.Length > 1 && rows.Length >= target &&
                    ChatProtocol.Text(patch[0],"part") == ChatProtocol.Text(rows[target-1],"part"))
                    m["replaceStep"] = target;
            }
            if (m.ContainsKey("replaceStep"))
            {
                if (committed != null || working == null || target == 0 ||
                    m.Keys.Except(new[]{"replaceStep","steps"}).Any() || PlanValidator.Get(m,"replaceStep")?.ToString() != target.ToString())
                    throw new InvalidOperationException("只允许替换本轮标注的错误步骤。");
                var saved = PlanValidator.Parse(working);
                var rows = PlanValidator.List(saved,"steps",1,128).ToList();
                var replacement = PlanValidator.List(m,"steps",1,128);
                if (target > rows.Count || rows.Count-1+replacement.Length > 128) throw new InvalidOperationException("步骤号或替换数量越界。");
                if (replacement.Length != 1 && rows.Skip(target).Any(r => json.Serialize(ChatProtocol.Get(r,"at")).Contains("@")))
                    throw new InvalidOperationException("后续步骤存在锚点，请等长替换或重新提交完整方案并更新锚点编号。");
                rows.RemoveAt(target-1); rows.InsertRange(target-1,replacement);
                saved["steps"] = rows.ToArray();
                progress("局部修订第 " + target + " 步 · 其余步骤沿用并重新校验");
                m = saved;
            }
            Normalize(m);
            if (committed == null)
            {
                working = json.Serialize(m);
                if (working.Length > 96000)
                {
                    working = null; target = 0; malformed++;
                    throw new InvalidOperationException("规范化后计划过长，请减少冗余特征和重复说明。");
                }
                target = 0;
            }
            return m;
        }

        // In segmented mode only append verified positive geometry for the current part.
        // The merged plan must still pass the full MCP, script hash and spatial checks.
        internal bool Collect(ref Map m)
        {
            if (committed == null) return true;
            var next = design.parts[part];
            var rows = PlanValidator.List(m,"steps",1,128);
            var ids = rows.Select(r => PlanValidator.Text(PlanValidator.Object(r),"part")).ToArray();
            if (design.parts.Length > 1 && design.parts.All(p => ids.Contains(p.id)))
            {
                PlanValidator.ReadPlan(design,m,true);
                committed = null; working = json.Serialize(m); Reset();
                return true;
            }
            if (ids.Any(id=>id!=next.id) || m.Keys.Except(new[]{"steps"}).Any())
                throw new InvalidOperationException("本轮只生成部件 " + next.id + " 的 steps。");
            var merged = new Map { ["steps"] = committed.Concat(rows).ToArray() };
            var validated = PlanValidator.ReadPlan(design,merged,true,true);
            if (validated.steps.Count(x=>x.part==next.id && x.op!="cut") < next.minBodies)
                throw new InvalidOperationException(next.id + " 至少需要 " + next.minBodies + " 个正实体。");
            committed.AddRange(rows); part++; Reset();
            progress("分段校验通过 · " + next.name + " · " + part + "/" + design.parts.Length);
            if (part < design.parts.Length)
            {
                show?.Invoke(validated, "分部件草案 · " + next.name + " 已加入");
                return false;
            }
            committed = null;
            working = json.Serialize(merged); m = merged;
            return true;
        }
        internal object Feedback(string reason, bool failure = true)
        {
            if (failure)
            {
                failures++;
                Remember(reason);
                var match = Regex.Match(reason, @"^第 (\d+) 步");
                if (match.Success && working != null && committed == null && design != null)
                {
                    target = int.Parse(match.Groups[1].Value);
                    ShowPrefix(target-1);
                }
                else if (design != null && committed == null && reason.StartsWith("缺少部件 ", StringComparison.Ordinal))
                    ShowPrefix(128);
                if (design != null && committed == null && (malformed >= 2 || failures >= 5 ||
                    (repeats > 0 && reason.Contains("字段预检"))))
                {
                    progress("切换为分部件生成 · 每组通过后保留进度");
                    committed = new List<object>(); part = 0; working = null; target = 0;
                }
            }
            string context = working ?? "", hint = reason;
            if (committed != null)
            {
                var focus = design.parts[part];
                context = json.Serialize(new { completed = committed.ToArray() });
                hint += "\n分部件模式。本轮仅返回 " + focus.id + "（" + focus.name + "）的完整 {\"steps\":[...]}，不要重复已通过的组件。按已完成步骤对齐接触位置。";
            }
            else if (target > 0)
            {
                hint += "\n请只修正第 " + target + " 步，返回 {\"replaceStep\":" + target +
                    ",\"steps\":[完整的替代步骤对象]}，索引从 1 起且尚未展开阵列。宿主会保留其余步骤。";
            }
            else if (design == null && failures >= 2)
                hint += "\n缩短为最小完整设计。优先直接给定估算数值，避免复杂公式，保留所有用户指定尺寸与必需部件。";
            else hint += "\n请修正并返回完整 JSON 对象。";
            if (review != null && reason != review) hint += "\n几何约束 " + review;
            if (recent.Count > 1) hint += "\n避免回退，近期问题 " + string.Join(" / ", recent.Distinct());
            if (repeats > 0) hint += "\n相同错误已经重复出现，改用更简单的操作或显式坐标，禁止原样重发。";
            return new { stage = "revise", reason = hint, context };
        }
    }
}
