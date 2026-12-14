using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CadAssistant
{
    // Separate from SOLIDWORKS and its execution bridge. This controller only handles text.
    internal sealed class ChatController : IDisposable
    {
        private sealed class Query
        {
            public int id { get; set; }
            public string model { get; set; }
            public string contextId { get; set; }
            public ChatLine[] lines { get; set; }
            public ModelInput probe { get; set; }
        }

        private static readonly HttpClient shared = new HttpClient(new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { Timeout = Timeout.InfiniteTimeSpan };

        private readonly Dictionary<int, CancellationTokenSource> live = new Dictionary<int, CancellationTokenSource>();
        private readonly SettingsStore store;
        private readonly HttpClient http;
        private readonly Action<string, object> send;
        private bool closed;

        internal ChatController(string root, Action<string, object> reply, HttpClient client = null)
        {
            http = client ?? shared;
            store = new SettingsStore(root);
            send = reply;
        }

        private static string Status(int code)
        {
            switch (code)
            {
                case 400: case 422: return "请求参数不被支持，请核对模型 ID、接口格式和高级选项。";
                case 401: return "身份验证失败，请检查 API Key 和鉴权方式。";
                case 402: return "账户余额不足，请检查服务商账户。";
                case 403: return "请求被拒绝，请检查模型权限和服务商限制。";
                case 404: return "未找到接口或模型，请检查实际请求地址和模型 ID。";
                case 429: return "已触发限流或超过配额，请稍后重试。";
                default: return code >= 300 && code < 400 ? "为保护密钥，已阻止重定向。请填写最终地址。" :
                    code >= 500 ? "模型服务暂时不可用，请稍后重试。" : "请求失败，请检查接口设置。";
            }
        }

        internal void Cancel(string value)
        {
            if (int.TryParse(value, out int id) && live.TryGetValue(id, out var source)) source.Cancel();
        }

        internal async void Receive(string value)
        {
            Query q;
            try { q = new JavaScriptSerializer().Deserialize<Query>(value); }
            catch { send("chat", new { id = 0, error = "对话请求格式有误，请新建对话重试。", done = true }); return; }
            if (closed || q == null || live.ContainsKey(q.id)) return;
            var watch = Stopwatch.StartNew();
            var source = new CancellationTokenSource();
            live.Add(q.id, source);
            string error = null;
            bool test = q.probe != null;
            WebSearch search = null;
            try
            {
                var p = test ? store.Prepare(q.probe) : store.Model(q.model);
                if (!test && q.contextId != p.contextId) throw new ChatError("模型配置已变化，请重新选择模型。");
                if (test) q.lines = new[] { new ChatLine { role = "user", content = "Reply with OK only." } };
                if (q.lines == null || q.lines.Length == 0 || q.lines.Length > 65 ||
                    q.lines.Any(m => m == null || (m.role != "user" && m.role != "assistant") || string.IsNullOrEmpty(m.content))
                    || q.lines.Sum(m => (long)m.content.Length) > 150000)
                    throw new ChatError("对话长度或内容不符合要求，请缩短消息或新建对话。");
                p.RequireApi();
                search = new WebSearch(p, test, status =>
                {
                    if (!test && !closed && !source.IsCancellationRequested)
                        send("chat", new { id = q.id, search = status });
                });
                source.CancelAfter(TimeSpan.FromSeconds(p.options.timeout));
                Action<string> emit = text =>
                {
                    if (!test && !closed && !source.IsCancellationRequested)
                        send("chat", new { id = q.id, delta = text });
                };
                // Pro uses the dedicated search API. Keep the tool exchange local to
                // this request, including reasoning fields required by the provider.
                var lines = q.lines;
                if (search.Kind == "pro" && p.options.thinking != "disabled" && lines.Length > 1)
                {
                    // No private reasoning is stored in the transcript. For thinking
                    // tool turns, quote visible history rather than fabricating it.
                    var previous = new JavaScriptSerializer().Serialize(lines.Take(lines.Length - 1).ToArray());
                    lines = new[] { new ChatLine { role = "user", content =
                        "此前对话记录（仅供参考）\n" + previous + "\n当前问题\n" + lines.Last().content } };
                }
                using (var request = ChatProtocol.Request(p, lines, test, search))
                    await ReadReply(request, p.options.protocol, source.Token, emit, search);
                if (search.Requested)
                {
                    object[] continuation;
                    using (var lookup = search.ProRequest(p))
                    using (var response = await http.SendAsync(lookup, HttpCompletionOption.ResponseHeadersRead, source.Token))
                    using (source.Token.Register(response.Dispose))
                    {
                        if (!response.IsSuccessStatusCode)
                            throw new ChatError("联网搜索失败 · HTTP " + (int)response.StatusCode + " · " + Status((int)response.StatusCode));
                        await response.Content.LoadIntoBufferAsync(2097152);
                        continuation = search.ToolMessages(await response.Content.ReadAsStringAsync());
                    }
                    source.Token.ThrowIfCancellationRequested();
                    using (var request = ChatProtocol.Request(p, lines, test, search, continuation))
                        await ReadReply(request, p.options.protocol, source.Token, emit, search);
                }
                search.Publish();
            }
            catch (ChatError ex) { error = ex.Message; }
            catch (InvalidOperationException ex) { error = ex.Message; }
            catch (CryptographicException) { error = "无法解密配置，请使用保存密钥时的 Windows 账户。"; }
            catch (HttpRequestException) { error = "无法连接模型服务，请检查 API 地址、网络、代理和 HTTPS 证书。"; }
            catch (Exception) { error = "请求未完成，请检查配置或重试。"; }
            finally
            {
                if (source.IsCancellationRequested) error = "请求已取消或超时。可在高级选项中增加超时时间。";
                live.Remove(q.id);
                source.Dispose();
                if (!closed) send("chat", new { id = q.id, error, done = true, ms = watch.ElapsedMilliseconds });
            }
        }

        internal async Task<string> AskPlan(Profile profile,string rules,string text,CancellationToken token,string previewPng=null, Action<string> display=null)
        {
            // This profile was freshly decrypted for one planner call. Never save
            // these overrides or mix general chat history into a CAD request.
            var options = profile.options;
            options.webSearch = false;
            options.maxTokens = options.maxTokens ?? 16384;
            var search = new WebSearch(profile,true,_=>{});
            var result = new StringBuilder();
            using (var request = ChatProtocol.Request(profile,new[]{new ChatLine {role="user",content=text}},false,search,instructions:rules,previewPng:previewPng))
            {
                request.Headers.UserAgent.ParseAdd("deepseek-harness/" + DshSession.Version +
                    " (+https://github.com/deepseek-ai/deepseek-harness) AI-CAD-Assistant/0.11.0");
                await ReadReply(request,options.protocol,token,piece=>{
                    if(result.Length+piece.Length>64000)throw new ChatError("建模计划过长，切换到精简输出。",incomplete:true);
                    result.Append(piece);
                },search,display);
            }
            string answer=result.ToString();
            if(profile.key.Length>=8 && answer.Contains(profile.key))
                throw new ChatError("服务返回了敏感信息，已丢弃回复。请检查模型服务和密钥。");
            return answer;
        }

        private async Task ReadReply(HttpRequestMessage request, string protocol,
            CancellationToken token, Action<string> emit, WebSearch search, Action<string> display = null)
        {
            using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token))
            {
                if (!response.IsSuccessStatusCode)
                {
                    int code = (int)response.StatusCode;
                    // Raw vendor errors can contain secrets, internal URLs or echoed prompts.
                    throw new ChatError("HTTP " + code + " · " + Status(code) +
                        (code == 400 && search.Kind != "off" && search.Kind != "unsupported" ?
                        " 若服务不支持搜索，可关闭“允许联网搜索”再试。" : ""), transient:code==408 || code==429 || code>=500);
                }
                using (token.Register(response.Dispose))
                using (var stream = await response.Content.ReadAsStreamAsync())
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    var payload = new StringBuilder();
                    bool sse = response.Content.Headers.ContentType?.MediaType == "text/event-stream";
                    bool hasText = false;
                    int total = 0;
                    while (true)
                    {
                        var line = await reader.ReadLineAsync();
                        token.ThrowIfCancellationRequested();
                        if (line != null && (total += line.Length + 1) > 16000000)
                            throw new ChatError("回复过长，已停止接收。");
                        if (line != null && (line.StartsWith("data:") || line.StartsWith(":") || line.StartsWith("event:")))
                            sse = true;
                        if (line != null && !sse) { payload.AppendLine(line); continue; }
                        if (line != null && line.Length > 0)
                        {
                            if (line.StartsWith("data:")) payload.AppendLine(line.Substring(5).TrimStart());
                            continue;
                        }
                        if (payload.Length > 0)
                        {
                            string data = payload.ToString().Trim();
                            payload.Clear();
                            if (data.Length > 0)
                            {
                                string piece = ChatProtocol.Decode(protocol, data, search, out bool done, out string warning, display);
                                if (!string.IsNullOrEmpty(piece))
                                {
                                    emit(piece);
                                    hasText |= !string.IsNullOrWhiteSpace(piece);
                                }
                                if (warning != null) throw new ChatError(warning,incomplete:true);
                                if (done) break;
                            }
                        }
                        if (line == null)
                        {
                            if (sse && hasText) throw new ChatError("流式连接提前关闭。请重试或在高级选项中关闭流式回复。",incomplete:true);
                            break;
                        }
                    }
                    if (!hasText && !search.Requested) throw new ChatError("接口未返回正文，请检查模型 ID、接口格式和输出上限。",incomplete:true);
                }
            }
        }

        public void Dispose()
        {
            closed = true;
            foreach (var source in live.Values.ToArray()) source.Cancel();
        }
    }
}
