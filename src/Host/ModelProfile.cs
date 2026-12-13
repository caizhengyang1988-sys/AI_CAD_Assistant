using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace CadAssistant
{
    // The public part of an encrypted record. Never include the key here.
    internal sealed class ModelOptions
    {
        public string name { get; set; }
        public string modelId { get; set; }
        public string icon { get; set; } = "bot";
        public string protocol { get; set; } = "chat";
        public string auth { get; set; } = "auto";
        public bool exact { get; set; }
        public string reviewMode { get; set; } = "auto";
        public bool webSearch { get; set; } = true;
        public bool stream { get; set; } = true;
        public int timeout { get; set; } = 120;
        public int? maxTokens { get; set; }
        public double? temperature { get; set; }
        public double? topP { get; set; }
        public string thinking { get; set; } = "default";
        public string system { get; set; } = "";

        internal static ModelOptions Defaults(string id)
        {
            if (id == "ds-flash" || id == "ds-pro")
                return new ModelOptions {
                    name = id == "ds-flash" ? "DeepSeek V4.1 Flash" : "DeepSeek V4 Pro",
                    modelId = id == "ds-flash" ? "deepseek-flash" : "deepseek-v4-pro",
                    icon = "deepseek", thinking = "disabled"
                };
            return new ModelOptions { name = id == "qwen3" ? "Qwen3" : "本地模型", modelId = id == "qwen3" ? "qwen3" : "" };
        }

        internal void Validate()
        {
            name = (name ?? "").Trim();
            modelId = (modelId ?? "").Trim();
            if (name.Length == 0 || name.Length > 64 || name.Any(char.IsControl))
                throw new InvalidOperationException("请输入模型显示名称，最多 64 个字符。");
            if (modelId.Length == 0 || modelId.Length > 256 || modelId.Any(char.IsWhiteSpace) || modelId.Any(char.IsControl))
                throw new InvalidOperationException("请填写服务商提供的模型 ID，例如 deepseek-flash。");
            if(!new[]{"auto","image","text","local"}.Contains(reviewMode))
                throw new InvalidOperationException("请选择有效的几何复核方式。");
            if (!new[] {"chat","responses","anthropic","gemini"}.Contains(protocol)
                || !new[] {"auto","bearer","x-api-key","api-key","x-goog-api-key","none"}.Contains(auth)
                || !new[] {"default","disabled","low","high","max"}.Contains(thinking))
                throw new InvalidOperationException("请检查接口格式、鉴权方式和思考模式。");
            if (timeout < 5 || timeout > 1800 || maxTokens < 1 || maxTokens > 1048576
                || temperature < 0 || temperature > (protocol == "anthropic" ? 1 : 2)
                || topP <= 0 || topP > 1 || (system ?? "").Length > 16000)
                throw new InvalidOperationException("请检查高级参数的范围。");
            if (!new[] {"deepseek","glm","minimax","kimi","gpt","claude","bot","spark","leaf","chip","cube","sun","star"}.Contains(icon)
                && (string.IsNullOrEmpty(icon) || icon.Length > 65536 ||
                    !Regex.IsMatch(icon, @"\Adata:image/png;base64,iVBORw0KGgo[A-Za-z0-9+/=]+\z")))
                throw new InvalidOperationException("图标无效，请重新选择。");
        }
    }

    internal sealed class Profile
    {
        // The first two fields are compatible with the v0.2 DPAPI files.
        public string endpoint { get; set; } = "";
        public string key { get; set; } = "";
        public ModelOptions options { get; set; }
        public string contextId { get; set; }
        public long created { get; set; }

        internal void RequireApi()
        {
            if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(key) || options?.auth == "none")
                throw new InvalidOperationException("大模型的 API 地址和 Key 尚未配置。请打开模型设置，填写地址和密钥并启用鉴权。");
            Validate();
        }

        internal object View(string id) => new { id, endpoint, options, contextId, hasKey = !string.IsNullOrEmpty(key) };

        internal void Validate()
        {
            endpoint = (endpoint ?? "").Trim();
            key = (key ?? "").Trim();
            if (endpoint.Length > 2048 || endpoint.Any(char.IsWhiteSpace) || endpoint.Contains("\\")
                || !Uri.TryCreate(endpoint, UriKind.Absolute, out Uri url)
                || (url.Scheme != "https" && url.Scheme != "http") || url.Host.Length == 0
                || url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0)
                throw new InvalidOperationException("请输入 HTTP(S) 地址，不含账号、密码、片段或查询参数。");
            if (key.Length > 8192 || key.Any(c => c < 33 || c > 126))
                throw new InvalidOperationException("请检查 API Key，不能包含空格、换行或非 ASCII 字符。");
            if (options == null) throw new InvalidOperationException("缺少模型配置。");
            options.Validate();
        }
    }

    internal class ModelInput
    {
        public string model { get; set; }
        public string endpoint { get; set; }
        public string key { get; set; }
        public bool deleteKey { get; set; }
        public ModelOptions options { get; set; }
    }
}
