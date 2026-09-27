using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.AI;
using TopSolid.Automation.AI.Studio.Localization;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.AI.Studio.Chat;

// Interpret only the current typed request. Each picker owns one scope and its
// receipt-backed values; the model never chooses a document for this workflow.
internal static class CamDocumentBrowseRequest
{
    private const string Projects = "topsolid_list_projects", Children = "topsolid_list_pdm_children";
    private static bool Has(string text, string pattern) => Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static bool Operations(string text) => Has(text, @"오퍼레이션|가공\s*작업|스위핑\s*작업|환경\s*활성\s*작업|\boperations?\b");
    private static bool BrowseVerb(string text) => Has(text, @"목록|리스트|보여|볼래|열어|찾아|띄워|다이얼로그|대화상자|\b(?:list|show|display|browse|open|find|view|dialog)\b");
    private static bool IntegratedPdmPreview(string text) =>
        Has(text, @"프로젝트|폴더|문서|도큐먼트|\b(?:project|folder|document|pdm)\b") &&
        Has(text, @"3\s*D|프리뷰|미리\s*보기|다이얼로그|대화상자|\bpreview\b|\bdialog\b") &&
        Has(text, @"보여|볼래|열어|찾아|띄워|목록|리스트|\b(?:show|display|browse|open|find|list)\b") &&
        !Has(text, @"수정|변경|삭제|생성|저장|내보내|\b(?:edit|change|modify|delete|create|save|export)\b");
    internal static bool ShouldDeferToSelectedDocumentOpen(string text, SelectedPdmDocument selected)
    {
        if (selected.Kind != "document") return false;
        if (!Has(text, @"열|\bopen\b") ||
            Has(text, @"프로젝트|폴더|라이브러리|다른|\b(?:another|different|project|folder|library)\b")) return false;
        return Has(text, @"문서|도큐먼트|파일|그\s*문서|이\s*문서|해당\s*문서|선택한\s*문서|\b(?:document|doc|file|this|that|selected)\b") ||
            !string.IsNullOrWhiteSpace(selected.Name) && text.Contains(selected.Name, StringComparison.CurrentCultureIgnoreCase);
    }
    internal static bool ShouldReuseSelectedDocument(string text, SelectedPdmDocument selected) =>
        selected.HasDocumentRevision &&
        !ShouldDeferToSelectedDocumentOpen(text, selected) &&
        Operations(text) &&
        !Has(text, @"현재|활성|프로젝트|폴더|라이브러리|다른|\b(?:current|active|project|folder|library|another|different)\b");
    private static bool DirectNamedDocumentOpen(string text)
    {
        var openIntent = Has(text, @"열어|열기|오픈|\b(?:open|reopen)\b");
        var browseIntent = Has(text, @"목록|리스트|찾아|검색|보여|볼래|띄워|다이얼로그|대화상자|\b(?:browse|search|list|show|display|dialog)\b");
        var namedTarget = Regex.IsMatch(text, "[\\\"“][^\\\"”]{2,}[\\\"”]", RegexOptions.CultureInvariant) ||
            Has(text, @"(?<![\p{L}\p{N}])[\p{L}\p{N}][\p{L}\p{N}.-]*_[\p{L}\p{N}.-]+");
        return openIntent && namedTarget && !browseIntent;
    }
    internal static bool Matches(string text)
    {
        // Opening one explicitly named file is a native document action, not a
        // request to navigate the PDM browser. Only explicit browse/list intent
        // should enter the local chooser.
        if (DirectNamedDocumentOpen(text)) return false;
        var integratedPreview = IntegratedPdmPreview(text);
        var withoutReadOnly = Regex.Replace(text,
            @"(?:문서(?:나|는|를)?|작업(?:이나|은|을)?|도큐먼트(?:나|는|를)?|아무것도)?\s*변경\s*(?:하지\s*마|하지\s*말고|없이)|\b(?:do not|don't)\s+(?:change|modify)\b|\bwithout\s+(?:changes|modifying)\b",
            "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!integratedPreview && Has(withoutReadOnly, @"수정|변경|삭제|생성|저장|파라미터|매개변수|미리\s*보기|툴패스|\b(?:edit|change|modify|delete|create|save|export|generate|simulate|verify|parameter|preview|toolpath|explain|compare)\b|설명|비교")) return false;
        if (!BrowseVerb(text) && !Has(text, @"선택|고르|\b(?:select|choose|pick)\b")) return false;
        var documents = Has(text, @"문서|도큐먼트|파일|\b(?:documents?|docs?|files?)\b");
        var project = Has(text, @"프로젝트|\bprojects?\b");
        // Current-document operation dialogs belong to the direct CAM picker,
        // not to the project/folder browser.
        if (Operations(text) && !project && Has(text, @"현재|활성|\b(?:current|active)\b")) return false;
        // Natural short requests are the entry point; users should not need
        // to describe the project -> folder -> document UI workflow.
        var casualKorean = Has(text, @"보여|볼래|열어|찾아|띄워");
        if (casualKorean && !Operations(text) && !Has(text, @"현재|활성" ) &&
            (project || documents || Has(text, @"파트|부품|\bparts?\b|\bCAM\b|가공"))) return true;
        if (!Operations(text)) return false;
        // Explicit active-document commands retain their existing direct path.
        if (!project && Has(text, @"현재|활성|\b(?:current|active)\b")) return false;
        return documents && Has(text, @"선택|고르|\b(?:select|choose|pick)\b") ||
            ListPresentation.DirectTools(Regex.Replace(text, @"\b(?:just|only)\b|그냥", "", RegexOptions.IgnoreCase)).Contains(CamSelectionRequest.Tool);
    }

    internal static async Task<IReadOnlyList<AiMessage>?> Run(string text, IMcpClient mcp,
        Func<UserQuestion, CancellationToken, Task<QuestionAnswer?>>? ask,
        Func<UserQuestion, CancellationToken, Task>? show,
        Func<JObject, CancellationToken, Task<bool>>? confirm, Action<ChatTrace> trace, CancellationToken token,
        SelectedPdmDocument? selectedDocument = null, PdmBrowseOptions? options = null)
    {
        if (options == null && selectedDocument != null && ShouldDeferToSelectedDocumentOpen(text, selectedDocument)) return null;
        if (options == null && !Matches(text)) return null;
        var reuseSelectedDocument = selectedDocument != null && (options != null
            ? options.Source == "selected" && options.View == "operations" && selectedDocument.HasDocumentRevision
            : ShouldReuseSelectedDocument(text, selectedDocument));
        var reuseContainer = selectedDocument?.Kind is "project" or "library" or "folder" &&
            (options != null ? options.Source == "selected" : !Has(text, @"다른|전체\s*프로젝트|프로젝트\s*(?:목록|리스트)|라이브러리\s*(?:목록|리스트)|\b(?:another|different|all projects|list projects|project list|library list)\b"));
        var turn = new List<AiMessage> { new() { Role = "user", Content = text } };
        IReadOnlyList<AiMessage> Finish(string key, params object[] args)
        { turn.Add(new AiMessage { Role = "assistant", Content = StudioStrings.Get(key, args) }); return turn; }
        var operations = options != null ? options.View == "operations" : Operations(text);
        var integratedPreview = options != null ? options.Presentation == "browser" : IntegratedPdmPreview(text);
        var camOnly = operations || (options != null ? options.DocumentKind == "cam" : Has(text, @"가공|\b(?:CAM|machining)\b"));
        var partOnly = !camOnly && (options != null ? options.DocumentKind == "part" : Has(text, @"파트|부품|\bparts?\b"));
        var browseUiAvailable = integratedPreview ? show != null : ask != null;
        if (!mcp.IsConnected ||
            !reuseSelectedDocument && (!browseUiAvailable || !Available(Projects) || !Available(Children)) ||
            operations && (show == null || !Available(CamSelectionRequest.Tool))) return Finish("CamBrowse.Unavailable");

        try
        {
            if (reuseSelectedDocument)
            {
                var remembered = selectedDocument!;
                if (!remembered.IsLoaded) return Finish("CamBrowse.NotLoaded");
                var operationBrowser = new Pages(CamSelectionRequest.Tool, new JObject { ["documentId"] = remembered.DocumentId }, "operation",
                    StudioStrings.Get("Cam.Operations"), remembered.Location, false, _ => true, Call);
                var operationQuestion = await operationBrowser.Snapshot(true, token);
                if (operationQuestion.Choices.Count == 0) return Finish("Cam.NoMatch");
                await show!(operationQuestion, token);
                token.ThrowIfCancellationRequested();
                return Finish("CamBrowse.Shown", remembered.Name);
            }
            var projectBrowser = new Pages(Projects, new JObject(), "project", StudioStrings.Get("CamBrowse.Project"), "", false, _ => true, Call);
            var containerBrowser = reuseContainer ? new Pages(Children, new JObject { ["pdmObjectId"] = selectedDocument!.PdmObjectId }, "document",
                StudioStrings.Get("CamBrowse.Documents"), selectedDocument.Location, true,
                r => (string?)r["kind"] == "folder" || (string?)r["kind"] == "document" && (!camOnly || IsCam(r)) && (!partOnly || IsPartDocument(r)), Call) : null;
            if (integratedPreview)
            {
                if (show == null) return Finish("CamBrowse.Unavailable");
                var browseQuestion = await (containerBrowser ?? projectBrowser).Snapshot(true, token);
                if (browseQuestion.Choices.Count == 0) return Finish("Question.EmptySelection");
                await show(browseQuestion, token);
                token.ThrowIfCancellationRequested();
                return Finish("CamBrowse.Shown", StudioStrings.Get("Cam.BrowserProjects"));
            }

            var askUser = ask ?? throw new InvalidOperationException("The PDM picker is unavailable.");
            var navigation = new List<(JObject Row, Pages Browser)>();
            if (containerBrowser != null) navigation.Add((new JObject { ["name"] = selectedDocument!.Name, ["kind"] = selectedDocument.Kind,
                ["pdmObjectId"] = selectedDocument.PdmObjectId }, containerBrowser));
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var browser = navigation.Count == 0 ? projectBrowser : navigation[^1].Browser;
                var question = await browser.Snapshot(false, token);
                question.DialogFlowKey = "pdm-browse";
                if (navigation.Count == 0 && question.Choices.Count == 0) return Finish("Question.EmptySelection");
                var answer = await askUser(question, token);
                token.ThrowIfCancellationRequested();
                var questionArgs = new JObject { ["question"] = question.Title, ["kind"] = "select", ["itemKind"] = question.ItemKind };
                if (answer == null)
                {
                    Record(QuestionSources.ToolName, questionArgs, new McpToolResult { StructuredContent = new JObject { ["status"] = "cancelled" } });
                    return Finish("CamBrowse.Cancelled");
                }
                if ((string?)answer.Data["status"] == "back")
                {
                    Record(QuestionSources.ToolName, questionArgs, new McpToolResult { StructuredContent = answer.Data });
                    if (navigation.Count > 0) navigation.RemoveAt(navigation.Count - 1); continue;
                }
                // Reject injected or stale answers, including an answer from a different step.
                var row = browser.Selected(answer);
                if (row == null)
                {
                    Record(QuestionSources.ToolName, questionArgs, new McpToolResult { IsError = true, StructuredContent = new JObject { ["status"] = "rejected" } });
                    return Finish("CamBrowse.Unavailable");
                }
                var receipt = (JObject)answer.Data.DeepClone();
                receipt["selectionContext"] = string.Join(" / ", navigation.Select(n => (string?)n.Row["name"]).Append((string?)row["name"]));
                Record(QuestionSources.ToolName, questionArgs, new McpToolResult { StructuredContent = receipt });
                if (navigation.Count == 0 || (string?)row["kind"] == "folder")
                {
                    if (navigation.Count >= 64 || navigation.Any(n => (string?)n.Row["pdmObjectId"] == (string?)row["pdmObjectId"]))
                        return Finish("List.Incomplete");
                    var pdmObjectId = (string?)row["pdmObjectId"];
                    if (string.IsNullOrWhiteSpace(pdmObjectId)) return Finish("CamBrowse.Unavailable");
                    var path = string.Join(" → ", navigation.Select(n => (string?)n.Row["name"]).Append((string?)row["name"]));
                    navigation.Add((row, new Pages(Children, new JObject { ["pdmObjectId"] = pdmObjectId }, "document",
                        StudioStrings.Get(camOnly ? "CamBrowse.Document" : "CamBrowse.Documents"), path, true,
                        r => (string?)r["kind"] == "folder" || (string?)r["kind"] == "document" && (!camOnly || IsCam(r)) && (!partOnly || IsPartDocument(r)), Call)));
                    continue;
                }
                var context = string.Join(" → ", navigation.Select(n => (string?)n.Row["name"]).Append((string?)row["name"]));
                if (!operations) return Finish("Selection.Selected", answer.Summary);
                var selected = SelectedPdmDocument.FromRow(row, context);
                if (selected == null || !selected.IsLoaded)
                    return Finish("CamBrowse.NotLoaded");
                var operationBrowser = new Pages(CamSelectionRequest.Tool, new JObject { ["documentId"] = selected.DocumentId }, "operation",
                    StudioStrings.Get("Cam.Operations"), context, false, _ => true, Call);
                var operationQuestion = await operationBrowser.Snapshot(true, token);
                if (operationQuestion.Choices.Count == 0) return Finish("Cam.NoMatch");
                await show!(operationQuestion, token);
                token.ThrowIfCancellationRequested();
                return Finish("CamBrowse.Shown", (string?)row["name"] ?? answer.Summary);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or JsonException or System.IO.IOException)
        {
            trace(new ChatTrace("Tool error", error.Message));
            return Finish("CamBrowse.Unavailable");
        }

        bool Available(string name) => mcp.Tools.Any(t => t.Name == name && !t.RequiresConfirmation);
        void Record(string name, JObject args, McpToolResult result)
        {
            var id = "document-browse-" + Guid.NewGuid().ToString("N");
            turn.Add(new AiMessage { Role = "assistant", ToolCalls = [new AiToolCall { Id = id, Name = name, Arguments = (JObject)args.DeepClone(), ClientInitiated = true }] });
            var content = ToolResultContext.Serialize(result);
            turn.Add(new AiMessage { Role = "tool", ToolCallId = id, ToolName = name, Content = content });
            trace(new ChatTrace(result.IsError ? "Tool error" : "Tool result", content, name, args));
        }
        async Task<McpToolResult> Call(string name, JObject args, CancellationToken ct)
        {
            if (!Available(name)) throw new InvalidOperationException("The selected list tool is unavailable.");
            trace(new ChatTrace("Tool call", name + " " + args.ToString(Formatting.None), name, args));
            var result = await mcp.CallToolAsync(name, args, ct);
            Record(name, args, result);
            return result;
        }
    }

    private static bool IsCam(JObject row) => string.Equals((string?)row["extension"], ".TopMillTurn", StringComparison.OrdinalIgnoreCase) ||
        ((string?)row["typeFullName"] ?? (string?)row["type"] ?? "").StartsWith("TopSolid.Cam.", StringComparison.Ordinal);
    internal static bool IsPartDocument(JObject row) => Has((string?)row["extension"] ?? "", @"\.Top(?:NewPrtSet|PrtSet|Prt|Part)\b") ||
        Has((string?)row["typeFullName"] ?? (string?)row["type"] ?? "", @"\.PartDocument\b|\.PartSetting(?:\.|Document\b)");

    // Keep raw pagination independent of filtered visible rows. An empty filtered
    // page must not hide CAM documents on later pages or lose its native offsets.
    private sealed class Pages(string tool, JObject scope, string kind, string title, string context, bool back,
        Func<JObject, bool> include, Func<string, JObject, CancellationToken, Task<McpToolResult>> call)
    {
        private readonly List<UserQuestion> pages = [];
        private readonly List<JObject> receipts = [];
        private readonly HashSet<string> identities = new(StringComparer.Ordinal);
        private int offset, pageCount;
        private int? total;
        private bool more = true;

        internal JObject? Selected(QuestionAnswer answer)
        {
            if (answer.Data["selected"] is not JArray { Count: 1 } selected || selected[0] is not JObject receipt ||
                !receipts.Any(r => JToken.DeepEquals(r, receipt))) return null;
            return receipt["value"] as JObject;
        }

        internal async Task<UserQuestion> Snapshot(bool browse, CancellationToken token)
        {
            if (pageCount == 0) await Fetch(token);
            return UserQuestion.Browse(pages, kind == "operation" ? total ?? pages.Count : pages.Count, more,
                more ? async ct => { await Fetch(ct); return await Snapshot(browse, ct); } : null,
                browse, title, itemKindOverride: kind, context: pages.Count == 0 && back ? context + "\n" + StudioStrings.Get("CamBrowse.Empty") : context,
                canGoBack: back);
        }

        private async Task Fetch(CancellationToken token)
        {
            var visibleBefore = pages.Count;
            do
            {
                token.ThrowIfCancellationRequested();
                if (++pageCount > 250) throw new InvalidOperationException(StudioStrings.Get("List.Incomplete"));
                var args = (JObject)scope.DeepClone(); args["offset"] = offset; args["limit"] = 20;
                var result = await call(tool, args, token);
                var data = PdmInventory.Data(result);
                if (result.IsError || ToolResultContext.Serialize(result).Length > 64000 || data?["items"] is not JArray items ||
                    data["total"]?.Type != JTokenType.Integer || data["offset"]?.Type != JTokenType.Integer || (int?)data["offset"] != offset ||
                    data["hasMore"]?.Type != JTokenType.Boolean || (int?)data["failed"] > 0 || items.Count > 20)
                    throw new InvalidOperationException(StudioStrings.Get("List.Incomplete"));
                var count = (int)data["total"]!;
                var next = offset + items.Count;
                more = (bool)data["hasMore"]!;
                if (count < next || total.HasValue && count != total || more != (next < count) ||
                    more && (next <= offset || data["nextOffset"] != null && data["nextOffset"]!.Type != JTokenType.Null && (int?)data["nextOffset"] != next))
                    throw new InvalidOperationException(StudioStrings.Get("List.Incomplete"));
                total = count;
                var sources = new QuestionSources(); sources.Capture("page", tool, args, result);
                for (var i = 0; i < items.Count; i++)
                {
                    if (items[i] is not JObject row || (bool?)row["isError"] == true) throw new InvalidOperationException(StudioStrings.Get("List.Incomplete"));
                    var identity = kind == "operation" ? row["operation"] as JObject : null;
                    var handle = identity?["element"] as JObject ?? identity;
                    var key = kind == "operation" ? identity?.ToString(Formatting.None) : (string?)row["pdmObjectId"];
                    if (string.IsNullOrWhiteSpace(key) || !identities.Add(key) || kind == "operation" &&
                        (!JToken.DeepEquals(handle?["documentId"], scope["documentId"]) || handle?["id"] == null))
                        throw new InvalidOperationException(StudioStrings.Get("List.Incomplete"));
                    if (!include(row)) continue;
                    var question = sources.Create(new JObject { ["question"] = title, ["kind"] = "select", ["itemKind"] = kind,
                        ["sources"] = new JArray(new JObject { ["toolCallId"] = "page", ["path"] = "/items/" + i }) });
                    pages.Add(question);
                    receipts.Add((JObject)question.Answer(selectedKeys: [question.Choices[0].Key]).Data["selected"]![0]!.DeepClone());
                }
                offset = next;
            } while (more && pages.Count == visibleBefore);
        }
    }
}
