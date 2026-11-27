// Samsung TV finden und fernsteuern (Tizen-Modelle ab ca. 2016).
//
// Aufruf:
//   dotnet run                         -> TV im Netz suchen, dann interaktives Menü
//   dotnet run -- --ip 192.168.178.50  -> direkt mit dieser IP verbinden
//   dotnet run -- --ip 192.168.178.50 KEY_VOLUP KEY_VOLUP   -> Tasten senden und beenden

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

const string AppName = "PC-Fernbedienung";
string tokenFile = Path.Combine(AppContext.BaseDirectory, "tokens.json");

string? ip = null;
var directKeys = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--ip" && i + 1 < args.Length) ip = args[++i];
    else directKeys.Add(args[i]);
}

TvInfo? tv;
if (ip != null)
{
    tv = await Discovery.GetInfo(ip);
    if (tv == null) { Console.WriteLine($"Unter {ip} antwortet kein Samsung-TV (Port 8001)."); return 1; }
}
else
{
    Console.WriteLine("Suche Samsung-TVs im Netz ...");
    var found = await Discovery.FindAll();
    if (found.Count == 0)
    {
        Console.WriteLine("Kein Samsung-TV gefunden. Prüfe: TV eingeschaltet, im selben Netz,");
        Console.WriteLine("und unter Einstellungen > Allgemein > Externe Geräteverwaltung die Geräteverbindung erlaubt.");
        Console.WriteLine("Du kannst die IP auch direkt angeben: dotnet run -- --ip <IP-Adresse>");
        return 1;
    }
    for (int i = 0; i < found.Count; i++)
        Console.WriteLine($"  [{i + 1}] {found[i]}");
    tv = found[0];
    if (found.Count > 1)
    {
        Console.Write("Welchen TV? Nummer: ");
        if (int.TryParse(Console.ReadLine(), out int n) && n >= 1 && n <= found.Count) tv = found[n - 1];
    }
}

Console.WriteLine($"Verbinde mit {tv} ...");
Console.WriteLine("Falls auf dem TV eine Abfrage erscheint: mit der Fernbedienung \"Zulassen\" wählen.");

var tokens = TokenStore.Load(tokenFile);
await using var remote = new TvRemote(tv.Ip, AppName, tokens.GetValueOrDefault(tv.Ip));
try
{
    await remote.ConnectAsync();
}
catch (Exception ex)
{
    Console.WriteLine($"Verbindung fehlgeschlagen: {ex.Message}");
    return 1;
}
if (remote.Token != null && remote.Token != tokens.GetValueOrDefault(tv.Ip))
{
    tokens[tv.Ip] = remote.Token;
    TokenStore.Save(tokenFile, tokens);
}
Console.WriteLine("Verbunden.");

if (directKeys.Count > 0)
{
    foreach (var k in directKeys) { await remote.SendKeyAsync(k); await Task.Delay(400); }
    return 0;
}

