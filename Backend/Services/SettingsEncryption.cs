using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NFA.Api.Services;

/// <summary>
/// Encrypted settings: a value "enc:v1:…" in web.config (environment variable), appsettings*.json or any other configuration source is decrypted when the
/// API starts. The key is not in any file: Windows encrypts with DPAPI for this server, so a copy of the file is useless on another computer. Whoever can
/// run programs on this server can decrypt, therefore the permissions of the server and of the folder still matter.
///   dotnet NFA.Api.dll encrypt-config web.config     encrypts passwords, connection strings and keys of the file (also appsettings*.json)
///   dotnet NFA.Api.dll encrypt-value                 asks for one value and prints the encrypted text
/// </summary>
public static partial class SettingsEncryption
{
    public const string Mark = "enc:v1:";
    private static readonly byte[] Purpose = "NFA.Api settings v1"u8.ToArray();

    /// <summary>Replaced by the tests, because DPAPI exists on Windows only.</summary>
    internal static Func<byte[], byte[]> Protector { get; set; } = d => Dpapi(d, protect: true);
    internal static Func<byte[], byte[]> Unprotector { get; set; } = d => Dpapi(d, protect: false);

    public static string Encrypt(string value) => Mark + Convert.ToBase64String(Protector(Encoding.UTF8.GetBytes(value)));
    public static string Decrypt(string value) => Encoding.UTF8.GetString(Unprotector(Convert.FromBase64String(value.Trim()[Mark.Length..])));
    public static bool IsEncrypted(string? value) => value is not null && value.TrimStart().StartsWith(Mark, StringComparison.Ordinal);

    /// <summary>Settings whose value must not be readable.</summary>
    public static bool IsSecret(string key) => SecretKey().IsMatch(key.Replace("__", ":"));

    [GeneratedRegex(@"^ConnectionStrings:|(Password|Secret|SigningKey|ApiKey|PrivateKey|CredentialJson|ClientSecret|Token)$|MasterPassword:Prefix$|^OracleReport:UserName$", RegexOptions.IgnoreCase)]
    private static partial Regex SecretKey();

    /// <summary>Settings that were repaired at the start, without their values; written to the log.</summary>
    public static IReadOnlyList<string> Repaired { get; private set; } = [];

    [GeneratedRegex("^\\s*(?:value|connectionString)\\s*=\\s*(?=[\"'])", RegexOptions.IgnoreCase)]
    private static partial Regex PastedAttribute();

    /// <summary>
    /// Copy and paste slips of web.config: the attribute name inside the value (value="Server=…), a connection string in quotation marks, and "" for "empty".
    /// Other values stay as they are, because a password may contain quotation marks.
    /// </summary>
    internal static string Clean(string key, string value)
    {
        if (value.Trim() is "\"\"" or "''") return string.Empty;
        if (!key.Replace("__", ":").StartsWith("ConnectionStrings:", StringComparison.OrdinalIgnoreCase)) return value;
        var text = PastedAttribute().Replace(value, string.Empty).Trim();
        if (text.Length == 0 || text[0] is not ('"' or '\'')) return value;
        var quote = text[0];
        text = text[1..];
        return (text.EndsWith(quote) && text.Count(c => c == quote) % 2 == 1 ? text[..^1] : text).Trim();
    }

