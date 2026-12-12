using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CadAssistant
{
    // The only data that may enter the macro emitter are a validated shape, lengths
    // in mm and a host-created id. The planner cannot supply source code or paths.
    internal sealed class PartPlan
    {
        public string shape { get; set; }
        public decimal[] mm { get; set; }
        public string[] operations { get; set; }
        public bool preview { get; set; }
        internal bool Round => shape == "cylinder";
        internal decimal X => mm[0];
        internal decimal Y => Round || shape == "cube" ? X : mm[1];
        internal decimal Z => mm[mm.Length - 1];
        internal double Volume => (double)(X * Y * Z) * (Round ? Math.PI / 4 : 1);
        internal string Name => Round ? "圆柱体" : shape == "cube" ? "正方体" : "长方体";
        internal string Size => (Round ? "⌀" : "") + string.Join(" × ", (Round ? new[] { X, Z } : new[] { X, Y, Z }).Select(Fmt)) + " mm";
        internal static string Fmt(decimal d) => d.ToString("0.######", CultureInfo.InvariantCulture);
        internal static string Metres(decimal d) => (d / 1000m).ToString("0.##########", CultureInfo.InvariantCulture);
        internal void Validate()
        {
            int count = shape == "cube" ? 1 : Round ? 2 : shape == "box" ? 3 : 0;
            if (count == 0 || mm == null || mm.Length != count ||
                mm.Any(d => d < 0.1m || d > 10000m || decimal.Round(d, 5) != d))
                throw new InvalidOperationException("每个尺寸须在 0.1 至 10000 mm 之间，最多保留 5 位毫米小数。");
        }
        internal bool Same(PartPlan other) => other != null && other.shape == shape && mm.SequenceEqual(other.mm);
    }

    internal static class Intent
    {
        private const string Number = @"(?:[0-9]+(?:\.[0-9]+)?|\.[0-9]+)";
        private const string Units = @"(?:毫米|厘米|公分|公厘|米|英寸|mm|cm|inch(?:es)?|in|m)(?![a-z])";
        private static readonly Regex Token = new Regex(
            @"(?<label>边长|棱长|长度?|宽度?|高度?|直径|半径|[φø⌀]|diameter|radius|height|length|width|[rdh])?\s*(?:为|是|等于|=|:)?\s*(?<value>" +
            Number + @")\s*(?<unit>" + Units + ")?", RegexOptions.CultureInvariant);
        private static readonly string[] Shapes = { "cube", "box", "cylinder" };
        private static readonly string[] Names = {
            @"正方体|立方体|\bcube\b", @"长方体|矩形块|长方块|矩形体|方板|矩形板|\bbox\b|\bcuboid\b|rectangular prism",
            @"圆柱|圆棒|圆杆|圆盘|\bcylinder\b|\bdisk\b" };
        private static decimal Factor(string unit)
        {
            switch (unit)
            {
                case "cm": case "厘米": case "公分": return 10m;
                case "in": case "inch": case "inches": case "英寸": return 25.4m;
                case "m": case "米": return 1000m;
                default: return 1m;
            }
        }
        private static string Role(string label)
        {
            if (Regex.IsMatch(label, "直径|diameter|^[dφø⌀]$")) return "d";
            if (Regex.IsMatch(label, "半径|radius|^r$")) return "r";
            if (Regex.IsMatch(label, "高|height|^h$")) return "h";
            if (Regex.IsMatch(label, "宽|width")) return "w";
            if (Regex.IsMatch(label, "^长|length")) return "l";
            return "";
        }

        // Written Chinese dimensions are normalized only next to an explicit unit.
        // Keep ambiguous shorthand such as "一百二" out of the execution path.
        private static string WrittenLength(Match match)
        {
            const string digits = "零一二三四五六七八九";
            var parts = match.Value.Replace('两', '二').Replace('〇', '零').Split('点');
            int sum = 0, lastPlace = 10000, digit = -1;
            bool zero = false;
            foreach (char c in parts[0])
            {
                int d = digits.IndexOf(c);
                if (d >= 0)
                {
                    if (digit > 0) throw new InvalidOperationException("请用阿拉伯数字明确长度。");
                    if (d == 0) zero = true;
                    digit = d;
                    continue;
                }
                int place = c == '十' ? 10 : c == '百' ? 100 : 1000;
                if (place >= lastPlace || digit == 0 || (digit < 0 && (place != 10 || sum != 0)))
                    throw new InvalidOperationException("请用阿拉伯数字明确长度。");
                sum += Math.Max(1, digit) * place;
                lastPlace = place; digit = -1; zero = false;
            }
            if (digit > 0 && lastPlace > 10 && sum > 0 && !zero) throw new InvalidOperationException("请用阿拉伯数字明确长度。");
            return (sum + Math.Max(digit, 0)).ToString(CultureInfo.InvariantCulture)
                + (parts.Length == 1 ? "" : "." + string.Concat(parts[1].Select(c => digits.IndexOf(c).ToString(CultureInfo.InvariantCulture))));
        }

        // Independent source-of-truth check. Refuse unsupported operations even if a
        // provider replies with a valid-looking plan. Never infer absent units.
        internal static PartPlan Read(string input, bool preview)
        {
            if (string.IsNullOrWhiteSpace(input) || input.Length > 1200)
                throw new InvalidOperationException("请用 1200 字以内描述一个新零件。");
            var s = input.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Trim();
            s = Regex.Replace(s, @"(?<=\d)(mm|cm|m|in)?x(?=\.?\d)", "$1×");
            s = Regex.Replace(s, @"(?:不|无需|不要|勿)(?:自动)?(?:保存|另存|写入)", "");
            s = Regex.Replace(s, @"[零〇一二两三四五六七八九十百千]+(?:点[零〇一二两三四五六七八九]+)?(?=\s*" + Units + ")", WrittenLength);
            preview |= Regex.IsMatch(s, @"只|仅|不|别|勿|先|禁止|无需|暂|能否|可否|如何|怎么|解释|示例|预览|草稿|取消|停止|[?？]|only|never|don.t|\bno(t)?\b|how to|preview|without|just|show me");
            if (Regex.IsMatch(s, @"保存|另存|删除|打开|文件夹|路径|现有|已有|当前|修改|更改|替换|更换|增[加大]|减少|减小|缩放|覆盖|孔|槽|倒角|圆角|锥|空心|薄壁|壁厚|挖|切除|球|阵列|螺纹|装配|工程图|导入|材料|着色|颜色|旋转|镜像|偏移|对称|坐标|多个|[二两三四五六七八九十](?:个|块|件|根)|批量|同时|分别创建|再建|然后|圆管|挖空|中空|切角|斜角|镂空|平移|倒棱|拔模|公差|粗糙|基准面为|上视|右视|后视|导出|桌面|脚本路径|原文件|另建|复制|重新打开|http|[/\\%±]|[+-]\s*\.?\d|[0-9]e[+-]?\d|\b(save|edit|existing|current|file|hole|hollow|shell|chamfer|fillet|cut|assembly|modify|pattern|move|rotate|two|multiple|delete)\b"))
                throw new InvalidOperationException("一期仅允许新建一个无附加特征的未保存实体。请移除文件操作、已有零件修改或其他特征要求。");
            var hits = Enumerable.Range(0, 3).Where(i => Regex.IsMatch(s, Names[i])).ToArray();
            if (hits.Length != 1) throw new InvalidOperationException("请明确指定一种形状，例如正方体、长方体或圆柱体。");
            int kind = hits[0];
            s = Regex.Replace(s, @"(?<![\d.])1\s*(个|件|只|块|根|座)", "一$1");
            var tokens = Token.Matches(s).Cast<Match>().ToArray();
            string hint = kind == 0 ? "请给出边长和单位，例如边长 10 mm 的正方体。" :
                kind == 1 ? "请按长、宽、高给出尺寸和单位，例如 20 × 15 × 8 mm 的长方体。" :
                "请给出直径或半径、高度及单位，例如直径 10 mm、高 20 mm 的圆柱体。";
            if (tokens.Length != (kind == 0 ? 1 : kind == 1 ? 3 : 2) &&
                !(kind == 0 && tokens.Length == 3)) throw new InvalidOperationException(hint);
            var units = tokens.Select(m => m.Groups["unit"].Value).ToArray();
            var all = Regex.Matches(s, @"(?<![a-z])" + Units).Cast<Match>().Select(m => m.Value).ToArray();
            if (all.Length == 0 || (!units.Any(u => u != "") && (all.Length != 1 || !s.Contains("单位")))) throw new InvalidOperationException(hint);
            var present = units.Where(u => u != "").Concat(all).Select(Factor).Distinct().ToArray();
            if (units.Contains("") && present.Length != 1) throw new InvalidOperationException("混用单位时请为每个尺寸分别标明单位。");
            if (Regex.IsMatch(s, @"(?:mm|cm|毫米|厘米|英寸)\s*(?:又|或|还是|/|等于|=)?\s*(?:mm|cm|毫米|厘米|英寸|米)|\d\s*(?:英尺|微米|分米|公里|ft|um|μm)"))
                throw new InvalidOperationException("存在冲突或不支持的长度单位。");
            decimal[] v = tokens.Select((m, i) =>
            {
                decimal d;
                if (!decimal.TryParse(m.Groups["value"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out d) || d > 100000)
                    throw new InvalidOperationException("尺寸超出可处理范围。");
                return d * (units[i] == "" ? present.Single() : Factor(units[i]));
            }).ToArray();
            var labels = tokens.Select(m => Role(m.Groups["label"].Value)).ToArray();
            if (kind == 0)
            {
                if (v.Distinct().Count() != 1 || labels.Any(t => t == "d" || t == "r")) throw new InvalidOperationException(hint);
                v = new[] { v[0] };
            }
            else if (kind == 1)
            {
                if (labels.Any(t => t == "d" || t == "r")) throw new InvalidOperationException(hint);
                var roles = new[] { "l", "w", "h" };
                if (labels.Distinct().Count() == 3 && !labels.Contains("")) v = roles.Select(r => v[Array.IndexOf(labels, r)]).ToArray();
                else if (labels.Where((r, i) => r != "" && r != roles[i]).Any()) throw new InvalidOperationException(hint);
            }
            else
            {
                int d = Array.FindIndex(labels, r => r == "d" || r == "r");
                if (d < 0 || (labels[1 - d] != "" && labels[1 - d] != "h")) throw new InvalidOperationException(hint);
                v = new[] { v[d] * (labels[d] == "r" ? 2 : 1), v[1 - d] };
            }
            var result = new PartPlan { shape = Shapes[kind], mm = v, preview = preview };
            result.Validate();
            return result;
        }
    }
}
