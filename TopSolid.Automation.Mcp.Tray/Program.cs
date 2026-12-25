using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Automation.Mcp.Contracts;
using TopSolid.Automation.Mcp.Host;
using Microsoft.AspNetCore.Builder;

namespace TopSolid.Automation.Mcp.Tray;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var single = new Mutex(true, @"Local\TopSolid.Automation.Mcp.Tray", out bool owner);
        if (!owner) { MessageBox.Show("Open TopSolid MCP from the notification area."); return; }
        ApplicationConfiguration.Initialize();
        Application.Run(new Manager());
    }
}

sealed class Manager : Form
{
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TopSolid MCP");
    static readonly string FileName = Path.Combine(Folder, "settings.json");
    static readonly string WorkerPath = Path.Combine(AppContext.BaseDirectory, "McpServer", "TopSolid.Automation.Mcp.Server.AddIn.exe");
    readonly TextBox address = new() { Width = 145 };
    readonly NumericUpDown port = new() { Minimum = 1024, Maximum = 65535, Width = 85 };
    readonly ComboBox cert = Choice(430), target = Choice(430), clients = Choice(210), mode = Choice(130);
    readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        BackgroundColor = SystemColors.Window
    };
    readonly ListBox activity = new() { Dock = DockStyle.Fill, HorizontalScrollbar = true };
    readonly Label status = new() { Text = "Stopped", AutoSize = true, Padding = new Padding(4, 9, 0, 0) };
    readonly NotifyIcon icon = new() { Icon = SystemIcons.Application, Text = "TopSolid MCP", Visible = true };
    readonly Button start = ButtonFor("Save and start"), stop = ButtonFor("Stop");
    readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    readonly Dictionary<string, X509Certificate2> certificates = new();
    readonly List<TopSolidInstanceInfo> instances = new();
    Settings settings = new();
    Worker? worker;
    WebApplication? app;
    Dispatcher? dispatcher;
    CancellationTokenSource? lifetime;
    bool changing, exiting, busy;
    int selected = -1;

    static ComboBox Choice(int width) => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = width };
    static Button ButtonFor(string text, EventHandler? action = null)
    {
        var button = new Button { Text = text, AutoSize = true, Padding = new Padding(6, 3, 6, 3) };
        if (action != null) button.Click += action;
        return button;
    }
    static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(5), WrapContents = true };
        row.Controls.AddRange(controls);
        return row;
    }
    static Label Caption(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(0, 6, 4, 0) };
    TabPage Page(string title, params Control[] controls)
    {
        var page = new TabPage(title) { Padding = new Padding(10), UseVisualStyleBackColor = true };
        page.Controls.AddRange(controls);
        tabs.TabPages.Add(page);
        return page;
    }

    public Manager()
    {
        Text = "TopSolid MCP Server Manager";
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(780, 600);
        MinimumSize = new Size(720, 590);
        StartPosition = FormStartPosition.CenterScreen;
        var footer = Row(start, stop, ButtonFor("Hide to tray", (_, _) => Hide()), status);
        footer.Dock = DockStyle.Bottom;
        Controls.Add(tabs);
        Controls.Add(footer);
        Page("Connection",
            Row(Caption("Use a certificate trusted by the client. The URL hostname must match its SAN.")),
            Row(cert, ButtonFor("Refresh", (_, _) => Certificates())),
            Row(Caption("HTTPS certificate from Current User / Personal")),
            Row(target, ButtonFor("Find instances", async (_, _) => await Discover())),
            Row(Caption("TopSolid target in this Windows session")),
            Row(address, Caption("Port"), port, Caption("Endpoint path   /mcp")),
            Row(Caption("Listen on loopback or a specific private IPv4 address")));
        var addName = new TextBox { Width = 180, PlaceholderText = "Unique client name" };
        Page("Client permissions", grid,
            Row(clients, mode, ButtonFor("Revoke", (_, _) => Revoke())),
            Row(addName, ButtonFor("Issue credential", (_, _) => Issue(addName)), Caption("Save and start to apply changes.")));
        Page("Activity", activity);
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Operation", ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "Trusted automation", DataSource = Enum.GetNames<Decision>() });
        foreach (var effect in Enum.GetValues<Effect>()) grid.Rows.Add(effect.ToString(), Decision.Deny.ToString());
        mode.Items.AddRange(Enum.GetNames<AccessMode>());
        mode.SelectedIndexChanged += (_, _) => grid.Enabled = mode.SelectedIndex == (int)AccessMode.Trusted;
        clients.SelectedIndexChanged += (_, _) => SelectClient();
        start.Click += async (_, _) => await Start();
        stop.Click += async (_, _) => await Stop();
        icon.DoubleClick += (_, _) => Reveal();
        icon.ContextMenuStrip = new ContextMenuStrip();
        icon.ContextMenuStrip.Items.Add("Open manager", null, (_, _) => Reveal());
        icon.ContextMenuStrip.Items.Add("Stop and exit", null, async (_, _) =>
        {
            if (busy) return;
            await Stop();
            exiting = true;
            icon.Dispose();
            Close();
        });
        FormClosing += (_, e) => { if (!exiting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };
        Shown += async (_, _) => await Discover();
        try
        {
            if (File.Exists(FileName)) settings = JsonConvert.DeserializeObject<Settings>(File.ReadAllText(FileName)) ?? new();
            address.Text = settings.Address;
            port.Value = settings.Port;
            Certificates();
            RefreshClients();
            Active(false);
        }
        catch (Exception e) { MessageBox.Show("Cannot load settings. " + e.Message); start.Enabled = false; }
    }

    void Reveal() { Show(); WindowState = FormWindowState.Normal; Activate(); }
    void WriteLog(string text)
    {
        if (InvokeRequired) { BeginInvoke(() => WriteLog(text)); return; }
        activity.Items.Insert(0, $"{DateTime.Now:T}   {text}");
        if (activity.Items.Count > 200) activity.Items.RemoveAt(200);
    }
    void Active(bool running)
    {
        start.Enabled = !running && !busy; stop.Enabled = running && !busy;
        tabs.TabPages[0].Enabled = tabs.TabPages[1].Enabled = !running && !busy;
        status.Text = busy ? "Please wait…" : running ? $"Listening on {address.Text}:{port.Value}/mcp" : "Stopped";
    }
    void Certificates()
    {
        certificates.Clear(); cert.Items.Clear();
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);
        foreach (var c in store.Certificates.Cast<X509Certificate2>().Where(x => x.HasPrivateKey && x.NotAfter > DateTime.Now))
        {
            string label = $"{c.GetNameInfo(X509NameType.SimpleName, false)}   {c.NotAfter:d}   {c.Thumbprint[..12]}";
            certificates[label] = c;
            cert.Items.Add(label);
            if (c.Thumbprint == settings.Certificate) cert.SelectedItem = label;
        }
    }
    async Task Discover()
    {
        if (busy || app != null) return;
        busy = true; Active(false);
        try
        {
            instances.Clear(); target.Items.Clear();
            target.Items.Add("Auto • require exactly one running instance");
            target.SelectedIndex = 0;
            await using var scan = new Worker(WorkerPath, new());
            await scan.Initialize();
            var data = await scan.Request("topsolid/connectionInstances", new());
            foreach (var i in data["instances"]!.ToObject<List<TopSolidInstanceInfo>>()!)
            {
                target.Items.Add(i.DisplayName); instances.Add(i);
                if (settings.Target.ProcessId == i.ProcessId && settings.Target.StartTimeUtcTicks == i.StartTimeUtcTicks)
                    target.SelectedIndex = instances.Count;
            }
            if (settings.Target.Selection == "instance" && target.SelectedIndex == 0) target.SelectedIndex = -1;
        }
        catch (Exception e) { WriteLog(e.Message); }
        finally { busy = false; Active(false); }
    }
    void StoreClient()
    {
        grid.EndEdit();
        if (selected < 0) return;
        var client = settings.Clients[selected];
        client.Mode = (AccessMode)mode.SelectedIndex;
        foreach (DataGridViewRow row in grid.Rows)
            client.Rules[Enum.Parse<Effect>((string)row.Cells[0].Value!)] = Enum.Parse<Decision>((string)row.Cells[1].Value!);
    }
    void SelectClient()
    {
        if (changing) return;
        StoreClient(); selected = clients.SelectedIndex;
        var client = selected < 0 ? new Client() : settings.Clients[selected];
        mode.SelectedIndex = (int)client.Mode;
        mode.Enabled = selected >= 0;
        foreach (DataGridViewRow row in grid.Rows)
            row.Cells[1].Value = client.Rules.GetValueOrDefault(Enum.Parse<Effect>((string)row.Cells[0].Value!)).ToString();
    }
    void RefreshClients()
    {
        changing = true; selected = -1;
        clients.Items.Clear();
        foreach (var c in settings.Clients) clients.Items.Add(c.Name);
        clients.SelectedIndex = clients.Items.Count - 1;
        changing = false; SelectClient();
    }
    void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FileName + ".new", JsonConvert.SerializeObject(settings, Formatting.Indented));
        File.Move(FileName + ".new", FileName, true);
    }
    void Issue(TextBox name)
    {
        string value = name.Text.Trim();
        if (value.Length is < 1 or > 48 || settings.Clients.Any(c => c.Name.Equals(value, StringComparison.OrdinalIgnoreCase)))
        { MessageBox.Show("Choose a unique client name of 1–48 characters."); return; }
        StoreClient();
        var client = new Client { Name = value };
        var token = client.Issue();
        settings.Clients.Add(client); RefreshClients(); name.Clear();
        using var dialog = new Form { Text = "Copy this credential now. Only the hash is saved.", Width = 680, Height = 145, StartPosition = FormStartPosition.CenterParent };
        dialog.Controls.Add(new TextBox { Dock = DockStyle.Top, ReadOnly = true, Text = token });
        dialog.ShowDialog(this);
    }
    void Revoke()
    {
        if (selected < 0 || MessageBox.Show(this, "Revoke this client now?", "Client permissions", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        settings.Clients.RemoveAt(selected); RefreshClients();
        try { Save(); } catch (Exception e) { MessageBox.Show(e.Message); }
    }

    async Task Start()
    {
        busy = true; Active(false);
        try
        {
            StoreClient();
            if (settings.Clients.Count == 0) throw new ArgumentException("Issue a client credential on the permissions tab first.");
            if (cert.SelectedItem is not string label) throw new ArgumentException("Select a certificate.");
            if (target.SelectedIndex < 0) throw new ArgumentException("Select a running instance or automatic discovery.");
            var c = certificates[label];
            settings.Address = address.Text.Trim(); settings.Port = (int)port.Value; settings.Certificate = c.Thumbprint;
            settings.Target = new();
            if (target.SelectedIndex > 0)
            {
                var i = instances[target.SelectedIndex - 1];
                settings.Target = new() { Selection = "instance", ProcessId = i.ProcessId, StartTimeUtcTicks = i.StartTimeUtcTicks, ExpectedVersion = i.Version };
            }
            Save();
            worker = new Worker(WorkerPath, settings.Target);
            var catalog = await worker.Initialize();
            lifetime = new CancellationTokenSource();
            dispatcher = new Dispatcher(worker, catalog, Approve, WriteLog, lifetime.Token);
            await dispatcher.Probe(lifetime.Token);
            app = Endpoint.Create(settings, c, dispatcher);
            await app.StartAsync();
            WriteLog("Server started. " + catalog.Count + " registered operations.");
        }
        catch (Exception e) { await Stop(); MessageBox.Show(this, e.Message, "Could not start"); }
        finally { busy = false; Active(app != null); }
    }

    async Task Stop()
    {
        busy = true; Active(app != null);
        lifetime?.Cancel();
        if (app != null) { await app.StopAsync(); await app.DisposeAsync(); app = null; }
        if (dispatcher != null) { await dispatcher.Drain(); dispatcher = null; }
        if (worker != null) { await worker.DisposeAsync(); worker = null; }
        lifetime?.Dispose(); lifetime = null;
        busy = false; Active(false); WriteLog("Server stopped.");
    }

    Task<bool> Approve(string detail, CancellationToken token)
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        BeginInvoke(() =>
        {
            if (token.IsCancellationRequested) { answer.TrySetResult(false); return; }
            using var dialog = new Form { Text = "Review TopSolid changes", Size = new Size(780, 680), StartPosition = FormStartPosition.CenterScreen };
            var deny = ButtonFor("Deny", (_, _) => dialog.Close());
            var allow = ButtonFor("Approve these changes", (_, _) => dialog.DialogResult = DialogResult.OK);
            dialog.CancelButton = deny;
            var buttons = Row(deny, allow); buttons.Dock = DockStyle.Bottom;
            dialog.Controls.Add(new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                WordWrap = false,
                ScrollBars = ScrollBars.Both,
                Dock = DockStyle.Fill,
                Font = new Font(FontFamily.GenericMonospace, 10),
                MaxLength = 0,
                Text = detail
            });
            dialog.Controls.Add(buttons);
            icon.ShowBalloonTip(5000, "TopSolid MCP", "Review a pending change.", ToolTipIcon.Info);
            using var registration = token.Register(() => BeginInvoke(() => { if (!dialog.IsDisposed) dialog.Close(); }));
            answer.TrySetResult(dialog.ShowDialog() == DialogResult.OK && !token.IsCancellationRequested);
        });
        return answer.Task;
    }
}
