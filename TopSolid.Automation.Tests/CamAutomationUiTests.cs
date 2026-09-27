using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio;
using TopSolid.Automation.AI.Studio.Appearance;
using TopSolid.Automation.AI.Studio.Localization;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.AI.Studio.Preview;

namespace TopSolid.Automation.Tests;

internal static partial class UiShellTests
{
    internal static bool CamAutomationOnly;
    private static async Task VerifyCamAutomationUi(string output)
    {
        foreach (var language in new[] { "en", "ko", "fr", "ja", "es", "pt" }) foreach (var dark in new[] { false, true })
        {
            StudioStrings.Apply(language); TopSolidTheme.Apply(new(dark, dark ? "Dark" : "Classic", "CAM automation UI fixture"));
            var colorClient = new NoFaceMeshClient();
            var colorPlan = CamAutomationTests.Plan().Steps[0].Colors;
            using (var colorReview = new CamColorReviewWindow(colorPlan, colorClient) { Left = -20000, Top = -20000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual }) {
                colorReview.Show();
                var colorPreview = (GraphicPreviewPane)Field(colorReview, "preview")!;
                await Layout(colorReview);
                var colorGrid = (DataGrid)Field(colorReview, "grid")!;
                var colorRow = (CamColorReviewWindow.Row)colorGrid.Items[0];
                Check.True(colorPreview.Scene == null && colorRow.GeometrySummary.Length > 0 && colorRow.GeometryDetails.Length > 0, "Automation API geometry facts were not shown independently of a face mesh");
                colorRow.Include = false;
                colorRow.Include = true; colorRow.RoleKey = "roughing";
                Check.Equal((byte)128, ((SolidColorBrush)colorRow.AfterBrush!).Color.G, "Role edit failed to update the visible color swatch");
                Check.Equal(0, colorClient.Reads, "Face review requested the removed native mesh add-in");
                await Layout(colorReview);
                if (language == "ko") Render(colorReview, Path.Combine(output, $"cam-color-no-method-{(dark ? "dark" : "light")}.png"));
                colorReview.Close();
            }
            var plan = CamAutomationTests.Plan();
            plan.DocumentName = "CAM fixture · Mold plate"; plan.WorkpieceName = "Mold plate"; plan.MachiningStageName = "Machining 1";
            using var review = new CamAutomationReviewWindow(plan, [CamAutomationTests.Method()]) { Left = -20000, Top = -20000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            review.Show();
            var preview = (GraphicPreviewPane)Field(review, "preview")!;
            await Layout(review);
            Check.True(preview.Scene == null && ((TextBlock)Field(review, "status")!).Text.Contains("Automation API", StringComparison.Ordinal), "CAM analysis was still coupled to face tessellation");
            var grid = (DataGrid)Field(review, "processes")!;
            var process = (CamAutomationReviewWindow.ProcessRow)grid.Items[0]; process.Include = false; await Layout(review);
            process.Include = true;
            Check.True(grid.Focusable, "CAM review is not keyboard accessible");
            if (language is "ko" or "en") Render(review, Path.Combine(output, $"cam-automation-review-{language}-{(dark ? "dark" : "light")}.png"));
            review.Width = review.MinWidth; await Layout(review);
            Check.True(review.ActualWidth >= review.MinWidth, "Review minimum layout"); review.Close();
            var execution = new CamMethodExecutionWindow(plan) { Left = -20000, Top = -20000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            execution.Show(); await Layout(execution);
            if (language == "ko") Render(execution, Path.Combine(output, $"cam-automation-confirm-{(dark ? "dark" : "light")}.png")); execution.Close();
            var catalog = new CamMethodCatalogWindow([CamAutomationTests.Method()], new CamAutomationTests.Client()) { Left = -20000, Top = -20000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            catalog.Show(); await Layout(catalog); if (language == "ko") Render(catalog, Path.Combine(output, $"cam-automation-catalog-{(dark ? "dark" : "light")}.png")); catalog.Close();
            var editor = new CamMethodEditorWindow(CamAutomationTests.Method(), [], new CamAutomationTests.Client()) { Left = -20000, Top = -20000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            editor.Show(); await Layout(editor);
            if (language == "ko") Render(editor, Path.Combine(output, $"cam-automation-registration-{(dark ? "dark" : "light")}.png")); editor.Close();
            var chooser = new CamMethodBrowserWindow(new CamMethodBrowserTests.Client()) { Left = -20000, Top = -20000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            chooser.Show(); await Layout(chooser);
            await PdmBrowserTests.NavigateMethodCards(chooser);
            if (language is "ko" or "en") Render(chooser, Path.Combine(output, $"cam-pdm-explorer-{language}-{(dark ? "dark" : "light")}.png"));
            chooser.Width = chooser.MinWidth; await Layout(chooser); chooser.Close();
        }
        var uncertain = CamAutomationTests.Plan(); uncertain.Steps.Clear(); uncertain.Geometry[0]!["proposalReason"] = "Insufficient evidence for machining role.";
        using (var uncertainReview = new CamAutomationReviewWindow(uncertain, [CamAutomationTests.Method()]) { Left = -20000, Top = -20000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual }) {
            uncertainReview.Show(); var preview = (GraphicPreviewPane)Field(uncertainReview, "preview")!;
            await Layout(uncertainReview);
            var targets = (DataGrid)Field(uncertainReview, "targets")!;
            Check.True(targets.Items.Count == 1 && targets.IsReadOnly, "Unassigned geometry disappeared when no process could be proposed");
            Check.Equal("Insufficient evidence for machining role.", ((CamColorReviewWindow.Row)targets.Items[0]).Reason, "Uncertainty reason was hidden"); uncertainReview.Close();
        }
        StudioStrings.Apply("en"); Console.WriteLine("PASS CAM automation UI: API face facts and bounds, visible RGB swatches, process exclusion, themes, languages and dialogs.");
    }
    private sealed class NoFaceMeshClient : IGraphicPreviewClient
    {
        internal int Reads;
        public Task<JObject> GetGraphicPreviewAsync(JObject target, CancellationToken token) => throw new InvalidOperationException("Use private preview data transfer");
        public Task<GraphicPreviewData> GetGraphicPreviewDataAsync(JObject target, CancellationToken token)
        {
            Reads++; throw new InvalidOperationException("The CAM analysis review must not request a native per-face mesh.");
        }
    }
}