PrintHelp();
while (true)
{
    Console.Write("> ");
    var line = Console.ReadLine();
    if (line == null) break;
    line = line.Trim();
    if (line.Length == 0) continue;
    var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
    var cmd = parts[0].ToLowerInvariant();
    var arg = parts.Length > 1 ? parts[1] : "";
    try
    {
        switch (cmd)
        {
            case "q": case "quit": case "exit": return 0;
            case "hilfe": case "help": case "?": PrintHelp(); break;
            case "info": Console.WriteLine(tv.RawJson); break;
            case "apps":
                foreach (var app in await remote.GetInstalledAppsAsync())
                    Console.WriteLine($"  {app.Id,-28} {app.Name}");
                break;
            case "app":
                if (arg == "") { Console.WriteLine("Beispiel: app 3201907018807 (Netflix)"); break; }
                await remote.LaunchAppAsync(arg);
                break;
            case "text": await remote.SendTextAsync(arg); break;
            default:
                if (Shortcuts.TryGetValue(cmd, out var key)) await remote.SendKeyAsync(key);
                else if (cmd.StartsWith("key_")) await remote.SendKeyAsync(cmd.ToUpperInvariant());
                else if (cmd.All(char.IsDigit)) foreach (var c in cmd) { await remote.SendKeyAsync("KEY_" + c); await Task.Delay(300); }
                else Console.WriteLine("Unbekannt. \"hilfe\" zeigt alle Befehle.");
                break;
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Fehler: {ex.Message}");
        if (!remote.IsOpen) { Console.WriteLine("Verbindung verloren."); return 1; }
    }
}
return 0;

static void PrintHelp()
{
    Console.WriteLine(string.Join(Environment.NewLine, new[]
    {
        "",
        "Befehle:",
        "  laut / leise / stumm        Lautstärke",
        "  hoch / runter / links / rechts / ok / zurück / home / menü",
        "  kanal+ / kanal- / 1 / 23 / 101   Sender wechseln",
        "  quelle / hdmi                Eingang wechseln",
        "  aus                          TV ausschalten",
        "  apps                         installierte Apps auflisten",
        "  app <AppId>                  App starten (IDs siehe \"apps\")",
        "  text <Text>                  Text in ein offenes Eingabefeld tippen",
        "  KEY_...                      beliebige Samsung-Taste, z. B. KEY_PLAY",
        "  info                         Geräteinformationen",
        "  q                            beenden",
        "",
    }));
}

public partial class Program
{
    static readonly Dictionary<string, string> Shortcuts = new()
    {
        ["laut"] = "KEY_VOLUP", ["leise"] = "KEY_VOLDOWN", ["stumm"] = "KEY_MUTE",
        ["hoch"] = "KEY_UP", ["runter"] = "KEY_DOWN", ["links"] = "KEY_LEFT", ["rechts"] = "KEY_RIGHT",
        ["ok"] = "KEY_ENTER", ["zurück"] = "KEY_RETURN", ["zurueck"] = "KEY_RETURN",
        ["home"] = "KEY_HOME", ["menü"] = "KEY_MENU", ["menu"] = "KEY_MENU",
        ["kanal+"] = "KEY_CHUP", ["kanal-"] = "KEY_CHDOWN",
        ["quelle"] = "KEY_SOURCE", ["hdmi"] = "KEY_HDMI", ["aus"] = "KEY_POWER",
        ["play"] = "KEY_PLAY", ["pause"] = "KEY_PAUSE", ["stop"] = "KEY_STOP",
    };
}

public record TvInfo(string Ip, string Name, string Model, string RawJson)
{
    public override string ToString() => $"{Name} ({Model}) – {Ip}";
}

public record TvApp(string Id, string Name);

public static class Discovery
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };

    public static async Task<List<TvInfo>> FindAll()
    {
        var ips = await SsdpSearch(TimeSpan.FromSeconds(3));
        if (ips.Count == 0)
        {
            Console.WriteLine("Keine SSDP-Antwort, durchsuche das lokale Netz direkt ...");
            ips = await ScanSubnets();
        }
        var infos = await Task.WhenAll(ips.Select(GetInfo));
        return infos.Where(i => i != null).Select(i => i!).DistinctBy(i => i.Ip).ToList();
    }

    public static async Task<TvInfo?> GetInfo(string ip)
    {
        try
        {
            var json = await Http.GetStringAsync($"http://{ip}:8001/api/v2/");
            var root = JsonNode.Parse(json);
            var dev = root?["device"];
            var name = dev?["name"]?.GetValue<string>() ?? root?["name"]?.GetValue<string>() ?? "Samsung TV";
            var model = dev?["modelName"]?.GetValue<string>() ?? "?";
            return new TvInfo(ip, WebUtility.HtmlDecode(name), model, json);
        }
        catch { return null; }
    }

    static async Task<HashSet<string>> SsdpSearch(TimeSpan duration)
    {
        var result = new HashSet<string>();
        string[] targets = { "urn:samsung.com:device:RemoteControlReceiver:1", "urn:dial-multiscreen-org:service:dial:1" };
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
        var dest = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
        foreach (var st in targets)
        {
            var msg = Encoding.ASCII.GetBytes(
                "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: " + st + "\r\n\r\n");
            await udp.SendAsync(msg, dest);
        }
        using var cts = new CancellationTokenSource(duration);
        try
        {
            while (true)
            {
                var res = await udp.ReceiveAsync(cts.Token);
                var text = Encoding.ASCII.GetString(res.Buffer);
                if (text.Contains("samsung", StringComparison.OrdinalIgnoreCase) || text.Contains("dial", StringComparison.OrdinalIgnoreCase))
                    result.Add(res.RemoteEndPoint.Address.ToString());
            }
        }
        catch (OperationCanceledException) { }
        return result;
    }

    static async Task<HashSet<string>> ScanSubnets()
    {
        var candidates = new List<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var ua in nic.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                var b = ua.Address.GetAddressBytes();
                if (b[0] == 169 && b[1] == 254) continue; // keine echte Netzadresse
                for (int h = 1; h < 255; h++) candidates.Add($"{b[0]}.{b[1]}.{b[2]}.{h}");
            }
        }
        var open = new System.Collections.Concurrent.ConcurrentBag<string>();
        await Parallel.ForEachAsync(candidates.Distinct(), new ParallelOptions { MaxDegreeOfParallelism = 64 }, async (host, ct) =>
        {
            using var tcp = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(400);
            try { await tcp.ConnectAsync(host, 8001, cts.Token); open.Add(host); } catch { }
        });
        return open.ToHashSet();
    }
}

public sealed class TvRemote : IAsyncDisposable
{
    readonly string _ip, _name;
    readonly ClientWebSocket _ws = new();
    public string? Token { get; private set; }
    public bool IsOpen => _ws.State == WebSocketState.Open;

