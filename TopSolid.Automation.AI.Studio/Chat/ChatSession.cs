using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.AI;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.Mcp.Contracts;
using TopSolid.Automation.AI.Studio.Localization;

namespace TopSolid.Automation.AI.Studio.Chat;

public sealed record ChatTrace(string Kind, string Text, string? ToolName = null, JObject? Arguments = null);

/// <summary>Bounded model/tool loop. Finished and interrupted turns retain intent and known receipts.</summary>
public sealed class ChatSession(IAiProvider provider, IMcpClient mcp)
{
    private readonly Queue<IReadOnlyList<AiMessage>> turns = new();
    private readonly object historyGate = new();
    private IReadOnlyList<AiMessage>? localPreviousTurn;
    private SelectedPdmDocument? selectedDocument;
    private JObject? pendingPdmSelection;
    // Called only by the native browser after the user confirms a server-backed row.
    internal void AcceptPdmSelection(JObject row)
    {
        if (SelectedPdmDocument.FromRow(row) is not { } selected) return;
        lock (historyGate)
        {
            selectedDocument = selected;
            pendingPdmSelection = (JObject)row.DeepClone();
        }
    }
    private readonly SemaphoreSlim sendGate = new(1, 1);
    public event Action<ChatTrace>? Trace;
    public bool LastResponseUsedModel { get; private set; }
    public Func<JObject, CancellationToken, Task<bool>>? ConfirmChangeAsync { get; set; }
    public Func<UserQuestion, CancellationToken, Task<QuestionAnswer?>>? AskUserAsync { get; set; }
    public Func<IReadOnlyList<JObject>, CancellationToken, Task<IReadOnlyList<JObject>?>>? EditCamParametersAsync { get; set; }
    public Func<JObject, CancellationToken, Task<string?>>? ChooseNcDestinationAsync { get; set; }
    public Func<UserQuestion, CancellationToken, Task>? ShowListAsync { get; set; }
    public Action? CloseDialogFlow { get; set; }
    public Func<JObject, CancellationToken, Task>? ShowGraphicPreviewAsync { get; set; }
    private string responseLanguage = "auto";
    public string ResponseLanguage { get => responseLanguage; set => responseLanguage = ResponseLanguages.Normalize(value); }
    public bool DeveloperMode { get; set; }
    public StudioContextOptions ContextOptions { get; set; } = new();
    public CamColorStandard ColorStandard { get; set; } = CamColorStandard.Starter();
    public Func<CamColorPlan, CancellationToken, Task<CamColorPlan?>>? ReviewCamColorsAsync { get; set; }
    public IReadOnlyList<CamMethodDefinition> CamMethods { get; set; } = [];
    public CamAutomationPlan? PreparedCamPlan { get; set; }
    public Action<CamAutomationPlan>? SaveCamPlan { get; set; }
    public Func<CamAutomationPlan, CancellationToken, Task<CamAutomationPlan?>>? ReviewCamAutomationAsync { get; set; }
    public Func<CamAutomationPlan, CancellationToken, Task<CamAutomationPlan?>>? ConfirmCamMethodsAsync { get; set; }

    public void Clear()
    {
        lock (historyGate) { turns.Clear(); localPreviousTurn = null; selectedDocument = null; pendingPdmSelection = null; }
    }

    public void RestoreConversation(IReadOnlyList<IReadOnlyList<AiMessage>> history)
    {
        Clear();
        SelectedPdmDocument? restored = null;
        foreach (var turn in history)
        {
            restored = SelectedPdmDocument.FromTurn(turn) ?? restored;
            Remember(ModelHistory.Portable(turn));
        }
        // Keep the latest structured UI receipt separate from provider-portable prose.
        // The local editor re-reads native values before using this selection.
        lock (historyGate)
        {
            localPreviousTurn = history.LastOrDefault()?.Select(CloneMessage).ToArray();
            selectedDocument = restored;
        }
    }

    /// <summary>
    /// Returns finished or interrupted turns. The active turn is absent until
    /// it finishes or fails, while the Studio's
    /// diagnostic trace records an interrupted active turn immediately.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<AiMessage>> GetConversationSnapshot()
    {
        lock (historyGate)
        {
            return turns
                .Select(turn => (IReadOnlyList<AiMessage>)turn.Select(CloneMessage).ToArray())
                .ToArray();
        }
    }

    public Task<string> SendAsync(string text, CancellationToken cancellationToken) => SendAsync(text, [], cancellationToken);

