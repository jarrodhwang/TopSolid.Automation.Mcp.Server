using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace TopSolid.Automation.AI.Studio.Appearance;

/// <summary>Read-only appearance selection and following. Never loads or calls vendor assemblies.</summary>
public sealed class TopSolidThemeFollower : IDisposable
{
    private readonly DispatcherTimer timer;
    private bool disposed;
    private bool reading;
    private string? lastError;
    private string mode;
    private int selectionVersion;
    public string Mode => mode;
    public TopSolidThemeSnapshot Current => TopSolidTheme.Current;
    public event EventHandler? Changed;

    public TopSolidThemeFollower(Window owner, string mode = "topsolid")
    {
        this.mode = NormalizeMode(mode);
        // Resolve before first paint; subsequent reads run outside the UI thread.
        try { TopSolidTheme.Apply(ReadMode(this.mode)); }
        catch (Exception ex) when (IsReadFailure(ex)) { TopSolidTheme.Apply(Current); ReportFailure(ex); }
        TopSolidTheme.ApplyWindow(owner);
        timer = new DispatcherTimer(DispatcherPriority.Background, owner.Dispatcher) { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += Tick;
        timer.Start();
    }

    public void Refresh() => Tick(this, EventArgs.Empty);

    public void SetMode(string mode)
    {
        timer.Dispatcher.VerifyAccess();
        if (disposed) return;
        this.mode = NormalizeMode(mode);
        selectionVersion++;
        try { ApplyIfChanged(ReadMode(this.mode)); }
        catch (Exception ex) when (IsReadFailure(ex)) { ReportFailure(ex); }
    }

    private async void Tick(object? sender, EventArgs e)
    {
        if (disposed || reading || mode is "light" or "dark") return;
        reading = true;
        var requestedMode = mode;
        var requestedVersion = selectionVersion;
        try
        {
            var next = await Task.Run(() => ReadMode(requestedMode));
            // A pending TopSolid/system read cannot overwrite a newer explicit selection.
            if (disposed || requestedVersion != selectionVersion) return;
            ApplyIfChanged(next);
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            if (!disposed && requestedVersion == selectionVersion) ReportFailure(ex);
        }
        finally { reading = false; }
    }

    private void ApplyIfChanged(TopSolidThemeSnapshot next)
    {
        lastError = null;
        if (next.Signature == Current.Signature) return;
        TopSolidTheme.Apply(next);
        Changed?.Invoke(this, EventArgs.Empty);
        App.DiagnosticLog.Write("info", "appearance.themeChanged", next.Name + " · " + next.Source);
    }

    public static string NormalizeMode(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        "light" => "light", "dark" => "dark", "system" => "system", _ => "topsolid"
    };

    /// <summary>Resolve without touching either source unless that source is selected.</summary>
    public static TopSolidThemeSnapshot ResolveMode(string? mode, Func<TopSolidThemeSnapshot> readTopSolid, Func<bool> systemUsesLightTheme)
    {
        return NormalizeMode(mode) switch
        {
            "light" => new(false, "Light", "Studio appearance"),
            "dark" => new(true, "Dark", "Studio appearance"),
            "system" => new(!systemUsesLightTheme(), "System", "Windows app appearance"),
            _ => readTopSolid()
        };
    }

    private static TopSolidThemeSnapshot ReadMode(string mode) => ResolveMode(mode, ReadCurrent, ReadSystemUsesLightTheme);

    private static bool ReadSystemUsesLightTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
        // An absent Windows app preference uses the standard light appearance.
        return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
    }

    private static bool IsReadFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or XmlException or ArgumentException or System.Security.SecurityException;
    private void ReportFailure(Exception ex)
    {
        // TopSolid may be replacing its config. Retain the last valid palette and retry next tick.
        var reason = ex.GetType().Name + ": " + ex.Message;
        if (reason == lastError) return;
        lastError = reason;
        App.DiagnosticLog.Write("warning", "appearance.themeRead", reason);
    }

