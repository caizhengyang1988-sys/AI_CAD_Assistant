// Development only. Speak stdio to either the Windows EXE or the cross-platform
// test host. The client is never linked into the app and receives no API key.
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {createHash} from 'node:crypto';
import {resolve} from 'node:path';
import {Client} from '@modelcontextprotocol/client';
import {StdioClientTransport} from '@modelcontextprotocol/client/stdio';

const readJson = path => JSON.parse(readFileSync(new URL(path,import.meta.url),'utf8'));
const {version} = readJson('../../runtime/package.json');
const cube = readJson('../Plans/cube.json');
const target = resolve(process.argv[2] || 'artifacts/win-x64/AI_CAD_Assistant.exe');
const dotnet = target.endsWith('.dll');
const protocol = '2026-07-28';
for (const mode of ['legacy', 'auto', {pin:protocol}]) {
  const client = new Client({name:'cad-compat',version},{versionNegotiation:{mode}});
  const transport = new StdioClientTransport({
    command:dotnet?'dotnet':target,
    args:dotnet?[target,'--cad-mcp']:['--cad-mcp']
  });
  try {
    await client.connect(transport);
    const negotiated = client.getNegotiatedProtocolVersion();
    assert.equal(negotiated,mode==='legacy'?'2025-11-25':protocol);
    assert.equal(client.getServerVersion().name,'cad-tools');
    if (!dotnet) assert.equal(client.getServerVersion().version,version);
    const {tools} = await client.listTools();
    assert.deepEqual(tools.map(t=>t.name).sort(),
      ['design.review','geometry.calculate','kb.lookup','plan.validate','script.preview']);
    assert.ok(tools.every(t=>t.annotations.readOnlyHint && t.annotations.openWorldHint===false));
    async function call(name,args) {
      const result = await client.callTool({name,arguments:args});
      assert.equal(result.isError,false,name);
      assert.equal(result.content[0].type,'text');
      return result.content[0].text;
    }
    assert.match(await call('kb.lookup',{key:'units'}),/25\.4/);
    assert.equal(await call('geometry.calculate',{expression:'100*sin(30)'}),'50');
    const design = JSON.stringify(cube.design);
    assert.equal(JSON.parse(await call('design.review',{design})).title,cube.design.title);
    const input = {design,geometry:JSON.stringify(cube.geometry)};
    const validation = JSON.parse(await call('plan.validate',input));
    assert.equal(validation.bodies,1);
    const script = await call('script.preview',input);
    assert.match(script,/FeatureExtrusion3/);
    assert.equal(createHash('sha256').update(script,'ascii').digest('hex'),validation.hash);
    const bad = await client.callTool({name:'geometry.calculate',arguments:{expression:'1/0'}});
    assert.equal(bad.isError,true);
    assert.equal(await call('geometry.calculate',{expression:'3+4'}),'7');
    console.log('PASS official MCP client',mode.pin?'pinned':mode,negotiated,
      'all 5 tools, matching script hash and recovery after invalid input');
  } finally {
    await client.close();
  }
}
