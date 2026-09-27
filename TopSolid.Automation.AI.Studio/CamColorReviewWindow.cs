using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Automation;
using System.IO;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.AI.Studio.Appearance;
using TopSolid.Automation.AI.Studio.Localization;
using TopSolid.Automation.AI.Studio.Mcp;
using TopSolid.Automation.AI.Studio.Preview;
using TopSolid.Automation.Mcp.Contracts;

namespace TopSolid.Automation.AI.Studio;

internal sealed class CamColorReviewWindow : Window, IDisposable
{
    private readonly CamColorPlan plan;
    private readonly GraphicPreviewPane preview;
    private readonly List<Row> rows;
    private readonly DataGrid grid;
    private readonly CancellationTokenSource lifetime = new();
    private readonly bool faceReview;
    private CamFaceGeometry? faceGeometry;
    private bool facePreviewReady;
    internal CamColorPlan? Result {get;private set;}
    internal sealed class Row : INotifyPropertyChanged
    {
        private string role="";
        public required JObject Source {get;init;}
        public required CamColorStandard Palette {get;init;}
        private bool include;
        public bool Include {get=>include;set{include=value&&Supported&&RoleKey.Length>0;PropertyChanged?.Invoke(this,new(nameof(Include)));}}
        public string Target => (string?)Source["name"]??"";
        public string Kind => StudioStrings.Get("Color.Kind."+(string?)Source["kind"]);
        public string Scope => (string?)Source["geometry"]?["colorScope"]=="wholeSketch"?StudioStrings.Get("Color.WholeSketch"):Kind;
        public string GeometrySummary => GeometryText(this,false);
        public string GeometryDetails => GeometryText(this,true);
        public string Before => ColorText(Source["color"]);
        public Brush? BeforeBrush => BrushFromRgb(Source["color"]);
        public string RoleKey {get=>role;set{role=value??"";if(role.Length==0)include=false;PropertyChanged?.Invoke(this,new(nameof(RoleKey)));PropertyChanged?.Invoke(this,new(nameof(Include)));PropertyChanged?.Invoke(this,new(nameof(After)));PropertyChanged?.Invoke(this,new(nameof(AfterBrush)));PropertyChanged?.Invoke(this,new(nameof(RoleDisplay)));}}
        private CamColorRole? SelectedRole => Palette.Roles.FirstOrDefault(r=>r.Key==role);
        public string After => SelectedRole?.Hex??"—";
        public Brush? AfterBrush => BrushFromHex(SelectedRole?.Hex);
        public string RoleDisplay => SelectedRole is not { } selected ? StudioStrings.Get("Color.Unassigned"):
            Palette.Id==CamColorStandard.BuiltInId?StudioStrings.Get("Color.Role."+selected.Key):selected.Label;
        public string Group {get;set;}="";
        public string Reason {get;set;}="";
        public bool Supported => (bool?)Source["colorSupported"]==true;
        public event PropertyChangedEventHandler? PropertyChanged;
    }
    internal CamColorReviewWindow(CamColorPlan plan, IGraphicPreviewClient client)
    {
        this.plan=plan; Title=StudioStrings.Get("Color.Review");Width=1160;Height=780;MinWidth=850;MinHeight=560;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;Icon=TopSolidIcons.Get("color");
        TopSolidTheme.ApplyWindow(this);SetResourceReference(BackgroundProperty,"WindowBrush");SetResourceReference(ForegroundProperty,"TextBrush");
        faceReview = plan.Geometry.Any(r => r["target"]?["face"] is JObject);
        rows=plan.Geometry.OfType<JObject>().Select(source=> {
            var assignment=plan.Assignments.FirstOrDefault(a=>a.TargetKey==(string?)source["key"]);
            return new Row {Source=source,Palette=plan.Palette,RoleKey=assignment?.RoleKey??"",Include=assignment!=null,Group=assignment?.Group??"",
                Reason=(bool?)source["colorSupported"]!=true?StudioStrings.Get("Color.Unsupported")+": "+(string?)source["supportReason"]:assignment?.Reason??(string?)source["proposalReason"]??StudioStrings.Get("Color.Unassigned")};
        }).ToList();
        var root=new DockPanel {Margin=new Thickness(14)};Content=root;
        var heading=new TextBlock {Text=plan.DocumentName+" · "+plan.Palette.Name+(plan.Palette.Id==CamColorStandard.BuiltInId?"":" · v"+plan.Palette.Version),FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,8)};
        DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
        var counts=new TextBlock {Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(counts,Dock.Top);root.Children.Add(counts);
        void RefreshCounts() => counts.Text=StudioStrings.Get("Color.Counts",rows.Count(r=>r.Include&&r.Source["kind"]?.ToString()=="face"),rows.Count(r=>r.Include&&r.Source["kind"]?.ToString()!="face"),rows.Count);
        foreach(var row in rows) row.PropertyChanged+=(_,_)=>RefreshCounts();RefreshCounts();
        var status=new TextBlock {TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,6)};
        status.SetResourceReference(ForegroundProperty,"DangerBrush");DockPanel.SetDock(status,Dock.Bottom);
        var footer=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);root.Children.Add(status);
        var cancel=new Button {Content=StudioStrings.Text("Cancel"),IsCancel=true,Padding=new Thickness(12,6,12,6),Margin=new Thickness(4)};footer.Children.Add(cancel);
        var apply=new Button {Content=StudioStrings.Get("Color.Apply"),Padding=new Thickness(12,6,12,6),Margin=new Thickness(4)};footer.Children.Add(apply);
        var layout=new Grid();layout.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star)});layout.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star)});
        root.Children.Add(layout);
        preview=new GraphicPreviewPane(client,new JObject {["documentId"]=plan.DocumentId},localOnly:faceReview);
        if(faceReview)preview.EnableFacePicking();
        layout.Children.Add(preview);
        var bottom=new DockPanel {Margin=new Thickness(0,8,0,0)};Grid.SetRow(bottom,1);layout.Children.Add(bottom);
        var options=new[] {new RoleOption("",StudioStrings.Get("Color.Unassigned"),"",null)}.Concat(plan.Palette.Roles.Select(r=>new RoleOption(
            r.Key,plan.Palette.Id==CamColorStandard.BuiltInId?StudioStrings.Get("Color.Role."+r.Key):r.Label,r.Hex,BrushFromHex(r.Hex)))).ToArray();
        var roleTemplate=RoleOptionTemplate();
        var toolbar=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,6)};DockPanel.SetDock(toolbar,Dock.Top);bottom.Children.Add(toolbar);
        var roles=new ComboBox {ItemsSource=options,ItemTemplate=roleTemplate,SelectedValuePath=nameof(RoleOption.Key),SelectedIndex=0,Width=240};toolbar.Children.Add(roles);
        var group=new TextBox {Width=140,Margin=new Thickness(6,0,6,0),MaxLength=80,ToolTip=StudioStrings.Get("Color.Group")};toolbar.Children.Add(group);
        var assign=new Button {Content=StudioStrings.Get("Color.AssignSelected"),Padding=new Thickness(8,3,8,3)};toolbar.Children.Add(assign);
        grid=new DataGrid {ItemsSource=rows,AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,SelectionMode=DataGridSelectionMode.Extended,SelectionUnit=DataGridSelectionUnit.FullRow};
        CamColorControls.Apply(grid);
        var checkbox=new Style(typeof(CheckBox));checkbox.Setters.Add(new Setter(IsEnabledProperty,new Binding(nameof(Row.Supported))));checkbox.Setters.Add(new Setter(HorizontalAlignmentProperty,HorizontalAlignment.Center));
        grid.Columns.Add(new DataGridCheckBoxColumn {Header=StudioStrings.Get("Color.Include"),Binding=new Binding(nameof(Row.Include)),ElementStyle=checkbox,EditingElementStyle=checkbox});
        grid.Columns.Add(Text("Color.Target",nameof(Row.Target),155));grid.Columns.Add(Text("Color.Scope",nameof(Row.Scope),90));grid.Columns.Add(GeometryColumn());
        grid.Columns.Add(ColorColumn("Color.Before",nameof(Row.Before),nameof(Row.BeforeBrush),85));
        grid.Columns.Add(RoleColumn(plan.Palette));
        grid.Columns.Add(ColorColumn("Color.After",nameof(Row.After),nameof(Row.AfterBrush),85));
        grid.Columns.Add(Text("Color.Group",nameof(Row.Group),100,false));grid.Columns.Add(Text("Color.Reason",nameof(Row.Reason),280));bottom.Children.Add(grid);
        assign.Click+=(_,_)=> {
            grid.CommitEdit(); foreach(var row in grid.SelectedItems.OfType<Row>().Where(r=>r.Supported)) {row.RoleKey=(string?)roles.SelectedValue??"";row.Group=group.Text;row.Include=row.RoleKey.Length>0;}
            grid.Items.Refresh();
        };
        grid.SelectionChanged+=(_,_)=> { if(faceReview)ShowFaceScene();else ShowBounds(); };
        preview.FacePicked+=key=> {
            if(!faceReview||!facePreviewReady)return;
            if(key==null){grid.UnselectAll();ShowFaceScene();return;}
            var row=rows.FirstOrDefault(candidate=>(string?)candidate.Source["key"]==key);
            if(row==null)return;
            if(ReferenceEquals(grid.SelectedItem,row)){ShowFaceScene();return;}
            grid.SelectedItems.Clear();grid.SelectedItem=row;grid.ScrollIntoView(row);
        };
        void RefreshApply() => apply.IsEnabled=(!faceReview||facePreviewReady)&&rows.Any(r=>r.Include&&r.Supported&&r.RoleKey.Length>0);
        foreach (var row in rows) row.PropertyChanged += (_, _) => {RefreshApply();if(facePreviewReady)ShowFaceScene();};
        RefreshApply();
        Loaded+=async (_,_)=> {
            if (!faceReview) { await preview.ReloadAsync(); ShowBounds(); return; }
            status.Text=StudioStrings.Get("Color.PreviewLoading");
            status.SetResourceReference(ForegroundProperty,"MutedTextBrush");
            preview.ShowStatus(StudioStrings.Get("Color.PreviewLoading"));
            try
            {
                faceGeometry=await CamFaceGeometry.Load(client,plan,lifetime.Token);
                var faceRows=rows.Where(r=>(string?)r.Source["kind"]=="face").ToArray();
                if(faceRows.Length==0||faceRows.Any(r=>!faceGeometry.HasTarget(r.Source)))
                    throw new InvalidDataException("The native display mapping did not cover every inspected face.");
                if(lifetime.IsCancellationRequested)return;
                facePreviewReady=true;
                status.Text=StudioStrings.Get("Color.ClickFace");
                ShowFaceScene(true);
            }
            catch(OperationCanceledException) { }
            catch(Exception error) when(error is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or TimeoutException or ArgumentException or Newtonsoft.Json.JsonException or OverflowException or FormatException)
            {
                if(lifetime.IsCancellationRequested)return;
                App.DiagnosticLog.WriteException("cam.facePreview",error,"Exact native face preview could not be loaded.");
                status.Text=StudioStrings.Get("Color.FacePreviewUnavailable");
                status.SetResourceReference(ForegroundProperty,"DangerBrush");
                preview.ShowStatus(status.Text);
            }
            RefreshApply();
        };
        apply.Click+=(_,_)=> {
            try {
                if(!grid.CommitEdit(DataGridEditingUnit.Cell,true)||!grid.CommitEdit(DataGridEditingUnit.Row,true))return;
                plan.Assignments=rows.Where(r=>r.Include&&r.Supported&&r.RoleKey.Length>0).Select(r=>new CamColorAssignment {TargetKey=(string)r.Source["key"]!,RoleKey=r.RoleKey,Group=r.Group,Reason=r.Reason}).ToList();
                plan.ToArguments(); Result=plan;DialogResult=true;
            }catch(ArgumentException ex){status.SetResourceReference(ForegroundProperty,"DangerBrush");status.Text=ex.Message;}
        };
    }
    private void ShowBounds() => preview.ShowColorBounds(grid.SelectedItems.OfType<Row>().Select(r=>r.Source["geometry"]?["bounds"]).OfType<JArray>());
    private void ShowFaceScene(bool fit=false)
    {
        if(!facePreviewReady||faceGeometry==null)return;
        var previewPlan=new CamColorPlan {DocumentId=plan.DocumentId,Palette=plan.Palette,Assignments=rows.Where(r=>r.Include&&r.Supported&&r.RoleKey.Length>0)
            .Select(r=>new CamColorAssignment {TargetKey=(string)r.Source["key"]!,RoleKey=r.RoleKey,Group=r.Group,Reason=r.Reason}).ToList()};
        var selected=grid.SelectedItems.OfType<Row>().ToArray();
        var selectedKey=selected.Length==1&&(string?)selected[0].Source["kind"]=="face"?(string?)selected[0].Source["key"]:null;
        preview.ShowColorFaces(faceGeometry,previewPlan,selectedKey,fit);
    }
    private static DataGridTextColumn Text(string key,string property,int width,bool readOnly=true)=>new(){Header=StudioStrings.Get(key),Binding=new Binding(property),Width=width,IsReadOnly=readOnly};
    private sealed record RoleOption(string Key,string Display,string Hex,Brush? ColorBrush);
    private static DataGridTextColumn GeometryColumn()
    {
        var style=new Style(typeof(TextBlock));style.Setters.Add(new Setter(TextBlock.ToolTipProperty,new Binding(nameof(Row.GeometryDetails))));
        return new DataGridTextColumn {Header=StudioStrings.Get("Color.Geometry"),Binding=new Binding(nameof(Row.GeometrySummary)),ElementStyle=style,Width=175,IsReadOnly=true};
    }
    internal static DataGridTextColumn GeometryDetailsColumn() => GeometryColumn();
    private static string GeometryText(Row row,bool details)
    {
        var geometry=row.Source["geometry"] as JObject;
        if(geometry==null)return "—";
        static string Number(JToken? token,double scale=1)=>token?.Type is JTokenType.Float or JTokenType.Integer && double.IsFinite((double)token)
            ?((double)token*scale).ToString("0.###",CultureInfo.CurrentCulture):"";
        var kind=(string?)row.Source["kind"];
        if(kind=="face")
        {
            var rawSurface=(string?)geometry["surfaceType"]??"";
            var surfaceKey=rawSurface switch {"Plane"=>"Color.Surface.Plane","Cylinder"=>"Color.Surface.Cylinder","Sphere"=>"Color.Surface.Sphere","Cone"=>"Color.Surface.Cone","Torus"=>"Color.Surface.Torus","BSpline" or "BSplineSurface"=>"Color.Surface.BSpline",_=>""};
            var surface=surfaceKey.Length>0?StudioStrings.Get(surfaceKey):rawSurface.Length>0?rawSurface:StudioStrings.Get("Color.UnknownGeometry");
            var area=Number(geometry["area"],1_000_000);
            var radius=Number(geometry["radius"],1000);
            var length=Number(geometry["length"],1000);
            var edges=(int?)geometry["edgesCount"]??(geometry["edges"] as JArray)?.Count;
            if(!details)
            {
                if(radius.Length>0&&length.Length>0)return $"{surface} · R {radius} mm · L {length} mm";
                if(radius.Length>0)return $"{surface} · R {radius} mm";
                return area.Length>0?$"{surface} · {area} mm²":surface;
            }
            var parts=new List<string>{$"{StudioStrings.Get("Color.SurfaceLabel")}: {surface}"};
            if(area.Length>0)parts.Add($"{StudioStrings.Get("Color.AreaLabel")}: {area} mm²");
            if(radius.Length>0)parts.Add($"{StudioStrings.Get("Color.RadiusLabel")}: {radius} mm");
            if(length.Length>0)parts.Add($"{StudioStrings.Get("Color.LengthLabel")}: {length} mm");
            if(edges.HasValue)parts.Add($"{StudioStrings.Get("Color.EdgesLabel")}: {edges.Value}");
            if(geometry["adjacentFaces"] is JArray adjacent)parts.Add($"{StudioStrings.Get("Color.AdjacentLabel")}: {adjacent.Count}");
            if((bool?)geometry["reversed"] is bool reversed)parts.Add($"{StudioStrings.Get("Color.ReversedLabel")}: {StudioStrings.Text(reversed?"Yes":"No")}");
            return string.Join(Environment.NewLine,parts);
        }
        if(kind=="shape")
        {
            var count=(int?)geometry["faceCount"];
            return count.HasValue?StudioStrings.Get("Color.SolidFaces",count.Value):StudioStrings.Get("Color.UnknownGeometry");
        }
        if(geometry["colorScope"]?.ToString()=="wholeSketch")return StudioStrings.Get("Color.WholeSketch");
        return (string?)geometry["surfaceType"]??StudioStrings.Get("Color.UnknownGeometry");
    }
    private static Brush? BrushFromHex(string? hex)
    {
        if(!NativeColorPicker.TryParse(hex,out var color))return null;
        var brush=new SolidColorBrush(color);brush.Freeze();return brush;
    }
    private static Brush? BrushFromRgb(JToken? value)
    {
        if(value?["r"]?.Type!=JTokenType.Integer||value["g"]?.Type!=JTokenType.Integer||value["b"]?.Type!=JTokenType.Integer)return null;
        var r=(int)value["r"]!;var g=(int)value["g"]!;var b=(int)value["b"]!;
        if(r is <0 or >255||g is <0 or >255||b is <0 or >255)return null;
        var brush=new SolidColorBrush(Color.FromRgb((byte)r,(byte)g,(byte)b));brush.Freeze();return brush;
    }
    internal static DataGridTemplateColumn ColorColumn(string key,string textPath,string brushPath,int width)
    {
        var root=new FrameworkElementFactory(typeof(StackPanel));root.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);
        root.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        var swatch=new FrameworkElementFactory(typeof(Border));swatch.SetValue(FrameworkElement.WidthProperty,25d);swatch.SetValue(FrameworkElement.HeightProperty,16d);
        swatch.SetValue(Border.BorderBrushProperty,Brushes.Gray);swatch.SetValue(Border.BorderThicknessProperty,new Thickness(1));
        swatch.SetBinding(Border.BackgroundProperty,new Binding(brushPath));swatch.SetBinding(FrameworkElement.ToolTipProperty,new Binding(textPath));
        swatch.SetBinding(AutomationProperties.NameProperty,new Binding(textPath));root.AppendChild(swatch);
        var value=new FrameworkElementFactory(typeof(TextBlock));value.SetBinding(TextBlock.TextProperty,new Binding(textPath));
        value.SetValue(FrameworkElement.MarginProperty,new Thickness(5,0,0,0));value.SetValue(TextBlock.FontSizeProperty,10d);
        value.SetValue(TextBlock.OpacityProperty,.78);root.AppendChild(value);
        var template=new DataTemplate {VisualTree=root};
        return new DataGridTemplateColumn {Header=StudioStrings.Get(key),CellTemplate=template,Width=width,IsReadOnly=true};
    }
    private static DataTemplate RoleOptionTemplate()
    {
        var root=new FrameworkElementFactory(typeof(StackPanel));root.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);
        root.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        var swatch=new FrameworkElementFactory(typeof(Border));swatch.SetValue(FrameworkElement.WidthProperty,18d);swatch.SetValue(FrameworkElement.HeightProperty,14d);
        swatch.SetValue(FrameworkElement.MarginProperty,new Thickness(0,0,6,0));swatch.SetValue(Border.BorderBrushProperty,Brushes.Gray);
        swatch.SetValue(Border.BorderThicknessProperty,new Thickness(1));swatch.SetBinding(Border.BackgroundProperty,new Binding(nameof(RoleOption.ColorBrush)));
        swatch.SetBinding(FrameworkElement.ToolTipProperty,new Binding(nameof(RoleOption.Hex)));root.AppendChild(swatch);
        var name=new FrameworkElementFactory(typeof(TextBlock));name.SetBinding(TextBlock.TextProperty,new Binding(nameof(RoleOption.Display)));root.AppendChild(name);
        var hex=new FrameworkElementFactory(typeof(TextBlock));hex.SetBinding(TextBlock.TextProperty,new Binding(nameof(RoleOption.Hex)));
        hex.SetValue(FrameworkElement.MarginProperty,new Thickness(6,0,0,0));hex.SetValue(TextBlock.FontSizeProperty,10d);hex.SetValue(TextBlock.OpacityProperty,.72);root.AppendChild(hex);
        return new DataTemplate {VisualTree=root};
    }
    private static DataTemplate RoleCellTemplate()
    {
        var root=new FrameworkElementFactory(typeof(StackPanel));root.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);
        root.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        var swatch=new FrameworkElementFactory(typeof(Border));swatch.SetValue(FrameworkElement.WidthProperty,18d);swatch.SetValue(FrameworkElement.HeightProperty,14d);
        swatch.SetValue(FrameworkElement.MarginProperty,new Thickness(0,0,6,0));swatch.SetValue(Border.BorderBrushProperty,Brushes.Gray);
        swatch.SetValue(Border.BorderThicknessProperty,new Thickness(1));swatch.SetBinding(Border.BackgroundProperty,new Binding(nameof(Row.AfterBrush)));
        swatch.SetBinding(FrameworkElement.ToolTipProperty,new Binding(nameof(Row.After)));swatch.SetBinding(AutomationProperties.NameProperty,new Binding(nameof(Row.After)));root.AppendChild(swatch);
        var name=new FrameworkElementFactory(typeof(TextBlock));name.SetBinding(TextBlock.TextProperty,new Binding(nameof(Row.RoleDisplay)));root.AppendChild(name);
        var hex=new FrameworkElementFactory(typeof(TextBlock));hex.SetBinding(TextBlock.TextProperty,new Binding(nameof(Row.After)));
        hex.SetValue(FrameworkElement.MarginProperty,new Thickness(6,0,0,0));hex.SetValue(TextBlock.FontSizeProperty,10d);hex.SetValue(TextBlock.OpacityProperty,.72);root.AppendChild(hex);
        return new DataTemplate {VisualTree=root};
    }
    private static DataTemplate RoleEditTemplate(IReadOnlyList<RoleOption> options,DataTemplate itemTemplate)
    {
        var combo=new FrameworkElementFactory(typeof(ComboBox));combo.SetValue(ItemsControl.ItemsSourceProperty,options);
        combo.SetValue(ItemsControl.ItemTemplateProperty,itemTemplate);combo.SetValue(ComboBox.SelectedValuePathProperty,nameof(RoleOption.Key));
        combo.SetBinding(ComboBox.SelectedValueProperty,new Binding(nameof(Row.RoleKey)){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged});
        return new DataTemplate {VisualTree=combo};
    }
    internal static DataGridTemplateColumn RoleColumn(CamColorStandard palette)
    {
        var options=new[] {new RoleOption("",StudioStrings.Get("Color.Unassigned"),"",null)}.Concat(palette.Roles.Select(r=>new RoleOption(
            r.Key,palette.Id==CamColorStandard.BuiltInId?StudioStrings.Get("Color.Role."+r.Key):r.Label,r.Hex,BrushFromHex(r.Hex)))).ToArray();
        var template=RoleOptionTemplate();
        return new DataGridTemplateColumn {Header=StudioStrings.Get("Color.Role"),CellTemplate=RoleCellTemplate(),CellEditingTemplate=RoleEditTemplate(options,template),Width=210};
    }
    private static string ColorText(JToken? value)=>value?["r"]!=null?$"#{(int)value["r"]!:X2}{(int)value["g"]!:X2}{(int)value["b"]!:X2}":"—";
    public void Dispose() { lifetime.Cancel();lifetime.Dispose();preview.Dispose(); }
}