    public async Task<string> SendAsync(string text, IReadOnlyList<ChatAttachment> attachments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(attachments);
        if (string.IsNullOrWhiteSpace(text) && attachments.Count == 0) throw new ArgumentException(StudioStrings.Get("Chat.EnterMessage"), nameof(text));
        if (text.Length > 32000) throw new ArgumentException(StudioStrings.Get("Chat.MessageLimit"), nameof(text));
        var turnResponseLanguage = ResponseLanguage;
        var turnDeveloperMode = DeveloperMode;
        var turnContext = ContextOptions.Snapshot();
        var turnPalette = ColorStandard.Snapshot();
        var turnMethods = CamMethods.Select(m => m.Snapshot()).ToArray();
        var userMessage = ChatAttachments.CreateUserMessage(text, attachments);
        await sendGate.WaitAsync(cancellationToken);
        LastResponseUsedModel = false;
        List<AiMessage>? interruptedMessages = null;
        var interruptedStart = 0;
        var changeAttempted = false;
        var questionAnswered = false;
        var pendingQuestionImages = new List<ChatAttachment>();
        try
        {
            IReadOnlyList<AiMessage>? editPrevious;
            lock (historyGate) editPrevious = localPreviousTurn;
            var parameterEdit = attachments.Count == 0 ? await CamParameterEditRequest.Run(text, editPrevious, mcp, EditCamParametersAsync,
                ConfirmChangeAsync, trace => Trace?.Invoke(trace), cancellationToken) : null;
            if (parameterEdit != null) { Remember(parameterEdit); return parameterEdit[^1].Content; }
            var camSelection = attachments.Count == 0
                ? await CamSelectionRequest.Run(text, mcp, AskUserAsync, trace => Trace?.Invoke(trace), cancellationToken) : null;
            if (camSelection != null)
            {
                Remember(camSelection);
                return camSelection[^1].Content;
            }
            var ncGeneration = attachments.Count == 0
                ? await NcGenerationRequest.Run(text, mcp, AskUserAsync, ConfirmChangeAsync, ChooseNcDestinationAsync,
                    trace => Trace?.Invoke(trace), cancellationToken) : null;
            if (ncGeneration != null)
            {
                Remember(ncGeneration);
                return ncGeneration[^1].Content;
            }
            IReadOnlyList<AiMessage>? previous;
            lock (historyGate) previous = turns.LastOrDefault();
            var sortedTurn = attachments.Count == 0 ? await PdmSortRequest.Run(text, previous, mcp, trace => Trace?.Invoke(trace), cancellationToken, ShowListAsync) : null;
            if (sortedTurn != null)
            {
                Remember(sortedTurn);
                return sortedTurn[^1].Content;
            }
            var tools = mcp.IsConnected ? mcp.Tools.ToArray() : [];
            if (tools.Any(t => t.Name == QuestionSources.ToolName)) throw new InvalidOperationException("MCP tool conflicts with Studio's question dialog.");
            if (tools.Any(t => t.Name == StudioListTool.Name)) throw new InvalidOperationException("MCP tool conflicts with Studio's list dialog.");
            if (tools.Any(t => CamPreparationTools.Contains(t.Name))) throw new InvalidOperationException("MCP tool conflicts with Studio's reviewed CAM workflow.");
            if (tools.Any(t => PreviewWorkflowTools.Contains(t.Name))) throw new InvalidOperationException("MCP tool conflicts with Studio's preview workflow.");
            if (tools.Any(t => t.Name == PdmBrowseTool.Name)) throw new InvalidOperationException("MCP tool conflicts with Studio's document browser.");
            var preparationTools = new List<McpToolDefinition>();
            if (mcp.IsConnected && (AskUserAsync != null || ShowListAsync != null)) preparationTools.Add(PdmBrowseTool.Definition);
            if (mcp.IsConnected && ShowGraphicPreviewAsync != null)
                preparationTools.AddRange(new[] { PreviewWorkflowTools.Document, PreviewWorkflowTools.Tool, PreviewWorkflowTools.Toolpath }.Select(PreviewWorkflowTools.Definition));
            if (mcp.IsConnected && ConfirmChangeAsync != null)
            {
                if (ReviewCamColorsAsync != null) preparationTools.Add(CamPreparationTools.Definition(CamPreparationTools.Colors));
                if (ReviewCamAutomationAsync != null && ConfirmCamMethodsAsync != null)
                {
                    preparationTools.Add(CamPreparationTools.Definition(CamPreparationTools.Plan));
                    if (PreparedCamPlan != null) preparationTools.Add(CamPreparationTools.Definition(CamPreparationTools.Resume));
                }
            }
            var questionSources = new QuestionSources();
            var studioList = new StudioListTool();
            var camWorkflow = new CamWorkflow(attachments.Count == 0 ? text : "", turnResponseLanguage);
            var changeStatus = new ChangeReceiptStatus();
            var activeTarget = new ActiveModelingTarget(attachments.Count == 0 && ActiveDocumentContext.Requested(text));
            var questionsAsked = 0;
            string? unansweredQuestionError = null;
            var questionRepairs = 0;
            var dialogRequested = attachments.Count == 0 && SelectionRequest.RequiresDialog(text);
            var persistenceRequest = attachments.Count == 0 ? PdmPersistenceRequest.Parse(text) : null;
            var creationRequest = attachments.Count == 0 && persistenceRequest == null ? PdmCreateRequest.Parse(text) : null;
            var creationPlan = persistenceRequest != null ? await persistenceRequest.Resolve(mcp, trace => Trace?.Invoke(trace), cancellationToken, AskUserAsync)
                : creationRequest == null ? null : await creationRequest.Resolve(mcp, trace => Trace?.Invoke(trace), cancellationToken, AskUserAsync, turnResponseLanguage);
            if (creationPlan?.Answer != null) {
                Remember([new AiMessage { Role = "user", Content = text }, new AiMessage { Role = "assistant", Content = creationPlan.Answer }]);
                return creationPlan.Answer;
            }
            var exposure = new ToolExposure(tools, compact: provider is OllamaProvider, context: turnContext);
            var listNames = attachments.Count == 0 ? PdmListRequest.Tools(text) : [];
            if (listNames.Any(name => !tools.Any(t => t.Name == name && !t.RequiresConfirmation))) listNames = [];
            var inventory = new PdmInventory(listNames.Length > 0 ? "list all " + text : "");
            var messages = new List<AiMessage>
            {
                new()
                {
                    Role = "system",
                    Content = ModelInstructions.Build(exposure.Active, exposure.Catalog, tools.Length > 0, turnResponseLanguage, turnDeveloperMode, turnContext, selectedDocument)
                }
            };
            IReadOnlyList<IReadOnlyList<AiMessage>> history;
            lock (historyGate) history = turns.ToArray();
            if (listNames.Length == 0 && creationPlan == null) foreach (var turn in history) messages.AddRange(ModelHistory.ForTurn(turn));
            else if (listNames.Length > 0) messages[0].Content = "Call the supplied read-only TopSolid list tools for the user's requested categories, together in one response, with limit=100 and offset=0. Do not guess names. Studio renders the complete list from tool receipts; do not write or summarize the list yourself. " + ResponseLanguages.Instruction(turnResponseLanguage);
            if (listNames.Length > 0 && selectedDocument != null) messages[0].Content += "\n" + selectedDocument.ModelInstruction;
            var start = messages.Count;
            interruptedMessages = messages;
            interruptedStart = start;
            messages.Add(userMessage);
            var hasAttachments = messages.Any(m => m.Images.Count > 0 || (m.UserIntent != null && m.UserIntent != m.Content));
            var callsExecuted = 0;
            var emptyResponseRepairs = 0;
            if (creationPlan == null && listNames.Length == 0 && ActiveDocumentContext.Requested(text) && tools.Any(t => t.Name == ActiveDocumentContext.Tool && !t.RequiresConfirmation)) {
                var activeContext = await ActiveDocumentContext.Fetch(mcp, trace => Trace?.Invoke(trace), cancellationToken);
                messages.AddRange(activeContext);
                foreach (var receipt in activeContext.Where(m => m.Role == "tool"))
                {
                    var activeReceipt = JsonConvert.DeserializeObject<McpToolResult>(receipt.Content)!;
                    activeTarget.Capture(receipt.ToolName!, activeReceipt);
                    questionSources.Capture(receipt.ToolCallId!, receipt.ToolName!, new JObject(), activeReceipt);
                    if (AskUserAsync != null || ShowListAsync != null) receipt.Content = questionSources.ExposeSource(receipt.ToolCallId!, receipt.Content);
                }
                callsExecuted++;
            }
            var furtherChangesBlocked = false;
            var invalidProposals = 0;
            var submittedChanges = new List<(string Name, JObject Arguments)>();
            var schemaOnlyToolCalls = new HashSet<string>(StringComparer.Ordinal);
            var schemaSelectionRepairs = 0;
            for (var round = 0; round < 16; round++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var exposedTools = creationPlan?.Call != null ? tools.Where(t => t.Name == creationPlan.Call.Name).ToArray() : listNames.Length == 0 ? exposure.Active : tools.Where(t => listNames.Contains(t.Name)).ToArray();
                if (AskUserAsync != null && creationPlan == null && listNames.Length == 0) exposedTools = [.. exposedTools, QuestionSources.Definition];
                if (ShowListAsync != null && creationPlan == null && listNames.Length == 0) exposedTools = [.. exposedTools, StudioListTool.Definition];
                if (creationPlan == null && listNames.Length == 0) exposedTools = [.. exposedTools, .. preparationTools];
                AiReply reply;
                if (creationPlan?.Call != null) {
                    Trace?.Invoke(new ChatTrace("PDM", "Explicit PDM action uses verified MCP scope and the normal confirmation path; no model inference required."));
                    reply = new AiReply { ToolCalls = [creationPlan.Call] };
                } else {
                    LastResponseUsedModel = true;
                    if (listNames.Length == 0) messages[0].Content = ModelInstructions.Build(exposedTools, exposure.Catalog, tools.Length > 0, turnResponseLanguage, turnDeveloperMode, turnContext, selectedDocument);
                    if (exposedTools.Any(t => t.Name == QuestionSources.ToolName)) messages[0].Content += "\n" + QuestionSources.Instructions;
                    messages[0].Content += "\n" + camWorkflow.Instructions;
                    if (hasAttachments) messages[0].Content += "\n" + ChatAttachments.ModelBoundary;
                    Trace?.Invoke(new ChatTrace("Model", $"Request {round + 1}; {tools.Length} MCP tools discovered, {exposedTools.Length} tool schemas supplied; input {messages.Sum(MessageSize):N0} message characters + {exposedTools.Sum(t => t.InputSchema.ToString(Formatting.None).Length + t.Description.Length):N0} schema characters; provider={provider.GetType().Name}."));
                    var modelTimer = System.Diagnostics.Stopwatch.StartNew();
                    try { reply = await provider.CompleteAsync(messages, exposedTools, cancellationToken);
                        if (reply.Metrics != null) Trace?.Invoke(new ChatTrace("Model metrics", reply.Metrics.ToString(Formatting.None))); }
                    catch (AiProviderException error) when (error.EmptyResponse && emptyResponseRepairs++ == 0)
                    {
                        Trace?.Invoke(new ChatTrace("Model recovery", "Empty provider reply; requesting one continuation with the existing receipts."));
                        messages.Add(ModelFeedback.Create("The provider returned no text or tool calls. Complete the current request from the available evidence, or choose the required tool. State any missing evidence. Do not repeat completed actions."));
                        continue;
                    }
                    finally { Trace?.Invoke(new ChatTrace("Timing", $"Model request {round + 1}: {modelTimer.Elapsed.TotalSeconds:F2} s")); }
                }
                cancellationToken.ThrowIfCancellationRequested();
                if (reply.ToolCalls.Count > 24 - callsExecuted)
                    throw new InvalidOperationException("The model exceeded the 24-tool-call limit. Start a shorter request.");
                messages.Add(new AiMessage { Role = "assistant", Content = reply.Content, ToolCalls = reply.ToolCalls, Thinking = reply.Thinking, ProviderContent = reply.ProviderContent, ExtraContent = reply.ExtraContent });
                if (reply.ToolCalls.Count == 0)
                {
                    if (schemaOnlyToolCalls.Count > 0)
                    {
                        if (++schemaSelectionRepairs > 2)
                        {
                            const string notExecuted = "The requested TopSolid action was not executed. Tool schema loading is not a creation receipt; no document was created.";
                            messages[^1] = new AiMessage { Role = "assistant", Content = notExecuted };
                            Remember(messages.Skip(start).ToArray());
                            return notExecuted;
                        }
                        messages.Add(ModelFeedback.Create(
                            "The previous round only loaded MCP schemas for " + string.Join(", ", schemaOnlyToolCalls) + ". No native TopSolid action was executed. If still needed for the current request, call the loaded tool with its exact arguments and wait for its receipt. Otherwise explain the limitation. Do not report success from schema selection."));
                        continue;
                    }
                    if (unansweredQuestionError != null)
                    {
                        if (questionRepairs++ < 2)
                        {
                            messages.Add(ModelFeedback.Create("The question dialog was NOT opened. Correct studio_ask_user using successful receipts from this turn. Use /items for operation cards, never /structuredContent/items/operation. Do not claim success or deny UI capability. Error: " + unansweredQuestionError));
                            continue;
                        }
                        var failed = StudioStrings.Get("Question.Unavailable");
                        messages[^1] = new AiMessage { Role = "assistant", Content = failed };
                        Remember(messages.Skip(start).ToArray());
                        return failed;
                    }
                    if (dialogRequested && !questionAnswered)
                    {
                        if (questionRepairs++ < 2)
                        {
                            messages.Add(ModelFeedback.Create("The user explicitly requested an object selection dialog. Do not answer with prose or an identifier. Read a successful named-object receipt and call studio_ask_user with receipt-backed sources on this round. Only continue after the user has answered the dialog."));
                            continue;
                        }
                        var failed = StudioStrings.Get("Question.Unavailable");
                        messages[^1] = new AiMessage { Role = "assistant", Content = failed };
                        Remember(messages.Skip(start).ToArray());
                        return failed;
                    }
                    if (listNames.Length > 0 && !listNames.All(inventory.HasCategory))
                        throw new InvalidOperationException("The model did not query all requested PDM lists. No unverified names are displayed. Try the request again.");
                    if (string.IsNullOrWhiteSpace(reply.Content)) throw new InvalidOperationException("The model returned an empty answer.");
                    while (callsExecuted < 24 && inventory.NextPage() is { } page)
                    {
                        if (!tools.Any(t => t.Name == page.Tool && !t.RequiresConfirmation)) break;
                        var arguments = new JObject { ["offset"] = page.Offset, ["limit"] = 100 };
                        Trace?.Invoke(new ChatTrace("Tool call", page.Tool + " " + arguments.ToString(Formatting.None)));
                        var receipt = await mcp.CallToolAsync(page.Tool, arguments, cancellationToken);
                        callsExecuted++;
                        Trace?.Invoke(new ChatTrace(receipt.IsError ? "Tool error" : "Tool result", JsonConvert.SerializeObject(receipt)));
                        inventory.Capture(page.Tool, receipt);
                        if (receipt.IsError || inventory.NextPage() == page) break;
                    }
                    var answer = changeStatus.Append(inventory.Render() ?? reply.Content, turnResponseLanguage);
                    messages[^1] = new AiMessage { Role = "assistant", Content = answer };
                    Remember(messages.Skip(start).ToArray());
                    return answer;
                }
                var ids = new HashSet<string>(StringComparer.Ordinal);
                if (reply.ToolCalls.Any(call => string.IsNullOrWhiteSpace(call.Id) || !ids.Add(call.Id)))
                    throw new InvalidOperationException("The model returned a missing or duplicate tool call ID.");
                foreach (var call in reply.ToolCalls)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var toolTimer = System.Diagnostics.Stopwatch.StartNew();
                    var confirmationSeconds = 0.0;
                    callsExecuted++;
                    Trace?.Invoke(new ChatTrace("Tool call", call.Name + " " + call.Arguments.ToString(Formatting.None)));
                    McpToolResult result;
                    var declined = false;
                    var questionCancelled = false;
                    var localParameterEditor = false;
                    var invalidProposal = false;
                    var changesDocument = tools.Any(t => t.Name == call.Name && t.RequiresConfirmation);
                    var workflowError = camWorkflow.AllCuttingConditions && changesDocument ? "This request is read-only. No change was prepared or executed." :
                        camWorkflow.Validate(call) ?? activeTarget.Validate(call, changesDocument);
                    if (!string.IsNullOrEmpty(call.ArgumentsError))
                    {
                        invalidProposal = true;
                        result = McpToolResult.Error("Invalid tool arguments: " + call.ArgumentsError);
                    }
                    else if (workflowError != null)
                    {
                        invalidProposal = true;
                        result = McpToolResult.Error(workflowError);
                    }
                    else if (call.Name == PdmBrowseTool.Name && exposedTools.Any(t => t.Name == call.Name))
                    {
                        try
                        {
                            if (reply.ToolCalls.Count != 1) throw new ArgumentException("Invoke the document browser alone.");
                            var options = PdmBrowseTool.Parse(call.Arguments);
                            var completed = await CamDocumentBrowseRequest.Run(text, mcp, AskUserAsync, ShowListAsync, ConfirmChangeAsync,
                                trace => Trace?.Invoke(trace), cancellationToken, selectedDocument, options);
                            if (completed == null) result = McpToolResult.Error("The document browser is unavailable.");
                            else
                            {
                                messages.Add(new AiMessage { Role = "tool", ToolCallId = call.Id, ToolName = call.Name,
                                    Content = ToolResultContext.Serialize(new McpToolResult { StructuredContent = new JObject { ["workflowFinished"] = true, ["message"] = completed[^1].Content } }) });
                                messages.AddRange(completed.Skip(1)); Remember(messages.Skip(start).ToArray()); return completed[^1].Content;
                            }
                        }
                        catch (ArgumentException error) { result = McpToolResult.Error(error.Message); }
                        finally { CloseDialogFlow?.Invoke(); }
                    }
                    else if (PreviewWorkflowTools.Contains(call.Name) && exposedTools.Any(t => t.Name == call.Name))
                    {
                        if (call.Arguments.Count != 0 || reply.ToolCalls.Count != 1)
                            result = McpToolResult.Error("Invoke one native preview workflow alone with empty arguments.");
                        else
                        {
                            var completed = call.Name switch
                            {
                                PreviewWorkflowTools.Document => await GraphicPreviewRequest.Run(text, mcp, ShowGraphicPreviewAsync, trace => Trace?.Invoke(trace), cancellationToken, modelSelected: true),
                                PreviewWorkflowTools.Tool => await ToolPreviewRequest.Run(text, mcp, AskUserAsync, ShowGraphicPreviewAsync, trace => Trace?.Invoke(trace), cancellationToken, modelSelected: true),
                                _ => await ToolpathPreviewRequest.Run(text, mcp, AskUserAsync, ShowGraphicPreviewAsync, trace => Trace?.Invoke(trace), cancellationToken, modelSelected: true)
                            };
                            if (completed == null) result = McpToolResult.Error("The native preview workflow is unavailable; no preview was displayed.");
                            else
                            {
                                messages.Add(new AiMessage { Role = "tool", ToolCallId = call.Id, ToolName = call.Name,
                                    Content = ToolResultContext.Serialize(new McpToolResult { StructuredContent = new JObject { ["workflowFinished"] = true, ["message"] = completed[^1].Content } }) });
                                messages.AddRange(completed.Skip(1)); Remember(messages.Skip(start).ToArray()); return completed[^1].Content;
                            }
                        }
                    }
                    else if (CamPreparationTools.Contains(call.Name) && exposedTools.Any(t => t.Name == call.Name))
                    {
                        if (furtherChangesBlocked)
                            result = McpToolResult.Error("Further changes are blocked for this turn. Review the prior result before starting a CAM preparation workflow.");
                        else if (call.Arguments.Count != 0 || reply.ToolCalls.Count != 1)
                            result = McpToolResult.Error("Invoke one reviewed CAM workflow alone with empty arguments. Its scope is the current user request; selection is not authorization.");
                        else
                        {
                            async Task<bool> ConfirmWorkflow(JObject proposal, CancellationToken token)
                            {
                                var approved = await ConfirmChangeAsync!(proposal, token);
                                changeAttempted |= approved;
                                return approved;
                            }
                            async Task<CamAutomationPlan?> ConfirmMethods(CamAutomationPlan plan, CancellationToken token)
                            {
                                var approved = await ConfirmCamMethodsAsync!(plan, token);
                                changeAttempted |= approved != null;
                                return approved;
                            }
                            IReadOnlyList<AiMessage> completed = call.Name == CamPreparationTools.Colors
                                ? await CamColorPreparation.Run(text, attachments, provider, mcp, turnPalette, turnResponseLanguage,
                                    AskUserAsync, ReviewCamColorsAsync, ConfirmWorkflow, trace => Trace?.Invoke(trace), () => LastResponseUsedModel = true, cancellationToken)
                                : await CamAutomationPreparation.Run(text, attachments, provider, mcp, turnMethods,
                                    call.Name == CamPreparationTools.Resume ? PreparedCamPlan : null, turnResponseLanguage,
                                    AskUserAsync, ReviewCamAutomationAsync, ConfirmMethods, ConfirmWorkflow,
                                    plan => { SaveCamPlan?.Invoke(plan); PreparedCamPlan = plan.Snapshot(); }, trace => Trace?.Invoke(trace), () => LastResponseUsedModel = true, cancellationToken);
                            messages.Add(new AiMessage { Role = "tool", ToolCallId = call.Id, ToolName = call.Name,
                                Content = ToolResultContext.Serialize(new McpToolResult { StructuredContent = new JObject {
                                    ["workflowFinished"] = true, ["message"] = "Outcome and native receipts follow. Workflow completion alone is not proof of a change." } }) });
                            messages.AddRange(completed.Skip(1));
                            Remember(messages.Skip(start).ToArray());
                            return completed[^1].Content;
                        }
                    }
                    else if (call.Name == QuestionSources.ToolName && AskUserAsync != null && exposedTools.Any(t => t.Name == call.Name))
                    {
                        UserQuestion? question = null;
                        string? questionError = null;
                        try
                        {
                            if (++questionsAsked > 8) throw new ArgumentException("Question limit reached. Continue with the answers already provided.");
                            question = questionSources.Create(call.Arguments);
                        }
                        catch (ArgumentException error) { invalidProposal = true; questionError = error.Message; }
                        if (question == null)
                        {
                            unansweredQuestionError = questionError ?? "Invalid question. Read current named choices before retrying.";
                            result = McpToolResult.Error(unansweredQuestionError);
                        }
                        else
                        {
                            unansweredQuestionError = null;
                            var questionTimer = System.Diagnostics.Stopwatch.StartNew();
                            var answer = await AskUserAsync(question, cancellationToken);
                            confirmationSeconds = questionTimer.Elapsed.TotalSeconds;
                            cancellationToken.ThrowIfCancellationRequested();
                            questionCancelled = answer == null;
                            questionAnswered |= answer != null;
                            if (answer != null) { camWorkflow.Answered(answer); activeTarget.Answered(answer); }
                            result = new McpToolResult { StructuredContent = answer?.Data ?? new JObject { ["status"] = "cancelled", ["message"] = "User cancelled the question; stop this workflow without further actions." } };
                            localParameterEditor = attachments.Count == 0 && !changeAttempted && EditCamParametersAsync != null &&
                                CamParameterEditRequest.WantsEdit(text) && answer?.Data["selected"] is JArray { Count: > 0 } chosen &&
                                chosen.All(c => (string?)c["sourceTool"] == "topsolid_list_cam_parameters");
                            if (answer?.Image is { } image) { pendingQuestionImages.Add(image); hasAttachments = true; }
                        }
                    }
                    else if (call.Name == StudioListTool.Name && ShowListAsync != null && exposedTools.Any(t => t.Name == call.Name))
                    {
                        result = await studioList.Show(call.Arguments, mcp, ShowListAsync, trace => Trace?.Invoke(trace), cancellationToken);
                    }
                    else if (exposure.IsSelector(call.Name))
                        result = exposure.Select(call.Arguments);
                    else if (!exposedTools.Any(t => string.Equals(t.Name, call.Name, StringComparison.Ordinal)))
                    {
                        if (tools.Any(t => t.Name == call.Name))
                        {
                            schemaOnlyToolCalls.Add(call.Name);
                            result = exposure.Select(new JObject { ["names"] = new JArray(call.Name) });
                        }
                        else result = McpToolResult.Error("Unknown tool. Only call tools from the supplied discovered list.");
                    }
                    else
                    {
                        schemaOnlyToolCalls.Remove(call.Name);
                        var definition = tools.Single(t => t.Name == call.Name);
                        if (!definition.RequiresConfirmation) result = await mcp.CallToolAsync(call.Name, call.Arguments, cancellationToken);
                        else if (reply.ToolCalls.Any(t => t.Name == QuestionSources.ToolName))
                            result = McpToolResult.Error("Do not combine a question and a CAD change in one batch. Use the answer on the next model round and obtain normal change confirmation.");
                        else if (furtherChangesBlocked || submittedChanges.Any(c => c.Name == call.Name && JToken.DeepEquals(c.Arguments, call.Arguments)))
                            result = McpToolResult.Error("Further or repeated changes are blocked for this turn. Ask the user to review the prior result and give a new instruction.");
                        else if (mcp is not IConfirmableMcpClient confirmable || ConfirmChangeAsync == null)
                            result = McpToolResult.Error("This client cannot obtain explicit user confirmation. No change was made.");
                        else
                        {
                            JObject? proposal = null;
                            McpToolResult? preparationFailure = null;
                            try { proposal = await confirmable.PrepareToolAsync(call.Name, call.Arguments, cancellationToken); }
                            catch (StdioMcpClient.McpRequestException ex) { invalidProposal = true; preparationFailure = McpToolResult.Error("The change was not prepared or executed: " + ex.Message); }
                            if (proposal == null) result = preparationFailure ?? throw new InvalidOperationException("MCP returned no change preview. No change was sent.");
                            else
                            {
                                if ((string?)proposal["toolName"] != call.Name || !JToken.DeepEquals(proposal["arguments"], call.Arguments) ||
                                    proposal["target"] is not JObject || string.IsNullOrEmpty((string?)proposal["confirmationToken"]))
                                    throw new InvalidOperationException("Invalid change preview from MCP. No change was sent.");
                                var visibleProposal = (JObject)proposal.DeepClone();
                                visibleProposal.Remove("confirmationToken");
                                var confirmationTimer = System.Diagnostics.Stopwatch.StartNew();
                                var approved = await ConfirmChangeAsync(visibleProposal, cancellationToken);
                                confirmationSeconds = confirmationTimer.Elapsed.TotalSeconds;
                                if (!approved)
                                {
                                    declined = true;
                                    furtherChangesBlocked = true;
                                    result = McpToolResult.Error("User declined this change. No change was made. Do not ask again unless the user requests it.");
                                }
                                else
                                {
                                    cancellationToken.ThrowIfCancellationRequested();
                                    changeAttempted = true;
                                    submittedChanges.Add((call.Name, (JObject)call.Arguments.DeepClone()));
                                    result = await confirmable.CallConfirmedToolAsync(call.Name, call.Arguments, (string)proposal["confirmationToken"]!, cancellationToken);
                                    changeStatus.Capture(result);
                                    furtherChangesBlocked = result.IsError;
                                    Trace?.Invoke(new ChatTrace("CAD change", JsonConvert.SerializeObject(result), call.Name, (JObject)call.Arguments.DeepClone()));
                                }
                            }
                        }
                    }
                    if (call.Name == "topsolid_open_document" && selectedDocument is { } remembered &&
                        string.Equals((string?)call.Arguments["documentId"], remembered.DocumentId, StringComparison.Ordinal))
                        selectedDocument = SelectedPdmDocument.ApplyOpenResult(remembered, result) ?? selectedDocument;
                    else if (call.Name == "topsolid_open_document_by_name" && SelectedPdmDocument.FromOpenResult(result) is { } openedByName)
                        selectedDocument = openedByName;
                    inventory.Capture(call.Name, result);
                    if (!invalidProposal) camWorkflow.Capture(call.Name, call.Arguments, result);
                    activeTarget.Capture(call.Name, result);
                    questionSources.Capture(call.Id, call.Name, call.Arguments, result);
                    studioList.Capture(call.Id, tools.FirstOrDefault(t => t.Name == call.Name), call.Arguments, result);
                    var content = ToolResultContext.Serialize(result);
                    if (AskUserAsync != null || ShowListAsync != null) content = questionSources.ExposeSource(call.Id, content);
                    if (content.Length > 64000)
                        content = JsonConvert.SerializeObject(McpToolResult.Error("Tool output exceeded the 64,000-character limit."));
                    Trace?.Invoke(new ChatTrace(result.IsError ? "Tool error" : "Tool result", JsonConvert.SerializeObject(result), call.Name, (JObject)call.Arguments.DeepClone()));
                    Trace?.Invoke(new ChatTrace("Timing", $"Tool {call.Name}: {Math.Max(0, toolTimer.Elapsed.TotalSeconds - confirmationSeconds):F2} s; user confirmation: {confirmationSeconds:F2} s"));
                    messages.Add(new AiMessage { Role = "tool", Content = content, ToolCallId = call.Id, ToolName = call.Name });
                    if (invalidProposal && ++invalidProposals >= 3)
                        throw new InvalidOperationException("Stopped after three invalid tool proposals. Those proposals were not executed. Correct the input before trying again. Last error: " + content[..Math.Min(content.Length, 1000)]);
                    if (declined || questionCancelled)
                    {
                        // Complete the model's tool-result group without running
                        // its remaining calls or requesting a fresh confirmation.
                        foreach (var pending in reply.ToolCalls.SkipWhile(c => c.Id != call.Id).Skip(1))
                            messages.Add(new AiMessage { Role = "tool", ToolCallId = pending.Id, ToolName = pending.Name,
                                Content = JsonConvert.SerializeObject(McpToolResult.Error("Not executed: the user cancelled and this turn stopped.")) });
                        var answer = questionCancelled ? StudioStrings.Get(changeAttempted ? "Question.CancelledAfterChange" : "Question.Cancelled") :
                            changeAttempted ? "This change was declined. The workflow stopped; earlier action receipts remain in the chat." : "Change declined. No changes were made.";
                        messages.Add(new AiMessage { Role = "assistant", Content = answer });
                        Remember(messages.Skip(start).ToArray());
                        return answer;
                    }
                    if (creationPlan != null) {
                        if (persistenceRequest == null && call.Name == "topsolid_create_document" &&
                            SelectedPdmDocument.FromCreationResult(result) is { } createdDocument)
                        {
                            lock (historyGate) selectedDocument = createdDocument;
                        }
                        var answer = persistenceRequest != null ? PdmPersistenceRequest.Render(result) : PdmCreateRequest.Render(result);
                        messages.Add(new AiMessage { Role = "assistant", Content = answer });
                        Remember(messages.Skip(start).ToArray());
                        return answer;
                    }
                    if (localParameterEditor)
                    {
                        // The typed request already asked to edit. Selection and value entry are local UI steps.
                        foreach (var pending in reply.ToolCalls.SkipWhile(c => c.Id != call.Id).Skip(1))
                            messages.Add(new AiMessage { Role = "tool", ToolCallId = pending.Id, ToolName = pending.Name,
                                Content = ToolResultContext.Serialize(McpToolResult.Error("Replaced by the local selected-parameter editor; not executed.")) });
                        var edited = await CamParameterEditRequest.Run("edit selected CAM parameters", messages.Skip(start).ToArray(), mcp,
                            EditCamParametersAsync, ConfirmChangeAsync, trace => Trace?.Invoke(trace), cancellationToken);
                        if (edited == null) throw new InvalidOperationException("Local CAM editing was not resolved.");
                        messages.AddRange(edited.Skip(1)); Remember(messages.Skip(start).ToArray()); return edited[^1].Content;
                    }
                }
                if (pendingQuestionImages.Count > 0)
                {
                    messages.Add(ChatAttachments.CreateUserMessage("Image supplied in response to the question. Use as reference data for the existing request.", pendingQuestionImages));
                    pendingQuestionImages.Clear();
                }
                if (camWorkflow.HasInventory)
                {
                    // Finish this read-only inventory locally. Each continuation
                    // remains a real paired tool exchange in the diagnostic history.
                    while (callsExecuted < 24 && camWorkflow.NextPage() is { } arguments)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var call = new AiToolCall { Id = "studio_cam_" + Guid.NewGuid().ToString("N"), Name = CamWorkflow.ListTool, Arguments = arguments, ClientInitiated = true };
                        messages.Add(new AiMessage { Role = "assistant", ToolCalls = [call] });
                        Trace?.Invoke(new ChatTrace("Tool call", call.Name + " " + arguments.ToString(Formatting.None)));
                        var pageTimer = System.Diagnostics.Stopwatch.StartNew();
                        McpToolResult receipt;
                        try { receipt = await mcp.CallToolAsync(call.Name, arguments, cancellationToken); }
                        finally { Trace?.Invoke(new ChatTrace("Timing", $"Tool {call.Name}: {pageTimer.Elapsed.TotalSeconds:F2} s; user confirmation: 0.00 s")); }
                        callsExecuted++;
                        Trace?.Invoke(new ChatTrace(receipt.IsError ? "Tool error" : "Tool result", JsonConvert.SerializeObject(receipt), call.Name, arguments));
                        var pageContent = ToolResultContext.Serialize(receipt);
                        if (pageContent.Length > 64000) pageContent = ToolResultContext.Serialize(McpToolResult.Error("Tool output exceeded the 64,000-character limit."));
                        messages.Add(new AiMessage { Role = "tool", ToolCallId = call.Id, ToolName = call.Name, Content = pageContent });
                        camWorkflow.Capture(call.Name, arguments, receipt);
                    }
                    var answer = camWorkflow.Render();
                    messages.Add(new AiMessage { Role = "assistant", Content = answer });
                    Remember(messages.Skip(start).ToArray());
                    Trace?.Invoke(new ChatTrace("Inventory", "Displayed all retrieved cutting-condition rows directly; no model summarization or repeated inventory payload."));
                    return answer;
                }
                if (listNames.Length > 0 && listNames.All(inventory.HasCategory))
                {
                    while (callsExecuted < 24 && inventory.NextPage() is { } page)
                    {
                        var arguments = new JObject { ["offset"] = page.Offset, ["limit"] = 100 };
                        Trace?.Invoke(new ChatTrace("Tool call", page.Tool + " " + arguments.ToString(Formatting.None)));
                        var receipt = await mcp.CallToolAsync(page.Tool, arguments, cancellationToken);
                        callsExecuted++;
                        Trace?.Invoke(new ChatTrace(receipt.IsError ? "Tool error" : "Tool result", JsonConvert.SerializeObject(receipt)));
                        inventory.Capture(page.Tool, receipt);
                        if (receipt.IsError || inventory.NextPage() == page) break;
                    }
                    var answer = inventory.Render()!;
                    messages.Add(new AiMessage { Role = "assistant", Content = answer });
                    Trace?.Invoke(new ChatTrace("Inventory", "Displayed MCP records directly; no model follow-up or record retransmission required."));
                    Remember(messages.Skip(start).ToArray());
                    return answer;
                }
            }
            throw new InvalidOperationException("Stopped after 16 model rounds. Check the completed tool receipts before continuing this workflow in another message.");
        }
        catch (Exception error)
        {
            var hasRecordedTools = interruptedMessages?.Skip(interruptedStart).Any(m => m.Role == "tool") == true;
            if (!changeAttempted && !questionAnswered && !hasRecordedTools)
                Remember([userMessage, new AiMessage { Role = "assistant", Content = "The turn was interrupted before a CAD change was submitted. The user request above is still context, not permission to repeat anything. Error: " + error.Message }]);
            if ((changeAttempted || questionAnswered || hasRecordedTools) && interruptedMessages != null)
            {
                // Keep receipts across a cancelled/failed model follow-up so a completed change is not forgotten.
                var original = interruptedMessages.Skip(interruptedStart).ToArray();
                var completed = new List<AiMessage>();
                for (var i = 0; i < original.Length; i++)
                {
                    var message = original[i]; completed.Add(message);
                    if (message.Role != "assistant" || message.ToolCalls.Count == 0) continue;
                    var received = new Dictionary<string, AiMessage>();
                    while (i + 1 < original.Length && original[i + 1].Role == "tool")
                    { var receipt = original[++i]; received[receipt.ToolCallId!] = receipt; }
                    foreach (var call in message.ToolCalls)
                        completed.Add(received.TryGetValue(call.Id, out var receipt) ? receipt : new AiMessage { Role = "tool", ToolCallId = call.Id, ToolName = call.Name,
                            Content = "Turn interrupted. This call has no confirmed result; inspect TopSolid before proposing any repeat change." });
                }
                if (pendingQuestionImages.Count > 0)
                    completed.Add(ChatAttachments.CreateUserMessage("Image supplied in response to the question. Use as reference data for the existing request.", pendingQuestionImages));
                completed.Add(new AiMessage { Role = "assistant", Content = changeAttempted
                    ? "The conversation was interrupted after a confirmed CAD change was submitted. Check the tool receipts and current TopSolid state before proceeding."
                    : questionAnswered ? "The conversation was interrupted after the user answered a question. Preserve the recorded input; no CAD change was submitted. Re-read live object identities before preparing a change."
                    : "The conversation was interrupted after tool reads. Preserve these receipts as historical evidence; no CAD change was submitted. Error: " + error.Message });
                Remember(completed);
            }
            throw;
        }
        finally { sendGate.Release(); }
    }

    private void Remember(IReadOnlyList<AiMessage> turn)
    {
        lock (historyGate)
        {
            if (pendingPdmSelection is { } row)
            {
                var id = "pdm-selection-" + Guid.NewGuid().ToString("N");
                var completed = turn.ToList();
                var insertAt = completed.Count > 0 && completed[^1].Role == "assistant" && completed[^1].ToolCalls.Count == 0 ? completed.Count - 1 : completed.Count;
                completed.InsertRange(insertAt, new AiMessage[]
                {
                    new() { Role = "assistant", ToolCalls = [new AiToolCall { Id = id, Name = QuestionSources.ToolName, Arguments = new JObject(), ClientInitiated = true }] },
                    new() { Role = "tool", ToolCallId = id, ToolName = QuestionSources.ToolName,
                        Content = ToolResultContext.Serialize(new McpToolResult { StructuredContent = new JObject
                        { ["status"] = "answered", ["selected"] = new JArray(new JObject { ["value"] = row.DeepClone() }) } }) }
                });
                turn = completed;
                pendingPdmSelection = null;
            }
            var selected = SelectedPdmDocument.FromTurn(turn);
            if (selected != null) selectedDocument = selected;
            turns.Enqueue(turn);
            localPreviousTurn = turn.Select(CloneMessage).ToArray();
            // A large latest turn must not erase its own approved change receipts.
            while (turns.Count > 1 && (turns.Count > 10 || turns.Sum(t => t.Sum(MessageSize)) > 100000 ||
                turns.Sum(t => t.Sum(m => m.Images.Sum(i => (long)i.ByteLength))) > ChatAttachments.MaximumTotalImageBytes)) turns.Dequeue();
        }
    }

    private static long MessageSize(AiMessage message) => (long)(message.Content?.Length ?? 0) +
        (message.Thinking?.Length ?? 0) + (message.ProviderContent?.ToString().Length ?? 0) + (message.ExtraContent?.ToString().Length ?? 0) +
        message.ToolCalls.Sum(c => (long)c.Arguments.ToString().Length + (c.RawArguments?.Length ?? 0) + (c.ExtraContent?.ToString().Length ?? 0));

    private static AiMessage CloneMessage(AiMessage message) => new()
    {
        Role = message.Role,
        Content = message.Content,
        UserIntent = message.UserIntent,
        IsApplicationFeedback = message.IsApplicationFeedback,
        Images = message.Images.ToArray(),
        ToolCallId = message.ToolCallId,
        ToolName = message.ToolName,
        Thinking = message.Thinking,
        ProviderContent = (JArray?)message.ProviderContent?.DeepClone(),
        ExtraContent = (JObject?)message.ExtraContent?.DeepClone(),
        ToolCalls = message.ToolCalls.Select(call => new AiToolCall
        {
            Id = call.Id,
            ClientInitiated = call.ClientInitiated,
            Name = call.Name,
            Arguments = (JObject)call.Arguments.DeepClone(),
            ExtraContent = (JObject?)call.ExtraContent?.DeepClone(),
            ArgumentsError = call.ArgumentsError,
            RawArguments = call.RawArguments
        }).ToArray()
    };
}
