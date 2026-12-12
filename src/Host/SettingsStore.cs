using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CadAssistant
{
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

        internal void ValidateForRun()
        {
            if (!string.Equals(Path.GetExtension(path), ".swb", StringComparison.OrdinalIgnoreCase))
            {
                Validate();
                return;
            }
            if (!Path.IsPathRooted(path) || !File.Exists(path) || !IsName(procedure) ||
                !(IsName(module) || (module == "" && procedure == "main")))
                throw new InvalidOperationException("SWBasic 文件或入口无效。请检查文件和无参数 main 过程。");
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
            if (id != "solidworks" && id != "permissions" && !IsModelId(id))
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

        private static bool Preset(string id) => id == "ds-flash" || id == "ds-pro";

        private static bool IsModelId(string id) => Preset(id) || id == "qwen3" || id == "local"
            || Regex.IsMatch(id ?? "", @"\Am-[0-9a-f]{32}\z");

        internal Profile Model(string id)
        {
            if (!IsModelId(id)) throw new InvalidOperationException("未知的模型。");
            if (!Preset(id) && !File.Exists(PathFor(id))) throw new InvalidOperationException("模型已删除，请重新选择。");
            var profile = Load<Profile>(id);
            profile.options = profile.options ?? ModelOptions.Defaults(id);
            if (Preset(id) && string.IsNullOrWhiteSpace(profile.endpoint))
                profile.endpoint = "https://api.deepseek.com";
            profile.contextId = profile.contextId ?? id;
            return profile;
        }

        // Individual records may be undecryptable after a Windows account move.
        // Keep the rest of the catalog usable without replacing any saved key.
        private object CatalogItem(string id, out long created)
        {
            try
            {
                var p = Model(id);
                created = p.created;
                return p.View(id);
            }
            catch (Exception e) when (e is CryptographicException || e is IOException ||
                e is ArgumentException || e is UnauthorizedAccessException)
            {
                created = long.MaxValue;
                var options = Preset(id) ? ModelOptions.Defaults(id) :
                    new ModelOptions { name = "无法读取 · " + id.Substring(0, Math.Min(9, id.Length)) };
                return new { id, options, endpoint = "", hasKey = false, unavailable = true };
            }
        }

        internal object[] Catalog()
        {
            var items = new System.Collections.Generic.List<object>();
            foreach (var id in new[] { "ds-flash", "ds-pro" }) items.Add(CatalogItem(id, out _));
            if (Directory.Exists(directory))
            {
                var ids = Directory.EnumerateFiles(directory, "*.dat").Select(Path.GetFileNameWithoutExtension)
                    .Where(id => IsModelId(id) && !Preset(id));
                items.AddRange(ids.Select(id => {
                    object item = CatalogItem(id, out long created);
                    return new { item, created };
                }).OrderBy(x => x.created).Select(x => x.item));
            }
            return items.ToArray();
        }

        internal void ClearModel(string id)
        {
            if (!IsModelId(id)) throw new InvalidOperationException("未知的模型。");
            if (Directory.Exists(directory)) File.Delete(PathFor(id));
        }

        // Testing an edited configuration is transient. Credentials are never
        // carried over to a changed endpoint without an explicit replacement.
        internal Profile Prepare(ModelInput input)
        {
            var old = string.IsNullOrEmpty(input.model) ? new Profile() : Model(input.model);
            string address = (input.endpoint ?? "").Trim();
            string key = (input.key ?? "").Trim();
            if (key.Length == 0 && !input.deleteKey && old.key.Length > 0)
            {
                if (old.endpoint != address)
                    throw new InvalidOperationException("更换地址时，请重新输入密钥或勾选删除旧密钥。");
                key = old.key;
            }
            var next = new Profile { endpoint = address, key = input.deleteKey ? "" : key, options = input.options,
                created = old.created == 0 ? DateTime.UtcNow.Ticks : old.created };
            next.Validate();
            bool same = old.contextId != input.model && old.endpoint == next.endpoint && old.options?.modelId == next.options.modelId
                && old.options?.protocol == next.options.protocol && old.options?.exact == next.options.exact;
            next.contextId = same ? old.contextId : Guid.NewGuid().ToString("N");
            return next;
        }

        internal object SaveModel(ModelInput input)
        {
            var profile = Prepare(input);
            string id = string.IsNullOrEmpty(input.model) ? "m-" + Guid.NewGuid().ToString("N") : input.model;
            Write(id, profile);
            return profile.View(id);
        }

        internal ExecutionPolicy Permissions() => Load<ExecutionPolicy>("permissions");
        internal void SavePermissions(ExecutionPolicy value) => Write("permissions", value);

        internal MacroConfig Macro() => Load<MacroConfig>("solidworks");
        internal void SaveMacro(MacroConfig macro) { macro.Validate(); Write("solidworks", macro); }
    }
}
