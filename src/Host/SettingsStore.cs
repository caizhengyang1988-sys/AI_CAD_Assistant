using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CadAssistant
{
    internal sealed class Profile
    {
        public string endpoint { get; set; } = "";
        public string key { get; set; } = "";

        // Do not serialize the stored credential to the web layer.
        public object View() => new { endpoint, hasKey = !string.IsNullOrEmpty(key) };
    }

    internal sealed class MacroConfig
    {
        public string path { get; set; } = "";
        public string module { get; set; } = "Module1";
        public string procedure { get; set; } = "main";
        public bool unload { get; set; } = true;

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)
                || !string.Equals(Path.GetExtension(path), ".swp", StringComparison.OrdinalIgnoreCase)
                || !File.Exists(path))
                throw new InvalidOperationException("请选择存在的 SOLIDWORKS VBA 宏工程（.swp）。");
            if (!IsName(module) || !IsName(procedure))
                throw new InvalidOperationException("请分别填写模块名和无参数过程名，例如 Module1 和 main。");
        }

        private static bool IsName(string value) => !string.IsNullOrEmpty(value)
            && Regex.IsMatch(value, @"\A[\p{L}][\p{L}\p{Nd}_]{0,254}\z");
    }

    // One DPAPI envelope per model. The URL is protected together with the key.
    internal sealed class SettingsStore
    {
        private readonly string directory;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();

        internal SettingsStore(string root)
        {
            directory = Path.Combine(root, "Settings");
        }

        private string PathFor(string id)
        {
            if (id != "solidworks" && id != "ds-flash" && id != "ds-pro" && id != "qwen3" && id != "local")
                throw new InvalidOperationException("未知的配置项。");
            return Path.Combine(directory, id + ".dat");
        }

        private T Load<T>(string id) where T : new()
        {
            string path = PathFor(id);
            if (!File.Exists(path)) return new T();
            byte[] bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), Encoding.UTF8.GetBytes(id),
                DataProtectionScope.CurrentUser);
            try { return json.Deserialize<T>(Encoding.UTF8.GetString(bytes)); }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        private void Write(string id, object value)
        {
            string path = PathFor(id);
            Directory.CreateDirectory(directory);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            byte[] bytes = Encoding.UTF8.GetBytes(json.Serialize(value));
            try
            {
                var encrypted = ProtectedData.Protect(bytes, Encoding.UTF8.GetBytes(id), DataProtectionScope.CurrentUser);
                File.WriteAllBytes(temp, encrypted);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                Array.Clear(bytes, 0, bytes.Length);
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        private static void CheckModel(string id)
        {
            if (id == "solidworks") throw new InvalidOperationException("无效的模型。");
        }

        internal Profile Model(string id)
        {
            CheckModel(id);
            return Load<Profile>(id);
        }

        internal void ClearModel(string id)
        {
            CheckModel(id);
            string path = PathFor(id);
            if (File.Exists(path)) File.Delete(path);
        }

        internal Profile SaveModel(string id, string endpoint, string newKey, bool deleteKey)
        {
            endpoint = (endpoint ?? "").Trim();
            newKey = (newKey ?? "").Trim();
            if (endpoint.Length > 2048 || endpoint.Any(char.IsWhiteSpace) || endpoint.Contains("\\")
                || !Uri.TryCreate(endpoint, UriKind.Absolute, out Uri url)
                || (url.Scheme != "https" && url.Scheme != "http") || url.Host.Length == 0
                || url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0)
                throw new InvalidOperationException("请输入有效的 HTTP(S) 地址，不含查询参数、账号或密码。");
            if (newKey.Length > 8192 || newKey.Any(char.IsControl))
                throw new InvalidOperationException("请检查 API Key 的长度和格式。");
            var old = Model(id);
            if (!deleteKey && newKey.Length == 0 && old.key.Length > 0 && old.endpoint != endpoint)
                throw new InvalidOperationException("修改 API 地址时，请重新输入密钥或勾选删除原密钥。");
            var profile = new Profile { endpoint = endpoint,
                key = deleteKey ? "" : newKey.Length > 0 ? newKey : old.key };
            Write(id, profile);
            return profile;
        }

        internal MacroConfig Macro() => Load<MacroConfig>("solidworks");
        internal void SaveMacro(MacroConfig macro) { macro.Validate(); Write("solidworks", macro); }
    }
}
