"""Exercise a temporary read-only loopback endpoint with isolated CLI settings."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import threading

root = Path(__file__).resolve().parents[1]
test = root / 'TopSolid.Automation.Mcp.Host.Tests/bin/Release/net10.0/TopSolid.Automation.Mcp.Host.Tests.exe'
worker = root / 'TopSolid.Automation.Mcp.Tray/bin/Release/net10.0-windows/McpServer/TopSolid.Automation.Mcp.Server.AddIn.exe'


def probe(directory, fixture, live):
    url = fixture['url']
    cert = directory / 'localhost.pem'
    cert.write_text(fixture['pem'], encoding='ascii')
    env = dict(os.environ, CLAUDE_CONFIG_DIR=str(directory / 'claude'), CODEX_HOME=str(directory / 'codex'),
               TOPSOLID_MCP_TOKEN=fixture['token'], NODE_EXTRA_CA_CERTS=str(cert), SSL_CERT_FILE=str(cert),
               CODEX_CA_CERTIFICATE=str(cert), NO_PROXY='127.0.0.1,localhost', CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC='1',
               DISABLE_AUTOUPDATER='1', DISABLE_TELEMETRY='1')
    for key in ['ANTHROPIC_API_KEY', 'CLAUDE_CODE_OAUTH_TOKEN', 'OPENAI_API_KEY', 'CODEX_API_KEY']:
        env.pop(key, None)
    options = dict(env=env, cwd=directory, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=30)
    checks = {}
    if shutil.which('claude'):
        cfg = dict(type='http', url=url, headers={'Authorization': 'Bearer $' + '{TOPSOLID_MCP_TOKEN}'})
        setup = subprocess.run(['claude', 'mcp', 'add-json', '--scope', 'user', 'topsolid', json.dumps(cfg)], **options)
        checks['Claude Code configuration'] = setup.returncode == 0
        if not setup.returncode:
            result = subprocess.run(['claude', 'mcp', 'list'], **options)
            checks['Claude Code health'] = any('topsolid' in s and 'Connected' in s for s in result.stdout.splitlines())
    if shutil.which('codex'):
        home = Path(env['CODEX_HOME'])
        home.mkdir(exist_ok=True)
        (home / 'config.toml').write_text('[analytics]\nenabled=false\n[mcp_servers.topsolid]\n'
                                         f'url="{url}"\nbearer_token_env_var="TOPSOLID_MCP_TOKEN"\n', encoding='utf-8')
        result = subprocess.run(['codex', 'mcp', 'list', '--json'], **options)
        checks['Codex configuration'] = result.returncode == 0 and url in result.stdout
        messages = [
            dict(id=1, method="initialize", params=dict(clientInfo=dict(name="local_smoke", title="Local smoke", version="1"))),
            dict(method="initialized", params={}),
            dict(id=2, method="mcpServerStatus/list", params={}),
            dict(id=3, method="thread/start", params=dict(ephemeral=True, cwd=str(directory), sandbox="read-only")),
        ]
        payload = ''.join(json.dumps(dict(jsonrpc='2.0', **m)) + '\n' for m in messages)
        rows = []
        with subprocess.Popen(['codex', 'app-server'], cwd=directory, env=env, stdin=subprocess.PIPE,
                              stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True, encoding="utf-8") as server:
            completed = threading.Event()

            def receive():
                for line in server.stdout:
                    if line.startswith("{"):
                        row = json.loads(line)
                        rows.append(row)
                        if row.get("id") == 3:
                            thread = row.get("result", {}).get("thread", {}).get("id")
                            if not thread:
                                completed.set()
                                continue
                            tool = "topsolid_list_document_summaries" if live else "topsolid_search"
                            arguments = {"limit": 1} if live else {"query": "open documents"}
                            params = dict(server="topsolid", threadId=thread, tool=tool, arguments=arguments)
                            server.stdin.write(json.dumps(dict(jsonrpc="2.0", id=4, method="mcpServer/tool/call", params=params)) + "\n")
                            server.stdin.flush()
                        if all(any(r.get("id") == expected for r in rows) for expected in (2, 4)):
                            completed.set()

            reader = threading.Thread(target=receive, daemon=True)
            reader.start()
            server.stdin.write(payload)
            server.stdin.flush()
            completed.wait(35)
            server.stdin.close()
            try:
                server.wait(5)
            except subprocess.TimeoutExpired:
                server.kill()
            reader.join(2)
        checks['Codex discovery'] = any(r.get('id') == 2 and 'topsolid_search' in json.dumps(r.get('result')) for r in rows)
        reply = next((r.get('result') for r in rows if r.get('id') == 4), None) or {}
        checks['Codex live document list' if live else 'Codex search'] = (
            not reply.get('isError') and ('total' if live else 'topsolid_') in json.dumps(reply.get('content')))
    for label, passed in checks.items():
        print('PASS' if passed else 'FAIL', label)
    return bool(checks) and all(checks.values())


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--live', choices=['7.16', '7.17', '7.18', '7.19', '7.20'])
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(dir=root / 'artifacts', ignore_cleanup_errors=True) as temp:
        with subprocess.Popen([test, worker, args.live or '7.20', '--client-check'], cwd=root,
                              stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding='utf-8') as process:
            try:
                line = next(s for s in process.stdout if s.startswith('TEST-ENDPOINT '))
                passed = probe(Path(temp), json.loads(line.partition(' ')[2]), args.live)
            finally:
                process.communicate('\n', timeout=15)
            raise SystemExit(int(not passed or process.returncode != 0))
