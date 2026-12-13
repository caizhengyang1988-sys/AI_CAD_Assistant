using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace CadAssistant
{
    internal sealed class ChatLine
    {
        public string role { get; set; }
        public string content { get; set; }
    }

    internal sealed class ChatError : Exception
    {
        internal bool Incomplete { get; }
        internal bool Transient { get; }
        internal ChatError(string message, bool incomplete=false, bool transient=false) : base(message)
        { Incomplete=incomplete; Transient=transient; }
    }

    // Chat messages never select a CAD operation or an HTTP destination.
    internal static class ChatProtocol
    {
        internal static string Url(Profile p)
        {
            var o = p.options;
            string root = p.endpoint.TrimEnd('/');
            var uri = new Uri(root);
            bool bare = uri.AbsolutePath == "/";
            if (o.protocol == "gemini")
            {
                if (!o.exact && !root.EndsWith(":generateContent") && !root.EndsWith(":streamGenerateContent"))
                {
                    if (bare) root += "/v1beta";
                    root += "/models/" + Uri.EscapeDataString(o.modelId) +
                        (o.stream ? ":streamGenerateContent" : ":generateContent");
                }
                return root.EndsWith(":streamGenerateContent") ? root + "?alt=sse" : root;
            }
            if (o.exact) return p.endpoint;
            string suffix = o.protocol == "responses" ? "/responses" :
                o.protocol == "anthropic" ? "/messages" : "/chat/completions";
            if (root.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return root;
            if (o.protocol == "anthropic" && !root.EndsWith("/v1")) root += "/v1";
            else if (bare && uri.Host != "api.deepseek.com") root += "/v1";
            return root + suffix;
        }

        private static void Sampling(Map args, ModelOptions o)
        {
            if (o.temperature.HasValue) args["temperature"] = o.temperature;
            if (o.topP.HasValue) args[o.protocol == "gemini" ? "topP" : "top_p"] = o.topP;
        }

        private static Map Body(ModelOptions o, ChatLine[] lines, bool probe, string instructions)
        {
            var data = new Map();
            string system = probe ? "" : (instructions ?? o.system ?? "").Trim();
            if (o.protocol == "gemini")
            {
                data["contents"] = lines.Select(m => new { role = m.role == "user" ? "user" : "model",
                    parts = new[] { new { text = m.content } } }).ToArray();
                if (system.Length > 0) data["systemInstruction"] = new { parts = new[] { new { text = system } } };
                var config = new Map();
                Sampling(config, o);
                if (o.maxTokens.HasValue) config["maxOutputTokens"] = o.maxTokens;
                if (config.Count > 0) data["generationConfig"] = config;
                return data;
            }
            data["model"] = o.modelId;
            data["stream"] = o.stream;
            bool thinking = o.protocol == "chat" && o.thinking != "default" && o.thinking != "disabled";
            if (!thinking) Sampling(data, o);
            if (o.protocol == "responses")
            {
                data["input"] = lines;
                data["store"] = false;
                if (system.Length > 0) data["instructions"] = system;
                if (o.maxTokens.HasValue) data["max_output_tokens"] = o.maxTokens;
            }
            else if (o.protocol == "anthropic")
            {
                data["messages"] = lines;
                data["max_tokens"] = o.maxTokens ?? 4096;
                if (system.Length > 0) data["system"] = system;
            }
            else
            {
                var messages = lines.ToList();
                if (system.Length > 0) messages.Insert(0, new ChatLine { role = "system", content = system });
                data["messages"] = messages;
                if (o.maxTokens.HasValue) data["max_tokens"] = o.maxTokens;
                if (o.thinking != "default")
                {
                    data["thinking"] = new { type = thinking ? "enabled" : "disabled" };
                    if (thinking) data["reasoning_effort"] = o.thinking;
                }
            }
            return data;
        }

        internal static HttpRequestMessage Request(Profile p, ChatLine[] lines, bool probe, WebSearch search, object[] continuation = null, string instructions = null, string previewPng = null)
        {
            p.RequireApi();
            var o = p.options;
            string auth = o.auth;
            if (auth == "auto") auth = o.protocol == "anthropic" ? "x-api-key" :
                o.protocol == "gemini" ? "x-goog-api-key" : "bearer";
            var target = new Uri(Url(p));
            var request = new HttpRequestMessage(HttpMethod.Post, target);
            if (auth != "none" && p.key.Length > 0)
            {
                if (auth == "bearer") request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", p.key);
                else request.Headers.Add(auth, p.key);
            }
            if (o.protocol == "anthropic") request.Headers.Add("anthropic-version", "2023-06-01");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(o.stream ? "text/event-stream" : "application/json"));
            request.Headers.ExpectContinue = false;
            var body = Body(o, lines, probe, instructions);
            // Structured output is negotiated only on the known planner endpoint.
            if (!probe && !string.IsNullOrWhiteSpace(instructions) && o.protocol == "chat" &&
                target.GetLeftPart(UriPartial.Authority) == "https://api.deepseek.com")
                body["response_format"] = new { type = "json_object" };
            if(previewPng!=null){
                if(lines.Length!=1||probe||continuation!=null||string.IsNullOrWhiteSpace(instructions)||!previewPng.StartsWith("data:image/png;base64,",StringComparison.Ordinal))
                    throw new InvalidOperationException("几何图像请求格式无效。");
                var b64=previewPng.Substring("data:image/png;base64,".Length);
                var text=lines[0].content;
                switch(o.protocol){
                    case "responses":
                        body["input"]=new[]{new{role="user",content=new object[]{new{type="input_text",text},new{type="input_image",image_url=previewPng}}}};break;
                    case "gemini":
                        body["contents"]=new[]{new{role="user",parts=new object[]{new{text},new{inlineData=new{mimeType="image/png",data=b64}}}}};break;
                    case "anthropic":
                        body["messages"]=new[]{new{role="user",content=new object[]{new{type="image",source=new{type="base64",media_type="image/png",data=b64}},new{type="text",text}}}};break;
                    default:
                        body["messages"]=new object[]{new{role="system",content=instructions},new{role="user",content=new object[]{new{type="text",text},new{type="image_url",image_url=new{url=previewPng}}}}};break;
                }
            }
            if (continuation == null) search.Configure(body);
            else
            {
                // The tool response is always paired with its original assistant call.
                // Do not advertise additional tools during the final answer.
                var history = (IEnumerable<ChatLine>)body["messages"];
                body["messages"] = history.Cast<object>().Concat(continuation).ToArray();
            }
            request.Content = new StringContent(new JavaScriptSerializer{MaxJsonLength=4200000}.Serialize(body),
                Encoding.UTF8, "application/json");
            return request;
        }

        internal static object Get(object obj, string key)
        {
            return obj is Map m && m.TryGetValue(key, out object item) ? item : null;
        }
        internal static object[] Items(object obj) => obj as object[] ?? Array.Empty<object>();
        internal static string Text(object obj, string key) => Get(obj,key) as string ?? "";
        private static string Blocks(object items) => string.Concat(Items(items)
            .Where(x => Text(x,"type") == "text" || Text(x,"type") == "output_text")
            .Select(x => Text(x,"text")));

        // Keep the optional provider display stream separate from answer text, tools and history.
        internal static string Decode(string protocol, string raw, WebSearch search, out bool done, out string warning, Action<string> display = null)
        {
            done = false;
            warning = null;
            if (raw.Trim() == "[DONE]") { done = true; return ""; }
            Map obj;
            try { obj = new JavaScriptSerializer().DeserializeObject(raw) as Map; }
            catch { throw new ChatError("响应不是有效的 JSON。请核对 API 地址和接口格式。"); }
            if (obj == null) throw new ChatError("响应格式无法识别，请检查协议。");
            var type = Text(obj,"type");
            if (Get(obj,"error") != null || type == "error" || type == "response.failed")
                throw new ChatError("服务端返回错误，请检查模型 ID、权限及参数。");
            search.Observe(obj);
            if (protocol == "anthropic")
            {
                if (type == "message_stop") done = true;
                var delta = Get(obj,"delta");
                if (Text(delta,"stop_reason") == "max_tokens" || Text(obj,"stop_reason") == "max_tokens")
                    warning = "已达输出上限，请提高最大输出 Token 数。";
                return type == "content_block_delta" && Text(delta,"type") == "text_delta" ?
                    Text(delta,"text") : Blocks(Get(obj,"content"));
            }
            if (protocol == "responses")
            {
                if (type == "response.reasoning_summary_text.delta") display?.Invoke(Text(obj,"delta"));
                if (type == "response.completed") { done = true; return ""; }
                if (type == "response.incomplete" || Text(obj,"status") == "incomplete")
                    warning = "回答不完整，请检查输出上限或服务端限制。";
                if (type == "response.output_text.delta" || type == "response.refusal.delta") return Text(obj,"delta");
                return string.Concat(Items(Get(obj,"output")).Select(x => Blocks(Get(x,"content"))));
            }
            if (protocol == "gemini")
            {
                object candidate = Items(Get(obj,"candidates")).FirstOrDefault();
                if (Text(candidate,"finishReason") == "MAX_TOKENS") warning = "已达输出上限，请调整最大输出 Token 数。";
                if (Text(candidate,"finishReason") != "") done = true;
                return string.Concat(Items(Get(Get(candidate,"content"),"parts"))
                    .Where(x => !true.Equals(Get(x,"thought"))).Select(x => Text(x,"text")));
            }
            object first = Items(Get(obj, "choices")).FirstOrDefault();
            if (Text(first,"finish_reason") == "length") warning = "回答达到长度限制，请增大输出上限。";
            if (Text(first,"finish_reason") == "tool_calls" && !search.Requested)
                throw new ChatError("服务返回了未启用的工具调用，本次未执行。");
            if (Text(first,"finish_reason") == "stop" || Text(first,"finish_reason") == "tool_calls") done = true;
            var payload = Get(first, "delta") ?? Get(first, "message");
            string detail = Text(payload, "reasoning_content");
            if (detail.Length > 0) display?.Invoke(detail);
            var content = Get(payload, "content");
            return content as string ?? (content is object[] ? Blocks(content) : Text(payload,"refusal"));
        }
    }
}
