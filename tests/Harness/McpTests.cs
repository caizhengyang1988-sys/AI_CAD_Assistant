using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static CadAssistant.ChatProtocol;
using static CadAssistant.Tests;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace CadAssistant
{
    internal static class McpTests
    {
        // Serialize at both ends to check the exact JSON exchanged with external clients.
        private static Map Send(string method, object args, bool legacy = false)
        {
            var request = new { jsonrpc = "2.0", id = "test", method, @params = args };
            var answer = CadKnowledge.Answer((Map)Json.DeserializeObject(Json.Serialize(request)), legacy);
            var packet = (Map)Json.DeserializeObject(Json.Serialize(answer));
            Require(Text(packet, "id") == "test" && Text(packet, "jsonrpc") == "2.0", "MCP envelope");
            return packet;
        }

        private static int ErrorCode(Map packet) => Convert.ToInt32(Get(Get(packet, "error"), "code"));

        internal static async Task RunAll()
        {
            var meta = new Map {
                { "io.modelcontextprotocol/protocolVersion", "2026-07-28" },
                { "io.modelcontextprotocol/clientCapabilities", new Map() }
            };
            var discover = Get(Send("server/discover", new { _meta = meta }), "result");
            Require(Text(discover, "resultType") == "complete" &&
                Items(Get(discover, "supportedVersions")).Contains("2026-07-28") &&
                Get(Get(discover, "capabilities"), "tools") is Map &&
                Text(Get(Get(discover, "_meta"), "io.modelcontextprotocol/serverInfo"), "name") == "cad-tools", "MCP discovery");
            var list = Get(Send("tools/list", new { _meta = meta }), "result");
            foreach (var reply in new[] { discover, list })
                Require(Text(reply, "cacheScope") == "private" && Get(reply, "ttlMs") != null &&
                    Convert.ToInt32(Get(reply, "ttlMs")) == 0, "MCP discovery and list require cache metadata");
            var tools = Items(Get(list, "tools"));
            Require(tools.Length == 5 && tools.All(t => Equals(Get(Get(t, "annotations"), "readOnlyHint"), true)), "read-only tools");
            var call = Get(Send("tools/call", new { _meta = meta, name = "geometry.calculate", arguments = new { expression = "2*5" } }), "result");
            Require(Text(Items(Get(call, "content")).Single(), "text") == "10" && Text(call, "resultType") == "complete", "stateless call");
            Require(ErrorCode(Send("tools/call", new { _meta = meta, name = "cad.run", arguments = new { } })) == -32602, "no script execution");
            var extra = Get(Send("tools/call", new { _meta = meta, name = "geometry.calculate", arguments = new { expression = "1", extra = true } }), "result");
            Require(Equals(Get(extra, "isError"), true), "reject undeclared input");
            Require(ErrorCode(Send("tools/list", new { })) == -32602, "metadata required");
            meta["io.modelcontextprotocol/protocolVersion"] = "2099-01-01";
            Require(ErrorCode(Send("server/discover", new { _meta = meta })) == -32022, "unknown protocol");
            foreach (string version in new[] { "2024-11-05", "2025-03-26", "2025-06-18", "2025-11-25" })
            {
                var init = Get(Send("initialize", new { protocolVersion = version }), "result");
                Require(Text(init, "protocolVersion") == version, "legacy handshake " + version);
            }
            var oldList = Get(Send("tools/list", new { }, true), "result");
            Require(Items(Get(oldList, "tools")).Length == 5 && Get(oldList, "resultType") == null && Get(oldList, "ttlMs") == null, "legacy response");
            using (var client = new McpClient(CancellationToken.None))
            {
                await client.Open();
                Require((await client.Call("kb.lookup", new { key = "units" })).Contains("25.4"), "stdio knowledge");
                string code = await client.Call("script.preview", new { design = Sample("cube", "design"), geometry = Sample("cube", "geometry") });
                Require(code.Contains("FeatureExtrusion3"), "stdio preview");
            }
            Console.WriteLine("PASS MCP 2026-07-28 discovery, five read-only tools, metadata validation, legacy handshake and stdio preview");
        }
    }
}
