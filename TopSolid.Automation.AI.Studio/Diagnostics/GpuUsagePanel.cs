using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using TopSolid.Automation.AI.Studio.Localization;

namespace TopSolid.Automation.AI.Studio.Diagnostics;

/// <summary>A passive local-machine view. Remote/cloud model hardware is never inferred from local counters.</summary>
internal sealed class GpuUsagePanel : Grid, IDisposable
{
    private static readonly DependencyProperty AnimatedLoadProperty = DependencyProperty.Register(
        nameof(AnimatedLoad), typeof(double), typeof(GpuUsagePanel), new PropertyMetadata(0d, OnAnimatedLoadChanged));
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock updated = new() { FontSize = 11, Margin = new Thickness(0, 4, 0, 12) };
    private readonly TextBlock hint = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock adapterHeading = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
    private readonly ComboBox adapterSelector = new() { MinHeight = 32, DisplayMemberPath = nameof(AdapterOption.DisplayName), SelectedValuePath = nameof(AdapterOption.Id) };
    private readonly TextBlock loadLabel = new() { FontSize = 12 };
    private readonly TextBlock loadValue = new() { FontSize = 36, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 8) };
    private readonly ProgressBar loadProgress = new() { Height = 12, Minimum = 0, Maximum = 100 };
    private readonly TextBlock loadDetail = new() { FontSize = 11, Margin = new Thickness(0, 7, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock dedicatedLabel = new() { FontSize = 12 };
    private readonly TextBlock dedicatedValue = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 7) };
    private readonly TextBlock dedicatedPercent = new() { FontSize = 26, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 1, 0, 0) };
    private readonly ProgressBar dedicatedProgress = new() { Height = 12, Minimum = 0, Maximum = 100 };
    private readonly TextBlock sharedLabel = new() { FontSize = 12 };
    private readonly TextBlock sharedValue = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 7) };
    private readonly TextBlock sharedPercent = new() { FontSize = 26, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 1, 0, 0) };
    private readonly ProgressBar sharedProgress = new() { Height = 12, Minimum = 0, Maximum = 100 };
    private readonly TextBlock historyHeading = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 8) };
    private readonly GpuMemoryHistoryChart history = new() { Height = 132 };
    private readonly List<TextBlock> memoryAxisLabels = [];
    private readonly StackPanel adapterLegend = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
    private CancellationTokenSource? sampling;
    private bool updatingSelector;
    private bool disposed;
    private bool hasAnimatedLoad;
    private string? selectedAdapterId;
    private GpuUsageSample? lastSample;

    public GpuUsagePanel()
    {
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new());
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        Children.Add(status);
        SetRow(updated, 1); Children.Add(updated);
        updated.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 330 });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 190 });

        var memoryPanel = new Border { Padding = new Thickness(16), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) };
        memoryPanel.SetResourceReference(BackgroundProperty, "PanelBrush");
        memoryPanel.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        var memoryContent = new StackPanel();
        var metrics = new Grid();
        metrics.ColumnDefinitions.Add(new ColumnDefinition());
        metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        metrics.ColumnDefinitions.Add(new ColumnDefinition());
        AddMemoryMetric(metrics, dedicatedLabel, dedicatedValue, dedicatedPercent, dedicatedProgress, "GpuVramBrush", 0);
        AddMemoryMetric(metrics, sharedLabel, sharedValue, sharedPercent, sharedProgress, "GpuSharedBrush", 2);
        memoryContent.Children.Add(metrics);
        historyHeading.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        memoryContent.Children.Add(historyHeading);
        memoryContent.Children.Add(CreateMemoryGraph());
        CreateLegendItem(adapterLegend, "GpuVramBrush", "Dev.GpuVramLegend");
        CreateLegendItem(adapterLegend, "GpuSharedBrush", "Dev.GpuSharedLegend");
        memoryContent.Children.Add(adapterLegend);
        memoryPanel.Child = memoryContent;
        body.Children.Add(memoryPanel);

        var loadPanel = new Border { Padding = new Thickness(14), Margin = new Thickness(10, 0, 0, 0), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) };
        loadPanel.SetResourceReference(BackgroundProperty, "PanelBrush");
        loadPanel.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        var loadContent = new StackPanel();
        adapterHeading.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        loadContent.Children.Add(adapterHeading);
        adapterSelector.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        AutomationProperties.SetName(adapterSelector, StudioStrings.Get("Dev.GpuSelect"));
        adapterSelector.SelectionChanged += AdapterSelectionChanged;
        loadContent.Children.Add(adapterSelector);
        loadLabel.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        loadContent.Children.Add(loadLabel);
        loadValue.SetResourceReference(TextBlock.ForegroundProperty, "GpuLoadBrush");
        loadContent.Children.Add(loadValue);
        loadProgress.SetResourceReference(ProgressBar.ForegroundProperty, "GpuLoadBrush");
        loadProgress.SetResourceReference(ProgressBar.BackgroundProperty, "PanelBrush");
        AutomationProperties.SetName(loadProgress, StudioStrings.Get("Dev.GpuLoad"));
        loadContent.Children.Add(loadProgress);
        loadDetail.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        loadContent.Children.Add(loadDetail);
        loadPanel.Child = loadContent;
        Grid.SetColumn(loadPanel, 1); body.Children.Add(loadPanel);
        SetRow(body, 2); Children.Add(body);

        hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        SetRow(hint, 3); Children.Add(hint);
        StudioStrings.Changed += LanguageChanged;
        UpdateLabels();
    }

    private FrameworkElement CreateMemoryGraph()
    {
        var graph = new Grid { Height = 132 };
        graph.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
        graph.ColumnDefinitions.Add(new ColumnDefinition());
        var axis = new Grid();
        for (var index = 0; index < 5; index++) axis.RowDefinitions.Add(new RowDefinition());
        for (var index = 0; index < 5; index++)
        {
            var label = new TextBlock { FontSize = 10, VerticalAlignment = index == 0 ? VerticalAlignment.Top : index == 4 ? VerticalAlignment.Bottom : VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            memoryAxisLabels.Add(label);
            Grid.SetRow(label, index); axis.Children.Add(label);
        }
        graph.Children.Add(axis);
        AutomationProperties.SetName(history, StudioStrings.Get("Dev.GpuMemoryHistory"));
        Grid.SetColumn(history, 1); graph.Children.Add(history);
        UpdateMemoryAxis();
        return graph;
    }

    private static void AddMemoryMetric(Grid host, TextBlock label, TextBlock value, TextBlock percent, ProgressBar progress, string accentBrushKey, int column)
    {
        var content = new StackPanel();
        label.SetResourceReference(TextBlock.ForegroundProperty, accentBrushKey);
        label.FontWeight = FontWeights.SemiBold;
        label.TextWrapping = TextWrapping.Wrap;
        percent.SetResourceReference(TextBlock.ForegroundProperty, accentBrushKey);
        percent.Text = "—";
        value.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        progress.SetResourceReference(ProgressBar.ForegroundProperty, accentBrushKey);
        progress.SetResourceReference(ProgressBar.BackgroundProperty, "PanelBrush");
        progress.IsEnabled = false;
        content.Children.Add(label);
        content.Children.Add(percent);
        content.Children.Add(value);
        content.Children.Add(progress);

        var stripe = new Border { Width = 4, Margin = new Thickness(0, 0, 10, 0) };
        stripe.SetResourceReference(BackgroundProperty, accentBrushKey);
        var layout = new DockPanel();
        DockPanel.SetDock(stripe, Dock.Left);
        layout.Children.Add(stripe);
        layout.Children.Add(content);
        var card = new Border { Padding = new Thickness(10, 9, 10, 9), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = layout };
        card.SetResourceReference(BackgroundProperty, "SurfaceBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        Grid.SetColumn(card, column); host.Children.Add(card);
    }

    private static void CreateLegendItem(Panel host, string brushKey, string label)
    {
        var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        var swatch = new Border { Width = 16, Height = 3, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        swatch.SetResourceReference(BackgroundProperty, brushKey);
        item.Children.Add(swatch);
        var text = new TextBlock { FontSize = 10 };
        text.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        item.Children.Add(text);
        item.Tag = (text, label);
        host.Children.Add(item);
    }

    public void SetActive(bool active)
    {
        if (disposed) return;
        if (!active)
        {
            sampling?.Cancel(); sampling = null;
            return;
        }
        if (sampling != null) return;
        history.Clear(); UpdateMemoryAxis(); lastSample = null; UpdateSelectedAdapter(null);
        var source = sampling = new CancellationTokenSource();
        UpdateLabels();
        GpuUsageSample? pendingSample = null;
        var updateQueued = 0;
        var worker = GpuUsageMonitor.RunAsync(sample =>
        {
            if (source.IsCancellationRequested || Dispatcher.HasShutdownStarted) return;
            Interlocked.Exchange(ref pendingSample, sample);
            // A busy UI keeps only the latest sample and at most one queued callback.
            if (Interlocked.Exchange(ref updateQueued, 1) != 0) return;
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                Interlocked.Exchange(ref updateQueued, 0);
                var latest = Interlocked.Exchange(ref pendingSample, null);
                if (latest != null && ReferenceEquals(sampling, source) && !source.IsCancellationRequested && !disposed) UpdateSample(latest);
            }));
        }, source.Token);
        // Native PDH calls are synchronous but run on the worker. Never close their handles concurrently.
        _ = worker.ContinueWith(completed =>
        {
            _ = completed.Exception;
            if (Dispatcher.HasShutdownStarted) { source.Dispose(); return; }
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ReferenceEquals(sampling, source))
                {
                    if (completed.IsFaulted && !disposed) UpdateSample(GpuUsageSample.Unavailable(completed.Exception?.GetBaseException().Message));
                    sampling = null;
                }
                source.Dispose();
            }));
        }, TaskScheduler.Default);
    }

    private void UpdateSample(GpuUsageSample sample)
    {
        lastSample = sample;
        UpdateAdapterSelector(sample.Adapters);
        var selected = sample.Adapters.FirstOrDefault(adapter => adapter.Id == selectedAdapterId);
        history.Add(selected);
        UpdateMemoryAxis();
        UpdateSelectedAdapter(selected);
        UpdateLabels(updateSelectedAdapter: false);
    }

    private void UpdateAdapterSelector(IReadOnlyList<GpuAdapterSample> samples)
    {
        var choices = samples.Select(CreateAdapterOption).ToArray();
        var existing = adapterSelector.ItemsSource as IReadOnlyList<AdapterOption>;
        if (existing == null || !existing.SequenceEqual(choices))
        {
            updatingSelector = true;
            adapterSelector.ItemsSource = choices;
            updatingSelector = false;
        }

        if (selectedAdapterId == null || !choices.Any(choice => choice.Id == selectedAdapterId))
            selectedAdapterId = samples.FirstOrDefault()?.Id;
        if (!StringComparer.OrdinalIgnoreCase.Equals(adapterSelector.SelectedValue as string, selectedAdapterId))
        {
            updatingSelector = true;
            adapterSelector.SelectedValue = selectedAdapterId;
            updatingSelector = false;
        }
        adapterSelector.IsEnabled = choices.Length > 1;
        adapterSelector.ToolTip = choices.FirstOrDefault(choice => choice.Id == selectedAdapterId)?.FullName;
    }

    private static AdapterOption CreateAdapterOption(GpuAdapterSample adapter)
    {
        var name = string.IsNullOrWhiteSpace(adapter.Name) ? StudioStrings.Get("Dev.GpuUnknown") : adapter.Name;
        var kind = string.IsNullOrWhiteSpace(adapter.Name)
            ? string.Empty
            : " · " + StudioStrings.Get(adapter.IsIntegrated ? "Dev.GpuIntegrated" : "Dev.GpuDiscrete");
        var capacity = adapter.DedicatedCapacityBytes is > 0
            ? " · " + FormatMemory(adapter.DedicatedCapacityBytes) + " VRAM"
            : string.Empty;
        var displayName = name + kind + capacity;
        var fullName = adapter.Name ?? adapter.Id;
        return new AdapterOption(adapter.Id, displayName, fullName);
    }

    private void AdapterSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updatingSelector || adapterSelector.SelectedItem is not AdapterOption selected || selected.Id == selectedAdapterId) return;
        selectedAdapterId = selected.Id;
        history.Clear();
        var sample = lastSample?.Adapters.FirstOrDefault(adapter => adapter.Id == selectedAdapterId);
        history.Add(sample);
        UpdateMemoryAxis();
        UpdateSelectedAdapter(sample);
        UpdateLabels(updateSelectedAdapter: false);
    }

    private void UpdateSelectedAdapter(GpuAdapterSample? adapter)
    {
        loadLabel.Text = StudioStrings.Get("Dev.GpuLoad");
        AnimateLoad(adapter?.UtilizationPercent);
        loadProgress.ToolTip = adapter?.UtilizationPercent is { } current
            ? StudioStrings.Get("Dev.GpuLoadDetail", current.ToString("F1", CultureInfo.CurrentCulture))
            : StudioStrings.Get("Dev.GpuLoadUnavailable");
        loadDetail.Text = adapter?.UtilizationPercent.HasValue == true
            ? StudioStrings.Get("Dev.GpuLoadDetail", adapter.UtilizationPercent.Value.ToString("F1", CultureInfo.CurrentCulture))
            : StudioStrings.Get("Dev.GpuLoadUnavailable");

        dedicatedValue.Text = MemoryRatio(adapter?.DedicatedBytes, adapter?.DedicatedCapacityBytes);
        dedicatedPercent.Text = MemoryPercent(adapter?.DedicatedBytes, adapter?.DedicatedCapacityBytes);
        UpdateMemoryProgress(dedicatedProgress, adapter?.DedicatedBytes, adapter?.DedicatedCapacityBytes);
        sharedValue.Text = MemoryRatio(adapter?.SharedBytes, adapter?.SharedCapacityBytes);
        sharedPercent.Text = MemoryPercent(adapter?.SharedBytes, adapter?.SharedCapacityBytes);
        UpdateMemoryProgress(sharedProgress, adapter?.SharedBytes, adapter?.SharedCapacityBytes);
    }

    private static string MemoryRatio(double? used, double? capacity)
    {
        return StudioStrings.Get("Dev.GpuMemoryRatio", FormatMemory(used), FormatMemory(capacity));
    }

    private static string MemoryPercent(double? used, double? capacity) => used is { } current && capacity is > 0
        ? StudioStrings.Get("Dev.GpuPercentOnly", Math.Clamp(current / capacity.Value * 100, 0, 100).ToString("F0", CultureInfo.CurrentCulture))
        : "—";

    private static void UpdateMemoryProgress(ProgressBar progress, double? used, double? capacity)
    {
        var target = used is { } current && capacity is > 0
            ? Math.Clamp(current / capacity.Value * 100, 0, 100)
            : 0;
        progress.IsEnabled = used.HasValue && capacity is > 0;
        progress.ToolTip = progress.IsEnabled
            ? StudioStrings.Get("Dev.GpuMemoryPercent", target.ToString("F0", CultureInfo.CurrentCulture))
            : StudioStrings.Get("Dev.GpuMemoryPercentUnavailable");
        var from = progress.Value;
        progress.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
        progress.Value = from;
        progress.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(360))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private static string FormatMemory(double? bytes) => !bytes.HasValue ? "—" : bytes.Value >= 1024 * 1024 * 1024
        ? (bytes.Value / (1024 * 1024 * 1024)).ToString("F2", CultureInfo.CurrentCulture) + " GiB"
        : (bytes.Value / (1024 * 1024)).ToString("F0", CultureInfo.CurrentCulture) + " MiB";

    private double AnimatedLoad { get => (double)GetValue(AnimatedLoadProperty); set => SetValue(AnimatedLoadProperty, value); }

    private static void OnAnimatedLoadChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not GpuUsagePanel panel) return;
        var value = Math.Clamp((double)e.NewValue, 0, 100);
        panel.loadProgress.Value = value;
        panel.loadValue.Text = value.ToString("F1", CultureInfo.CurrentCulture) + " %";
    }

    private void AnimateLoad(double? target)
    {
        loadProgress.IsEnabled = target.HasValue;
        if (target is not { } current)
        {
            BeginAnimation(AnimatedLoadProperty, null);
            hasAnimatedLoad = false;
            AnimatedLoad = 0;
            loadValue.Text = "—";
            loadProgress.Value = 0;
            return;
        }

        var bounded = Math.Clamp(current, 0, 100);
        if (!hasAnimatedLoad)
        {
            BeginAnimation(AnimatedLoadProperty, null);
            AnimatedLoad = bounded;
            hasAnimatedLoad = true;
            return;
        }

        var from = AnimatedLoad;
        BeginAnimation(AnimatedLoadProperty, new DoubleAnimation(from, bounded, TimeSpan.FromMilliseconds(480))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void UpdateMemoryAxis()
    {
        if (memoryAxisLabels.Count != 5) return;
        var upperBound = history.ScaleBytes;
        for (var index = 0; index < memoryAxisLabels.Count; index++)
        {
            var bytes = upperBound * (memoryAxisLabels.Count - 1 - index) / (memoryAxisLabels.Count - 1);
            memoryAxisLabels[index].Text = upperBound > 0 ? FormatAxisMemory(bytes) : "—";
        }
    }

    private static string FormatAxisMemory(double bytes) => bytes >= 1024d * 1024 * 1024
        ? (bytes / (1024d * 1024 * 1024)).ToString("F1", CultureInfo.CurrentCulture) + " GiB"
        : (bytes / (1024d * 1024)).ToString("F0", CultureInfo.CurrentCulture) + " MiB";

    private void LanguageChanged()
    {
        if (lastSample != null) UpdateAdapterSelector(lastSample.Adapters);
        AutomationProperties.SetName(adapterSelector, StudioStrings.Get("Dev.GpuSelect"));
        AutomationProperties.SetName(loadProgress, StudioStrings.Get("Dev.GpuLoad"));
        UpdateLabels();
    }
    private void UpdateLabels(bool updateSelectedAdapter = true)
    {
        var selected = lastSample?.Adapters.FirstOrDefault(adapter => adapter.Id == selectedAdapterId);
        status.Text = selected?.Name ?? (lastSample == null
            ? StudioStrings.Get("Dev.GpuSampling")
            : lastSample.Adapters.Count == 0 ? StudioStrings.Get("Dev.GpuUnavailable") : StudioStrings.Get("Dev.GpuUnknown"));
        updated.Text = lastSample == null ? StudioStrings.Get("Dev.GpuEmpty") : lastSample.Adapters.Count == 0
            ? StudioStrings.Get("Dev.GpuUnsupported")
            : StudioStrings.Get("Dev.GpuLastSample") + "  " + lastSample.Timestamp.ToLocalTime().ToString("T", CultureInfo.CurrentCulture);
        updated.ToolTip = lastSample?.Error;
        hint.Text = StudioStrings.Get("Dev.GpuHint");
        adapterHeading.Text = StudioStrings.Get("Dev.GpuSelect");
        dedicatedLabel.Text = StudioStrings.Get("Dev.GpuDedicated");
        sharedLabel.Text = StudioStrings.Get("Dev.GpuShared");
        AutomationProperties.SetName(dedicatedProgress, dedicatedLabel.Text);
        AutomationProperties.SetName(sharedProgress, sharedLabel.Text);
        historyHeading.Text = StudioStrings.Get("Dev.GpuMemoryHistory");
        foreach (var item in adapterLegend.Children.OfType<StackPanel>())
            if (item.Tag is ValueTuple<TextBlock, string> entry) entry.Item1.Text = StudioStrings.Get(entry.Item2);
        if (updateSelectedAdapter) UpdateSelectedAdapter(selected);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; sampling?.Cancel(); sampling = null;
        StudioStrings.Changed -= LanguageChanged;
    }

    private sealed record AdapterOption(string Id, string DisplayName, string FullName);

    private sealed class GpuMemoryHistoryChart : FrameworkElement
    {
        private const int Capacity = 60;
        private readonly Queue<(double? DedicatedBytes, double? SharedBytes)> values = new();
        private double upperBoundBytes;

        public double ScaleBytes => upperBoundBytes;

        public void Add(GpuAdapterSample? sample)
        {
            values.Enqueue((sample?.DedicatedBytes, sample?.SharedBytes));
            while (values.Count > Capacity) values.Dequeue();
            upperBoundBytes = Math.Max(upperBoundBytes, Math.Max(sample?.DedicatedCapacityBytes ?? 0,
                Math.Max(sample?.DedicatedBytes ?? 0, sample?.SharedBytes ?? 0)));
            InvalidateVisual();
        }

        public void Clear() { values.Clear(); upperBoundBytes = 0; InvalidateVisual(); }

        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            var border = TryFindResource("BorderBrush") as Brush ?? Brushes.Gray;
            var dedicated = TryFindResource("GpuVramBrush") as Brush ?? Brushes.DeepSkyBlue;
            var shared = TryFindResource("GpuSharedBrush") as Brush ?? Brushes.DarkOrange;
            var width = ActualWidth; var height = ActualHeight;
            if (width <= 0 || height <= 0) return;
            var gridPen = new Pen(border, 0.6);
            for (var line = 0; line <= 4; line++) drawing.DrawLine(gridPen, new Point(0, line * height / 4), new Point(width, line * height / 4));
            if (upperBoundBytes <= 0) return;
            DrawSeries(drawing, dedicated, value => value.DedicatedBytes, width, height);
            DrawSeries(drawing, shared, value => value.SharedBytes, width, height);
        }

        private void DrawSeries(DrawingContext drawing, Brush color, Func<(double? DedicatedBytes, double? SharedBytes), double?> select, double width, double height)
        {
            var segments = new List<List<Point>>();
            var segment = new List<Point>();
            var index = Capacity - values.Count;
            foreach (var sample in values)
            {
                var current = select(sample);
                var x = index++ * width / (Capacity - 1);
                if (current == null)
                {
                    if (segment.Count > 0) segments.Add(segment);
                    segment = [];
                    continue;
                }
                var y = height * (1 - Math.Clamp(current.Value / upperBoundBytes, 0, 1));
                segment.Add(new Point(x, y));
            }
            if (segment.Count > 0) segments.Add(segment);

            var fill = color.Clone();
            fill.Opacity = 0.15;
            fill.Freeze();
            var pen = new Pen(color, 2.2);
            foreach (var points in segments)
            {
                if (points.Count == 1)
                {
                    drawing.DrawEllipse(color, null, points[0], 3, 3);
                    continue;
                }

                var area = new StreamGeometry();
                using (var context = area.Open())
                {
                    context.BeginFigure(new Point(points[0].X, height), true, true);
                    context.LineTo(points[0], true, false);
                    foreach (var point in points.Skip(1)) context.LineTo(point, true, false);
                    context.LineTo(new Point(points[^1].X, height), true, false);
                }
                area.Freeze();
                drawing.DrawGeometry(fill, null, area);

                var line = new StreamGeometry();
                using (var context = line.Open())
                {
                    context.BeginFigure(points[0], false, false);
                    foreach (var point in points.Skip(1)) context.LineTo(point, true, false);
                }
                line.Freeze();
                drawing.DrawGeometry(null, pen, line);
                drawing.DrawEllipse(color, null, points[^1], 3, 3);
            }
        }
    }
}