    /// <summary>Puts the decrypted values on top of the configuration.</summary>
    public static void AddDecrypted(ConfigurationManager config, string contentRoot)
    {
        var clear = new Dictionary<string, string?>();
        var failed = new List<string>();
        foreach (var (key, value) in config.AsEnumerable().Where(x => IsEncrypted(x.Value)))
            try { clear[key] = Decrypt(value!); }
            catch (Exception ex) when (ex is CryptographicException or FormatException or PlatformNotSupportedException) { failed.Add(key); }
        if (failed.Count > 0)
        {
            var text = $"These encrypted settings cannot be decrypted on this server: {string.Join(", ", failed)}. They were encrypted on another server or are damaged. " +
                "Enter the original values and run 'dotnet NFA.Api.dll encrypt-config web.config' on this server.";
            // Without configuration there is no log yet, and IIS shows only "500.30".
            try
            {
                Directory.CreateDirectory(Path.Combine(contentRoot, "Logs"));
                File.WriteAllText(Path.Combine(contentRoot, "Logs", "startup-error.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Console.Error.WriteLine(ex.Message); }
            throw new InvalidOperationException(text);
        }
        var repaired = new List<string>();
        foreach (var (key, value) in config.AsEnumerable().Select(x => (x.Key, clear.GetValueOrDefault(x.Key) ?? x.Value)).ToList())
            if (value is not null && Clean(key, value) is var good && good != value)
            {
                clear[key] = good;
                repaired.Add($"{key} contained {(good.Length == 0 ? "only quotation marks and is treated as empty" : "the text value=\" or quotation marks, which were ignored")}. Please correct it in web.config.");
            }
        Repaired = repaired;
        if (clear.Count > 0) config.AddInMemoryCollection(clear);
    }

    // ---------------------------------------------------------------- command line

    /// <returns>true when the program was started only for this command.</returns>
    public static bool TryRunCommand(string[] args)
    {
        if (args.Length == 0 || args[0] is not ("encrypt-config" or "encrypt-value")) return false;
        try
        {
            if (args[0] == "encrypt-value")
            {
                Console.Error.Write("Value (not shown): ");
                var value = Console.IsInputRedirected ? Console.ReadLine() ?? string.Empty : ReadHidden();
                Console.Error.WriteLine();
                if (value.Length == 0) throw new InvalidOperationException("No value was entered.");
                Console.WriteLine(Encrypt(value));
                return true;
            }
            var path = Path.GetFullPath(args.Length > 1 ? args[1] : "web.config");
            if (!File.Exists(path)) throw new InvalidOperationException($"The file {path} was not found.");
            var original = File.ReadAllBytes(path);
            var notes = new List<string>();
            var (content, done, already) = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? EncryptJson(original) : EncryptWebConfig(original, notes);
            if (done.Count > 0 || notes.Count > 0) File.WriteAllBytes(path, content);
            Console.WriteLine($"{path}: {done.Count} value(s) encrypted{(done.Count > 0 ? ": " + string.Join(", ", done) : string.Empty)}. {already} were encrypted already.");
            foreach (var n in notes) Console.WriteLine("- " + n);
            Console.WriteLine("The file works only on this server. Keep the original values in your password store; this program does not save them.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or CryptographicException or PlatformNotSupportedException or System.Xml.XmlException or JsonException)
        {
            Console.Error.WriteLine($"Nothing was changed: {ex.Message}");
            Environment.ExitCode = 1;
        }
        return true;
    }

    /// <summary>
    /// Environment variables of the ASP.NET Core module. The API does not read appSettings: a setting that exists only there is moved, a second copy is removed,
    /// otherwise the password would stay readable in the file. Values with a copy and paste slip are repaired first.
    /// </summary>
    /// <param name="notes">What was changed besides the encryption, without values.</param>
    internal static (byte[] Content, List<string> Done, int Already) EncryptWebConfig(byte[] file, List<string>? notes = null)
    {
        XDocument xml;
        using (var input = new MemoryStream(file)) xml = XDocument.Load(input, LoadOptions.PreserveWhitespace);
        var done = new List<string>();
        var already = 0;
        notes ??= [];
        var variables = xml.Descendants("aspNetCore").Elements("environmentVariables").FirstOrDefault() ?? xml.Descendants("environmentVariables").FirstOrDefault();
        foreach (var a in xml.Descendants("appSettings").Elements("add").Where(a => (a.Attribute("key")?.Value ?? string.Empty) is var k && (k.Contains("__") || IsSecret(k))).ToList())
        {
            var key = a.Attribute("key")!.Value.Trim().Replace(":", "__");
            var value = Clean(key, a.Attribute("value")?.Value ?? string.Empty);
            var present = variables?.Elements("environmentVariable").FirstOrDefault(e => key.Equals(e.Attribute("name")?.Value.Trim(), StringComparison.OrdinalIgnoreCase));
            var used = Clean(key, present?.Attribute("value")?.Value ?? string.Empty).Trim();
            if (value.Trim().Length > 0 && used.Length == 0)
            {
                if (variables is null) throw new InvalidOperationException("The file has no section aspNetCore/environmentVariables. Add it first.");
                if (present is null) { variables.Add(new XText("  "), new XElement("environmentVariable", new XAttribute("name", key), new XAttribute("value", value)), new XText("\n        ")); }
                else present.SetAttributeValue("value", value);
                notes.Add($"{key}: moved from appSettings to environmentVariables, because the API does not read appSettings."
                    + (key.Equals("Auth__MasterPassword__Enabled", StringComparison.OrdinalIgnoreCase) && value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) ? " ATTENTION: the break-glass password is now switched on. Set it to false when it is not needed." : string.Empty));
            }
            else notes.Add($"{key}: {(value.Trim().Length == 0 ? "empty entry" : "second copy")} removed from appSettings.");
            if (a.PreviousNode is XText space && string.IsNullOrWhiteSpace(space.Value)) space.Remove();
            a.Remove();
        }
        foreach (var e in xml.Descendants("environmentVariables").Elements("environmentVariable"))
        {
            string name = e.Attribute("name")?.Value.Trim() ?? string.Empty, value = e.Attribute("value")?.Value ?? string.Empty;
            if (IsEncrypted(value))
            {
                var inside = Decrypt(value);
                if (Clean(name, inside) is var right && right == inside) { already++; continue; }
                value = right;
                notes.Add($"{name}: the encrypted value had a copy and paste slip and was repaired.");
            }
            else if (Clean(name, value) is var good && good != value)
            {
                notes.Add($"{name}: {(good.Length == 0 ? "contained only quotation marks and is empty now" : "contained the text value=\" or quotation marks, which were removed")}.");
                e.SetAttributeValue("value", value = good);
            }
            if (!IsSecret(name) || value.Trim().Length == 0 || value.StartsWith("__SET", StringComparison.Ordinal)) continue;
            e.SetAttributeValue("value", Checked(value));
            done.Add(name);
        }
        using var output = new MemoryStream();
        using (var w = System.Xml.XmlWriter.Create(output, new System.Xml.XmlWriterSettings { Encoding = new UTF8Encoding(file.AsSpan().StartsWith(Encoding.UTF8.Preamble)), OmitXmlDeclaration = xml.Declaration is null, NewLineHandling = System.Xml.NewLineHandling.None }))
            xml.Save(w);
        var result = output.ToArray();
        // XML reading turns CRLF into LF; keep the line ends of the file.
        if (file.AsSpan().IndexOf("\r\n"u8) >= 0) result = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(result).Replace("\r\n", "\n").Replace("\n", "\r\n"));
        return (result, done, already);
    }

    /// <summary>Only the values are replaced; comments and layout of appsettings*.json stay.</summary>
    internal static (byte[] Content, List<string> Done, int Already) EncryptJson(byte[] file)
    {
        var bom = file.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
        var json = file.AsSpan(bom);
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var path = new Stack<string>();
        var name = string.Empty;
        var replace = new List<(int Start, int End, string Text)>();
        var done = new List<string>();
        var already = 0;
        while (reader.Read())
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName: name = reader.GetString()!; break;
                case JsonTokenType.StartObject or JsonTokenType.StartArray: path.Push(name); name = string.Empty; break;
                case JsonTokenType.EndObject or JsonTokenType.EndArray: path.Pop(); name = string.Empty; break;
                case JsonTokenType.String:
                    var key = string.Join(':', path.Reverse().Append(name).Where(x => x.Length > 0));
                    var value = reader.GetString()!;
                    if (!IsSecret(key) || value.Trim().Length == 0 || value.StartsWith("__SET", StringComparison.Ordinal)) break;
                    if (IsEncrypted(value)) { already++; break; }
                    replace.Add(((int)reader.TokenStartIndex, (int)reader.BytesConsumed, $"\"{Checked(value)}\""));
                    done.Add(key);
                    break;
            }
        using var output = new MemoryStream();
        output.Write(file.AsSpan(0, bom));
        var at = 0;
        foreach (var (start, end, text) in replace) { output.Write(json[at..start]); output.Write(Encoding.UTF8.GetBytes(text)); at = end; }
        output.Write(json[at..]);
        return (output.ToArray(), done, already);
    }