    public static TopSolidThemeSnapshot ReadCurrent()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TOPSOLID", "TopSolid");
        return ReadCurrent(root);
    }

    public static TopSolidThemeSnapshot ReadCurrent(string root)
    {
        if (!Directory.Exists(root)) return new(false, "TopSolid Classic", "TopSolid settings unavailable; Classic fallback");
        var directories = Directory.EnumerateDirectories(root)
            .Select(path => new { Path = path, Version = Version.TryParse(Path.GetFileName(path), out var v) ? v : null })
            .Where(item => item.Version != null).OrderByDescending(item => item.Version);
        foreach (var directory in directories)
        {
            var config = Path.Combine(directory.Path, "TopSolid", "Kernel", "SX", "Config.ConfigData.xml");
            if (!File.Exists(config)) continue;
            var document = ReadXml(config);
            var selected = ReadThemeName(document);
            if (selected is "TopSolid Classic" or "TopSolid Dark")
                return new(selected == "TopSolid Dark", selected, config);
            // A selected user theme is a file name, never an arbitrary path from configuration.
            if (selected.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || selected is "." or "..")
                return new(false, "TopSolid Classic", "Invalid TopSolid theme name; Classic fallback");
            var customPath = Path.Combine(directory.Path, "Themes", selected + ".xml");
            if (!File.Exists(customPath)) return new(false, "TopSolid Classic", "Selected TopSolid theme unavailable; Classic fallback");
            return ReadUserTheme(ReadXml(customPath), selected, customPath);
        }
        return new(false, "TopSolid Classic", "TopSolid settings unavailable; Classic fallback");
    }

    public static string ReadThemeName(XDocument config)
    {
        // ColorTheme under StartPage is unrelated. Only CurrentTheme selects application appearance.
        return config.Descendants("Folder").Where(folder => (string?)folder.Attribute("name") == "Application")
            .SelectMany(folder => folder.Elements("Value"))
            .FirstOrDefault(value => (string?)value.Attribute("name") == "CurrentTheme")?.Value.Trim() is { Length: > 0 } selected
            ? selected : "TopSolid Classic";
    }

    public static TopSolidThemeSnapshot ReadUserTheme(XDocument document, string name, string source)
    {
        if (document.Root?.Name.LocalName != "Theme") throw new XmlException("Invalid TopSolid theme document.");
        var colors = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in document.Root.Element("Colors")?.Elements("Color") ?? [])
        {
            var key = (string?)item.Attribute("name");
            var parts = item.Value.Split(',');
            if (key == null || parts.Length != 3 || !byte.TryParse(parts[0], out var r) ||
                !byte.TryParse(parts[1], out var g) || !byte.TryParse(parts[2], out var b)) continue;
            colors[key] = $"#{r:X2}{g:X2}{b:X2}";
        }
        // Low brightness in TopSolid inverts CAD entities; UI brightness comes from the dialog background.
        var dark = colors.TryGetValue("global_dialog_back", out var background)
            && Convert.ToInt32(background.Substring(1, 2), 16) * .2126
             + Convert.ToInt32(background.Substring(3, 2), 16) * .7152
             + Convert.ToInt32(background.Substring(5, 2), 16) * .0722 < 128;
        return new(dark, name, source, colors);
    }

    private static XDocument ReadXml(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > 8 * 1024 * 1024) throw new IOException("TopSolid appearance settings exceed the read limit.");
        // Some TopSolid versions write UTF-8 bytes (including a UTF-8 BOM) while
        // leaving an old encoding="utf-16" declaration in the XML header. A
        // stream-backed XmlReader treats that declaration as authoritative and
        // fails before the document can be inspected. Decode from the byte
        // signature first, then let the XML reader process the decoded text.
        using var textReader = new StreamReader(
            stream,
            DetectEncoding(stream),
            detectEncodingFromByteOrderMarks: true,
            bufferSize: 4096,
            leaveOpen: false);
        using var reader = XmlReader.Create(textReader, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8 * 1024 * 1024
        });
        return XDocument.Load(reader);
    }

    private static Encoding DetectEncoding(Stream stream)
    {
        Span<byte> prefix = stackalloc byte[4];
        var read = 0;
        while (read < prefix.Length)
        {
            var count = stream.Read(prefix[read..]);
            if (count == 0) break;
            read += count;
        }
        stream.Position = 0;

        if (read >= 4 && prefix[0] == 0x00 && prefix[1] == 0x00 && prefix[2] == 0xFE && prefix[3] == 0xFF)
            return new UTF32Encoding(bigEndian: true, byteOrderMark: true);
        if (read >= 4 && prefix[0] == 0xFF && prefix[1] == 0xFE && prefix[2] == 0x00 && prefix[3] == 0x00)
            return new UTF32Encoding(bigEndian: false, byteOrderMark: true);
        if (read >= 3 && prefix[0] == 0xEF && prefix[1] == 0xBB && prefix[2] == 0xBF)
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);
        if (read >= 2 && prefix[0] == 0xFE && prefix[1] == 0xFF)
            return new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true);
        if (read >= 2 && prefix[0] == 0xFF && prefix[1] == 0xFE)
            return new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true);

        // Handle BOM-less UTF-16/32 files as well. XML starts with '<', so the
        // zero-byte placement identifies the endian/width without trusting the
        // potentially stale encoding attribute.
        if (read >= 4 && prefix[0] == 0x3C && prefix[1] == 0x00 && prefix[2] == 0x00 && prefix[3] == 0x00)
            return new UTF32Encoding(bigEndian: false, byteOrderMark: false);
        if (read >= 4 && prefix[0] == 0x00 && prefix[1] == 0x00 && prefix[2] == 0x00 && prefix[3] == 0x3C)
            return new UTF32Encoding(bigEndian: true, byteOrderMark: false);
        if (read >= 4 && prefix[0] == 0x3C && prefix[1] == 0x00 && prefix[2] == 0x3F && prefix[3] == 0x00)
            return new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true);
        if (read >= 4 && prefix[0] == 0x00 && prefix[1] == 0x3C && prefix[2] == 0x00 && prefix[3] == 0x3F)
            return new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true);

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        timer.Tick -= Tick;
        Changed = null;
    }
}