    public TvRemote(string ip, string name, string? token)
    {
        _ip = ip; _name = name; Token = token;
        // Der TV nutzt ein selbstsigniertes Zertifikat; nur für diese eine Verbindung im Heimnetz akzeptieren.
        _ws.Options.RemoteCertificateValidationCallback = (_, _, _, _) => true;
    }

    public async Task ConnectAsync()
    {
        var nameB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(_name));
        var url = $"wss://{_ip}:8002/api/v2/channels/samsung.remote.control?name={Uri.EscapeDataString(nameB64)}";
        if (!string.IsNullOrEmpty(Token)) url += "&token=" + Token;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await _ws.ConnectAsync(new Uri(url), cts.Token);

        // Auf Bestätigung warten (bis zu 30 s, damit am TV "Zulassen" gedrückt werden kann).
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (true)
        {
            var msg = await ReceiveAsync(wait.Token);
            var ev = msg?["event"]?.GetValue<string>();
            if (ev == "ms.channel.connect")
            {
                var t = msg?["data"]?["token"]?.ToString();
                if (!string.IsNullOrEmpty(t)) Token = t;
                return;
            }
            if (ev == "ms.channel.unauthorized")
                throw new Exception("Zugriff am TV abgelehnt. Unter Einstellungen > Allgemein > Externe Geräteverwaltung > Geräteverbindungs-Manager freigeben.");
            if (ev == "ms.channel.timeOut")
                throw new Exception("Am TV wurde nicht rechtzeitig \"Zulassen\" gewählt.");
        }
    }

    public Task SendKeyAsync(string key) => SendAsync(new JsonObject
    {
        ["method"] = "ms.remote.control",
        ["params"] = new JsonObject
        {
            ["Cmd"] = "Click", ["DataOfCmd"] = key, ["Option"] = "false", ["TypeOfRemote"] = "SendRemoteKey",
        },
    });

    public Task SendTextAsync(string text) => SendAsync(new JsonObject
    {
        ["method"] = "ms.remote.control",
        ["params"] = new JsonObject
        {
            ["Cmd"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(text)),
            ["DataOfCmd"] = "base64", ["TypeOfRemote"] = "SendInputString",
        },
    });

    public async Task<List<TvApp>> GetInstalledAppsAsync()
    {
        await SendAsync(new JsonObject
        {
            ["method"] = "ms.channel.emit",
            ["params"] = new JsonObject { ["event"] = "ed.installedApp.get", ["to"] = "host" },
        });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            var msg = await ReceiveAsync(cts.Token);
            if (msg?["event"]?.GetValue<string>() != "ed.installedApp.get") continue;
            var list = msg["data"]?["data"]?.AsArray() ?? new JsonArray();
            return list.Select(a => new TvApp(a?["appId"]?.ToString() ?? "", a?["name"]?.ToString() ?? ""))
                       .OrderBy(a => a.Name).ToList();
        }
    }

    public async Task LaunchAppAsync(string appId)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var res = await http.PostAsync($"http://{_ip}:8001/api/v2/applications/{Uri.EscapeDataString(appId)}", null);
        if (res.IsSuccessStatusCode) return;
        // Manche Modelle starten Apps nur über den WebSocket.
        await SendAsync(new JsonObject
        {
            ["method"] = "ms.channel.emit",
            ["params"] = new JsonObject
            {
                ["event"] = "ed.apps.launch", ["to"] = "host",
                ["data"] = new JsonObject { ["appId"] = appId, ["action_type"] = "DEEP_LINK" },
            },
        });
    }

    async Task SendAsync(JsonObject obj)
    {
        var bytes = Encoding.UTF8.GetBytes(obj.ToJsonString());
        await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
    }

    async Task<JsonNode?> ReceiveAsync(CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        WebSocketReceiveResult r;
        do
        {
            r = await _ws.ReceiveAsync(buffer, ct);
            if (r.MessageType == WebSocketMessageType.Close) throw new Exception("TV hat die Verbindung geschlossen.");
            ms.Write(buffer, 0, r.Count);
        } while (!r.EndOfMessage);
        try { return JsonNode.Parse(ms.ToArray()); } catch (JsonException) { return null; }
    }

    public async ValueTask DisposeAsync()
    {
        if (_ws.State == WebSocketState.Open)
            try { await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
        _ws.Dispose();
    }
}

public static class TokenStore
{
    public static Dictionary<string, string> Load(string path)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new(); }
        catch { return new(); }
    }

    public static void Save(string path, Dictionary<string, string> tokens)
    {
        try { File.WriteAllText(path, JsonSerializer.Serialize(tokens, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception ex) { Console.WriteLine($"Token konnte nicht gespeichert werden: {ex.Message}"); }
    }
}
