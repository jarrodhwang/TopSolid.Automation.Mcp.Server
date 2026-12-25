# Connect a development client

## Install

Use Windows x64 with licensed TopSolid, .NET Framework 4.8 and the x64 .NET 10 Desktop Runtime. Install ASP.NET Core Runtime 10 x64 for the server component. Run the versioned MSI and select **MCP Server and tray manager**, **AI Studio**, or both. Each selection includes the worker it needs. Studio alone uses local stdio.

Open TopSolid in the same Windows session and wait for it to finish loading. Open **TopSolid MCP Server Manager** from Start. Closing its window hides it in the notification area. Double-click the icon to reopen it. Use **Stop and exit** before changing installed features.

## Configure HTTPS

1. Select a server certificate from Current User → Personal. It needs a private key, a valid time range, server authentication and a subject alternative name matching the client URL. The client must trust the issuer. For a local development machine with the .NET SDK, `dotnet dev-certs https --trust` can create and trust a localhost development certificate. Use `https://localhost:7443/mcp` with that certificate.
2. Keep the default loopback binding for local use. For LAN or VPN access, enter the specific private IPv4 address of the TopSolid PC and use a certificate for the workstation DNS name. Restrict inbound firewall access to intended clients. The installer makes no firewall or trust-store changes. The manager binds one address at a time.
3. Choose the running instance. Automatic selection requires exactly one TopSolid process. If multiple processes run, select the intended PID and use distinct TopSolid pipe names. Stop and refresh after restarting TopSolid.
4. On **Client permissions**, enter a unique name, click **Issue credential** and copy the one-time value to the client’s secret store. Use a different credential for each client. Only the hash is saved. Set the environment variable used below in the client process, outside any shared file.
5. Start with **ReadOnly**. **Confirm** presents proposed changes on the TopSolid PC. **Trusted** assigns Deny, Confirm or Allow to each effect. New trusted rules default to Deny. A change with multiple effects needs all of them. **Save and start** persists settings in `%LOCALAPPDATA%\TopSolid MCP\settings.json`. Stop the server before changing settings or revoking a credential. Restart after editing.

## Client configuration examples

Codex discovery, search and a live 7.20 empty document list query passed. The Claude Code health check also passed with a temporary trusted test certificate and read-only credentials on loopback. VS Code and Cursor are configuration examples pending verification. Replace localhost with the certificate hostname for private network access. Set TOPSOLID_MCP_TOKEN in the application environment before launching the client. Do not commit populated tokens.

### Codex

Add to the user config.toml, following the [Codex MCP guide](https://learn.chatgpt.com/docs/extend/mcp?surface=cli).

```toml
[mcp_servers.topsolid]
url = "https://localhost:7443/mcp"
bearer_token_env_var = "TOPSOLID_MCP_TOKEN"
```

### Claude Code and VS Code with GitHub Copilot

Use the portable .mcp.json format documented by [Claude Code](https://code.claude.com/docs/en/mcp) and the [Copilot harness](https://code.visualstudio.com/docs/agent-customization/mcp-servers). Store separate values in each client environment. For VS Code’s editor-managed .vscode/mcp.json format, use a top-level `servers` key and `${env:TOPSOLID_MCP_TOKEN}` instead.

```json
{
  "mcpServers": {
    "topsolid": {
      "type": "http",
      "url": "https://localhost:7443/mcp",
      "headers": { "Authorization": "Bearer ${TOPSOLID_MCP_TOKEN}" }
    }
  }
}
```

### Cursor

Use [Cursor’s MCP configuration](https://cursor.com/docs/context/mcp) in the user .cursor/mcp.json. Check the installed version’s variable expansion before connecting.

```json
{
  "mcpServers": {
    "topsolid": {
      "url": "https://localhost:7443/mcp",
      "headers": { "Authorization": "Bearer ${env:TOPSOLID_MCP_TOKEN}" }
    }
  }
}
```

### Other clients and diagnostics

Select Streamable HTTP, enter the same HTTPS URL and set the Authorization header to Bearer followed by a space and the issued credential. The endpoint accepts POST. Browser origins are rejected. The older /topsolid/ endpoint is a separate WebSocket relay. HTTP 401 means the credential is missing or invalid. For certificate errors check the name, chain and expiration. Never turn off certificate verification.

Test a local connection from PowerShell with the credential already in the environment.

```powershell
$headers = @{ Authorization = "Bearer $env:TOPSOLID_MCP_TOKEN"; Accept = "application/json, text/event-stream"; "MCP-Protocol-Version" = "2025-11-25" }
$endpoint = "https://localhost:7443/mcp"
function Invoke-TopSolidRequest($Message) {
    Invoke-RestMethod -Method Post -Uri $endpoint -Headers $headers -ContentType 'application/json' -Body $Message
}
Invoke-TopSolidRequest '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","clientInfo":{"name":"check","version":"1"},"capabilities":{}}}'
Invoke-TopSolidRequest '{"jsonrpc":"2.0","method":"notifications/initialized"}'
Invoke-TopSolidRequest '{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"topsolid_get_status","arguments":{}}}'
```

## Workflows

Check the returned connection status and version. A successful HTTP request can still report a disconnected TopSolid instance. Try **List my open documents and identify unsaved revisions**. For a less common operation use `topsolid_search` with a query, `topsolid_describe` with an exact ID and `topsolid_run` with that ID and arguments.

A batch accepts up to 16 inspection requests or parameter edits on independent document groups. Send the following as arguments to `topsolid_batch`.

```json
{"items":[{"id":"topsolid_list_document_summaries"},{"id":"topsolid_get_active_document"}]}
```

To test a change, use a disposable document, an editable real Length parameter and a Confirm client. Replace both revision IDs and the element number with values read from the current document. Send these arguments to `topsolid_run` with a fresh request ID. This example requests 3 mm in SI units. Review the exact target and values in the tray. Saving is separate.

```json
{
  "requestId":"unique-test-id",
  "id":"topsolid_set_parameter_value",
  "arguments":{"documentId":"REVISION","element":{"documentId":"REVISION","id":1},"valueType":"Real","unitType":"Length","realValueSI":0.003}
}
```

Strict batch validation is the default. Explicit `partial: true` permits independent valid edits to proceed after other items fail preparation. An invalid operation, denied permission or overlapping target blocks the batch. No cross-document rollback is guaranteed. Query `topsolid_status` with the original requestId when pending. Receipts are kept in memory for up to one hour and do not survive a restart. Verify uncertain outcomes in TopSolid before requesting further changes.

### Additional workflows

Use these as arguments to `topsolid_run` after confirming availability through `topsolid_describe`. Replace the example revisions with open documents. Check each item for an error before comparing values and units.

```json
{"id":"topsolid_compare_parameter_values","arguments":{"documentIds":["REVISION_A","REVISION_B"],"name":"Thickness"}}
```

```json
{"id":"topsolid_review_modified_documents","arguments":{"limit":10}}
```

### NC export

Only enable the ExportNc category for clients authorized to write NC output. For HTTPS exports, create the folder `%LOCALAPPDATA%\TopSolid MCP\Exports` under the Windows account running the manager. Supply a new file name such as `part_1.nc`. Use letters, digits, hyphens and underscores with an extension of .nc, .cnc, .tap or .iso. Confirm mode shows the resolved location. Studio uses its own save dialog. Review the output independently before use.

## Updates and removal

Stop the manager and close Studio before upgrading. Run the newer MSI or use Windows Installed apps to change, repair or remove features. Preserve client secrets independently. The installer does not remove user settings, certificates or TopSolid data. Revoke unused credentials before removal.
