using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CadAssistant
{
    // No evaluator, scripting API, object/member access or external functions.
    internal sealed class Formula
    {
        private readonly string text;
        private readonly IDictionary<string, decimal> values;
        private int pos;
        private Formula(string text, IDictionary<string, decimal> values) { this.text = text; this.values = values; }
        private char Peek => pos < text.Length ? text[pos] : '\0';
        private bool Eat(char c) { if (Peek != c) return false; pos++; return true; }
        private decimal Sum(int level)
        {
            decimal x = Term(level);
            while (Peek == '+' || Peek == '-') { bool plus = text[pos++] == '+'; var y = Term(level); x = plus ? x + y : x - y; }
            return x;
        }
        private decimal Term(int level)
        {
            decimal x = Atom(level);
            while (Peek == '*' || Peek == '/') { bool mul = text[pos++] == '*'; var y = Atom(level); x = mul ? x * y : x / y; }
            return x;
        }
        private decimal Atom(int level)
        {
            if (level > 12) throw Bad();
            if (Eat('-')) return -Atom(level + 1);
            if (Eat('+')) return Atom(level + 1);
            if (Eat('(')) { var y = Sum(level + 1); if (!Eat(')')) throw Bad(); return y; }
            int start = pos;
            while (char.IsLetterOrDigit(Peek) || Peek == '_' || Peek == '.') pos++;
            string id = text.Substring(start, pos - start);
            if (decimal.TryParse(id, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var x)) return x;
            if (values.TryGetValue(id, out x)) return x;
            if ((id == "sin" || id == "cos" || id == "sqrt" || id == "abs" || id == "min" || id == "max") && Eat('('))
            {
                decimal arg = Sum(level + 1);
                if (id == "min" || id == "max")
                {
                    if (!Eat(',')) throw Bad();
                    decimal b = Sum(level + 1); if (!Eat(')')) throw Bad();
                    return id == "min" ? Math.Min(arg, b) : Math.Max(arg, b);
                }
                double a = (double)arg; if (!Eat(')')) throw Bad();
                if (id == "abs") return Math.Abs(arg);
                return (decimal)(id == "sqrt" ? Math.Sqrt(a) : id == "sin" ? Math.Sin(a * Math.PI / 180) : Math.Cos(a * Math.PI / 180));
            }
            if (id.Length > 0 && char.IsLetter(id[0]))
                throw new InvalidOperationException("未定义参数 " + id + "（公式 " + text + "），请核对大小写、补充定义或改用已声明的参数。");
            throw Bad();
        }
        private InvalidOperationException Bad() => new InvalidOperationException("无效公式或未知参数 " + text.Substring(0, Math.Min(120, text.Length)));
        internal static decimal Eval(object value, IDictionary<string, decimal> values)
        {
            try
            {
                if (value == null || value is bool) throw new InvalidOperationException("缺少数值或表达式。");
                string s = Regex.Replace(Convert.ToString(value, CultureInfo.InvariantCulture), @"\s+", "");
                var f = new Formula(s, values);
                if (s.Length == 0 || s.Length > 120) throw f.Bad();
                var x = f.Sum(0);
                if (f.pos != s.Length || Math.Abs(x) > 1000000) throw f.Bad();
                return Math.Round(x, 6);
            }
            catch (ArithmeticException) { throw new InvalidOperationException("尺寸计算溢出、除零或开方无效。"); }
        }
    }
}