    private static string Checked(string value)
    {
        var text = Encrypt(value);
        return Decrypt(text) == value ? text : throw new CryptographicException("The encrypted value could not be read back.");
    }

    private static string ReadHidden()
    {
        var s = new StringBuilder();
        while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } k)
            if (k.Key == ConsoleKey.Backspace) { if (s.Length > 0) s.Length--; }
            else if (!char.IsControl(k.KeyChar)) s.Append(k.KeyChar);
        return s.ToString();
    }

    // ---------------------------------------------------------------- Windows DPAPI (no additional library)

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob dataIn, string? description, ref Blob entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob dataOut);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref Blob dataIn, IntPtr description, ref Blob entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob dataOut);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);

    private static byte[] Dpapi(byte[] data, bool protect)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Encrypted settings need Windows (DPAPI).");
        const int noUi = 0x1, localMachine = 0x4;   // for the server, because the administrator encrypts and the application pool decrypts
        GCHandle d = GCHandle.Alloc(data, GCHandleType.Pinned), p = GCHandle.Alloc(Purpose, GCHandleType.Pinned);
        try
        {
            Blob input = new() { Size = data.Length, Data = d.AddrOfPinnedObject() }, entropy = new() { Size = Purpose.Length, Data = p.AddrOfPinnedObject() };
            var ok = protect ? CryptProtectData(ref input, null, ref entropy, IntPtr.Zero, IntPtr.Zero, noUi | localMachine, out var output)
                : CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, noUi, out output);
            if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally { LocalFree(output.Data); }
        }
        finally { d.Free(); p.Free(); }
    }
}
