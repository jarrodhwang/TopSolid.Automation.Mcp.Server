using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.AI;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.Mcp.Contracts;
using TopSolid.Automation.AI.Studio.Localization;

namespace TopSolid.Automation.AI.Studio.Chat;

// Simple, unambiguous PDM creation requests enter this path. Execution still
// goes through ChatSession's existing preview / human-confirmation code.
// TopSolid document creation is extension-based; the former part-only tool is
// retained by the server only for older clients and is not selected here.
internal sealed record PdmCreateRequest(string Kind, string? Name, string? Project, string? Extension = null)
{
    private const string Prefix = @"\A\s*(?:(?:okay|ok|now|then)\s+)*(?:please\s+)?(?:(?:can|could|would)\s+(?:you|u)\s+)?(?:please\s+)?(?:create|make)\s+(?:(?:one|a|new)\s+)?";
    private const string Label = "[\"“](?<name>[^\"”\\r\\n]{1,128})[\"”]";
    internal static PdmCreateRequest? Parse(string text)
    {
        var project = Regex.Match(text, Prefix + @"(?:pdm\s+)?project\s+(?:name|named|called)\s+" + Label + @"\s*[.!]?\s*\z", RegexOptions.IgnoreCase);
        if (project.Success) return new("project", project.Groups["name"].Value, null);
        var part = Regex.Match(text, Prefix + @"part(?:\s+(?:document|file))?\s+(?:name|named|called)\s+" + Label + "\\s+(?:in|under)\\s+(?:the\\s+)?project\\s+[\"“](?<project>[^\"”\\r\\n]{1,128})[\"”]\\s*[.!]?\\s*\\z", RegexOptions.IgnoreCase);
        if (part.Success) return new("part", part.Groups["name"].Value, part.Groups["project"].Value, ".TopPrt");

        // The common Studio request is intentionally short and leaves only the
        // new name to the user. Resolve it locally so a slow/over-eager model
        // cannot browse document types or claim a creation that was not sent.
        var simplePart = Regex.IsMatch(text, @"(?:이|현재|the current)?\s*프로젝트.*(?:새로운|새|신규)?\s*파트\s*(?:파일|문서)?.*(?:생성|만들|추가)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) &&
            !Regex.IsMatch(text, @"템플릿|열어|저장|스케치|그리고|및|then| and |project\s+(?:name|named|called)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var simpleEnglishPart = Regex.IsMatch(text, @"\A\s*(?:please\s+)?(?:create|make)\s+(?:(?:a|an|one|new|empty)\s+)?part(?:\s+(?:document|file))?\s*[.!?]?\s*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (simplePart || simpleEnglishPart) return new("part", null, null, ".TopPrt");

        // Known native document types use the same generic create_document
        // contract. A name/project may be supplied later by the local question
        // flow; the extension is preserved exactly for host-side validation.
        var extension = Regex.Match(text, @"(?<![A-Za-z0-9])(?<extension>\.Top[A-Za-z0-9]{1,62})(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (extension.Success && Regex.IsMatch(text, @"(?:create|make|add|new|생성|만들|추가)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            var named = Regex.Match(text, @"(?:name|named|called|이름(?:은|을)?)[ ]*[\u0022“](?<name>[^\u0022”\r\n]{1,128})[\u0022”]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!named.Success)
                named = Regex.Match(text.Substring(extension.Index + extension.Length), @"^\s*(?:(?:document|doc|file)\b\s*)?[""“](?<name>[^""”\r\n]{1,128})[""”]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var projectName = Regex.Match(text, @"(?:project|프로젝트)(?:\s+(?:name|named|called))?\s*[\u0022“](?<project>[^\u0022”\r\n]{1,128})[\u0022”]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var extensionValue = extension.Groups["extension"].Value;
            if (string.Equals(extensionValue, ".TopPrj", StringComparison.OrdinalIgnoreCase))
                return new("project", named.Success ? named.Groups["name"].Value : null, null, extensionValue);
            return new("document", named.Success ? named.Groups["name"].Value : null, projectName.Success ? projectName.Groups["project"].Value : null, extensionValue);
        }

        // Stable product vocabulary: do not let prior CAM context decide a
        // document type when the user names its purpose directly.
        var mappedDocument = Regex.Match(text, Prefix + @"(?:(?:a|an|new|empty)\s+)*(?<kind>part[\s-]*(?:setup|setting)|cam|nc|machining|mill[\s-]?turn|파트\s*(?:setup|setting|설정|세팅|셋업)|캠|엔씨|가공)\s+(?:document|doc|file|도큐먼트|문서|파일)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (mappedDocument.Success)
        {
            var named = Regex.Match(text, @"(?:name|named|called|이름(?:은|을)?)[ ]*[\u0022“](?<name>[^\u0022”\r\n]{1,128})[\u0022”]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!named.Success)
                named = Regex.Match(text.Substring(mappedDocument.Index + mappedDocument.Length), @"^\s*[""“](?<name>[^""”\r\n]{1,128})[""”]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var projectName = Regex.Match(text, @"(?:project|프로젝트)(?:\s+(?:name|named|called))?\s*[\u0022“](?<project>[^\u0022”\r\n]{1,128})[\u0022”]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var kind = mappedDocument.Groups["kind"].Value;
            var extensionValue = Regex.IsMatch(kind, @"part|파트", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ? ".TopNewPrtSet" : ".TopMillTurn";
            return new("document", named.Success ? named.Groups["name"].Value : null, projectName.Success ? projectName.Groups["project"].Value : null, extensionValue);
        }
        return null;
    }

    internal sealed record Plan(AiToolCall? Call, string? Answer);
    internal async Task<Plan> Resolve(IMcpClient mcp, Action<ChatTrace> trace, CancellationToken token,
        Func<UserQuestion, CancellationToken, Task<QuestionAnswer?>>? askUser = null, string responseLanguage = "auto")
    {
        var tool = Kind == "project" ? "topsolid_create_project" : "topsolid_create_document";
        if (!mcp.IsConnected || !mcp.Tools.Any(t => t.Name == tool && t.RequiresConfirmation))
            return new(null, "Connect to an MCP server with confirmed PDM creation tools.");
        var name = Name;
        if (string.IsNullOrWhiteSpace(name))
        {
            if (askUser == null) return new(null, "A document name is required. No document was created.");
            var question = new UserQuestion(
                NameQuestion(Kind, responseLanguage),
                "text", "option", false, "", null, null, [], new Dictionary<string, JObject>());
            var answer = await askUser(question, token);
            token.ThrowIfCancellationRequested();
            if (answer == null) return new(null, StudioStrings.Get("Question.Cancelled"));
            name = NormalizeInteractiveName((string?)answer.Data["value"]);
            if (string.IsNullOrWhiteSpace(name)) return new(null, "A document name is required. No document was created.");
        }
        var args = new JObject { ["name"] = name };
        if (Kind is "part" or "document")
        {
            var extension = Extension ?? (Kind == "part" ? ".TopPrt" : null);
            if (string.IsNullOrWhiteSpace(extension)) return new(null, "A native document extension is required. No document was created.");
            args["extension"] = extension;
            args["useDefaultTemplate"] = false;
            // Chat creation is meant to leave the new document ready for work.
            // The server confirms and receipts the open/save steps together.
            args["openAndSave"] = true;
            if (Project == null)
            {
                const string currentProjectTool = "topsolid_get_current_project";
                if (!mcp.Tools.Any(t => t.Name == currentProjectTool && !t.RequiresConfirmation))
                    return new(null, "The current TopSolid project could not be resolved. No document was created.");
                trace(new("Tool call", currentProjectTool + " {}"));
                var current = await mcp.CallToolAsync(currentProjectTool, new JObject(), token);
                trace(new(current.IsError ? "Tool error" : "Tool result", JsonConvert.SerializeObject(current)));
                var currentData = PdmInventory.Data(current);
                var currentId = (string?)currentData?["value"];
                if (current.IsError || string.IsNullOrWhiteSpace(currentId))
                    return new(null, "The current TopSolid project could not be resolved. No document was created.");
                if ((bool?)currentData?["readiness"]?["canCreatePdmObjects"] == false)
                {
                    var command = (string?)currentData["readiness"]?["activeCommandName"] ?? (string?)currentData["readiness"]?["activeCommandFullName"] ?? "active command";
                    return new(null, "Finish or cancel the active TopSolid command before creating the document: " + command + ". No document was created.");
                }
                args["ownerId"] = currentId;
            }
            else
            {
                List<JObject> projects;
                if (mcp.Tools.Any(t => t.Name == "topsolid_get_document_creation_context" && !t.RequiresConfirmation))
                {
                    var input = new JObject { ["projectName"] = Project, ["extension"] = extension };
                    trace(new("Tool call", "topsolid_get_document_creation_context " + input.ToString(Formatting.None)));
                    var result = await mcp.CallToolAsync("topsolid_get_document_creation_context", input, token);
                    trace(new(result.IsError ? "Tool error" : "Tool result", JsonConvert.SerializeObject(result)));
                    var data = PdmInventory.Data(result);
                    if (result.IsError || (bool?)data?["complete"] != true || data?["projectMatches"] is not JArray matchesData)
                        throw new InvalidOperationException("Document creation lookup is incomplete. No creation was attempted.");
                    if ((bool?)data["readiness"]?["canCreatePdmObjects"] == false)
                        return new(null, "Finish or cancel the active TopSolid command before creating the document: " +
                            ((string?)data["readiness"]?["activeCommandName"] ?? (string?)data["readiness"]?["activeCommandFullName"] ?? "active command") + ". No creation was attempted.");
                    projects = matchesData.OfType<JObject>().ToList();
                }
                else projects = await Rows("topsolid_list_projects", new JObject());
                var matches = projects.Where(row => string.Equals((string?)row["name"], Project, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length > 1 && askUser != null)
                {
                    var answer = await askUser(QuestionSources.Projects(matches, Project), token);
                    token.ThrowIfCancellationRequested();
                    if (answer == null) return new(null, StudioStrings.Get("Question.Cancelled"));
                    matches = [(JObject)answer.Data["selected"]![0]!["value"]!.DeepClone()];
                }
                if (matches.Length != 1) return new(null, matches.Length == 0 ? $"No working project named \"{Project}\" was found. No document was created." :
                    $"More than one working project matches \"{Project}\". Specify a unique project name before creating a document. No change was made.");
                args["ownerId"] = matches[0]["pdmObjectId"]!.DeepClone();
            }
        }
        return new(new AiToolCall { Id = "pdm-create-" + Guid.NewGuid().ToString("N"), Name = tool, Arguments = args }, null);

        async Task<List<JObject>> Rows(string name, JObject input)
        {
            if (!mcp.Tools.Any(t => t.Name == name && !t.RequiresConfirmation)) throw new InvalidOperationException("The connected MCP server lacks " + name + ". No creation was attempted.");
            var rows = new List<JObject>(); var offset = 0;
            for (var page = 0; page < 12; page++)
            {
                token.ThrowIfCancellationRequested(); input["offset"] = offset; input["limit"] = 100;
                trace(new("Tool call", name + " " + input.ToString(Formatting.None)));
                var result = await mcp.CallToolAsync(name, input, token);
                trace(new(result.IsError ? "Tool error" : "Tool result", JsonConvert.SerializeObject(result)));
                var data = PdmInventory.Data(result);
                if (result.IsError || data?["items"] is not JArray items || (int?)data["failed"] > 0 || items.Any(row => (bool?)row["isError"] == true))
                    throw new InvalidOperationException("PDM creation lookup failed or returned incomplete identities. No creation was attempted.");
                rows.AddRange(items.OfType<JObject>());
                if ((bool?)data["hasMore"] != true) return rows;
                var next = (int?)data["nextOffset"] ?? offset + items.Count;
                if (next <= offset) break;
                offset = next;
            }
            throw new InvalidOperationException("PDM creation lookup exceeded its page limit. Narrow the target; no creation was attempted.");
        }
    }

    private static string NameQuestion(string kind, string language)
    {
        var subject = kind switch { "part" => "part file", "project" => "project", _ => "document" };
        return ResponseLanguages.Normalize(language) switch
        {
            "ko" => kind switch { "part" => "생성할 파트 파일의 이름을 입력해주세요.", "project" => "생성할 프로젝트의 이름을 입력해주세요.", _ => "생성할 문서의 이름을 입력해주세요." },
            "ja" => kind switch { "part" => "作成するパートファイルの名前を入力してください。", "project" => "作成するプロジェクトの名前を入力してください。", _ => "作成するドキュメントの名前を入力してください。" },
            "zh" => kind switch { "part" => "请输入要创建的零件文件名。", "project" => "请输入要创建的项目名称。", _ => "请输入要创建的文档名称。" },
            "fr" => "Saisissez le nom du " + (kind == "project" ? "projet" : kind == "part" ? "fichier de pièce" : "document") + ".",
            "de" => "Geben Sie den Namen für " + (kind == "project" ? "das Projekt" : kind == "part" ? "die Bauteildatei" : "das Dokument") + " ein.",
            "es" => "Escriba el nombre de " + (kind == "project" ? "el proyecto" : kind == "part" ? "el archivo de pieza" : "el documento") + ".",
            "pt" => "Digite o nome de " + (kind == "project" ? "o projeto" : kind == "part" ? "o arquivo da peça" : "o documento") + ".",
            _ => "Enter the " + subject + " name."
        };
    }

    private static string? NormalizeInteractiveName(string? value)
    {
        var name = value?.Trim();
        if (name is { Length: >= 2 })
        {
            var first = name[0]; var last = name[^1];
            if ((first == '"' && last == '"') || (first == '\u201c' && last == '\u201d') || (first == '\u2018' && last == '\u2019') || (first == '\'' && last == '\''))
                name = name.Substring(1, name.Length - 2).Trim();
        }
        return name;
    }

    internal static string Render(McpToolResult result)
    {
        var data = PdmInventory.Data(result);
        if (!result.IsError && (bool?)data?["created"] == true && (bool?)data["complete"] == true)
            return $"Created \"{(string?)data["name"]}\"." +
                ((bool?)data["opened"] == true ? " Opened in TopSolid." : "") +
                ((bool?)data["saved"] == true ? " Saved to PDM." : "");
        return "Creation result: " + ((string?)data?["message"] ?? (string?)result.Content.FirstOrDefault()?["text"] ?? "No verified completion was returned.") +
            (data?["partialChange"] == null ? "" : "\nReview the partial-change receipt before another action: " + data["partialChange"]!.ToString(Formatting.None));
    }
}
