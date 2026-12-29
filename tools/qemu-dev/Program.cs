// A small console program that tries the QEMU part of the engine on its own, with switches and a clipboard in memory.
//   qemu-dev create NAME [--memory 3] [--version 26.04] [--disk 64] [--keep-installer]
//   qemu-dev run NAME [clipboard=on] [sound=off] ...     owns the machine until it stops; the rest talk to it:
//   qemu-dev do NAME shot FILE.png | type TEXT | type-file FILE | key 125 | key 29+56+20 | click X Y [right] | move X Y | scroll DX DY
//                    clip-set TEXT | clip-set-file FILE.txt | clip-set-png FILE.png | clip-get | clip-save FILE.png | clip-clear
//                    switch NAME on|off | ask ACTION [key=value ...] | state | stop | off
//   qemu-dev edit NAME memoryGiB=4 diskGiB=66            changes machine.json
using System.IO.Compression;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Sparehost.Engine;
using Sparehost.Engine.Qemu;

var clock = System.Diagnostics.Stopwatch.StartNew();
void Tell(string line) => Console.Error.WriteLine($"[{clock.Elapsed:hh\\:mm\\:ss}] {line}");
string Line(string name) => Path.Combine(LinuxHost.RuntimeFolder, $"dev-{name}.sock");
var clipboard = new TestClipboard();
var switches = new TestSwitches();
var services = new HostServices(new Store(), switches, clipboard);

try
{
    // `cli start` leaves an owner behind by running this same program with the engine's own hidden command.
    if (args is ["__run", ..]) return await CommandLine.RunAsync(args);
    if (args.Length < 2) throw new Failure("usage: qemu-dev create|run|do|edit NAME ...");
    var name = args[1];
    // The engine's whole command line, as the sparehost program runs it:  qemu-dev cli ls
    if (args[0] == "cli") return await CommandLine.RunAsync(args[1..]);
    switch (args[0])
    {
        case "create":
        {
            string? Option(string option) => Array.IndexOf(args, "--" + option) is > 0 and var at && at + 1 < args.Length ? args[at + 1] : null;
            int? Number(string option) => Option(option) is { } text ? int.Parse(text) : null;
            using var stop = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
            using var term = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, c => { c.Cancel = true; stop.Cancel(); });
            services.Store.Prepare();
            using var setup = FileLock.Take(services.Store.SetupLock(name));
            await new UbuntuKind().CreateAsync(new CreateRequest(name, GuestOS.Ubuntu)
            {
                Version = Option("version"), Cpus = Number("cpus"), MemoryGiB = Number("memory"), DiskGiB = Number("disk"), KeepInstaller = args.Contains("--keep-installer"),
            }, services, Tell, stop.Token);
            return 0;
        }
        case "edit":
        {
            var machine = services.Store.Load(name);
            foreach (var pair in args[2..].Select(a => a.Split('=')))
                if (pair[0] == "memoryGiB") machine.MemoryGiB = int.Parse(pair[1]); else if (pair[0] == "diskGiB") machine.DiskGiB = int.Parse(pair[1]); else throw new Failure("edit what?");
            services.Store.Save(machine);
            return 0;
        }
        case "run":
        {
            foreach (var pair in args[2..].Select(a => a.Split('='))) switches.Values[pair[0]] = pair[1] == "on";
            using var use = FileLock.Take(services.Store.RuntimeLock(name));
            await using var machine = new UbuntuKind().Open(services.Store.Load(name), services);
            machine.Changed += () => Tell($"state: {machine.State}, screen: {machine.Screen?.Width} x {machine.Screen?.Height}");
            await machine.StartAsync();
            File.Delete(Line(name));
            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(Line(name)));
            listener.Listen();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    using var caller = await listener.AcceptAsync();
                    using var stream = new NetworkStream(caller);
                    using var reader = new StreamReader(stream, leaveOpen: true);
                    string answer;
                    try { answer = await Do(machine, JsonSerializer.Deserialize<string[]>((await reader.ReadLineAsync())!)!); }
                    catch (Exception e) { answer = "FAILED: " + e.Message; }
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(answer + "\n"));
                }
            });
            await machine.Stopped;
            File.Delete(Line(name));
            Tell("stopped");
            return 0;
        }
        case "do":
        {
            using var line = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await line.ConnectAsync(new UnixDomainSocketEndPoint(Line(name)));
            using var stream = new NetworkStream(line);
            await stream.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(args[2..]) + "\n"));
            using var reader = new StreamReader(stream);
            var answer = (await reader.ReadToEndAsync()).TrimEnd('\n');
            Console.WriteLine(answer);
            return answer.StartsWith("FAILED") ? 1 : 0;
        }
        default: throw new Failure("Unknown command");
    }
}
catch (Failure failure) { Console.Error.WriteLine("qemu-dev: " + failure.Message); return 1; }
catch (SocketException) { Console.Error.WriteLine("qemu-dev: that machine isn't running here"); return 1; }
catch (OperationCanceledException) { Console.Error.WriteLine("qemu-dev: cancelled"); return 130; }

async Task<string> Do(IRunningMachine machine, string[] words)
{
    var screen = machine.Screen ?? throw new Failure("no screen");
    switch (words[0])
    {
        case "shot":
            byte[] pixels = [];
            var (width, height) = screen.CopyFrame(ref pixels);
            File.WriteAllBytes(words[1], Png.Make(pixels, width, height));
            return $"{width} x {height}" + (screen is IPointerShape { Shape: { } shape } ? $", pointer {shape.Width} x {shape.Height}" : ", no pointer shape");
        case "type" or "type-file":
            var text = words[0] == "type" ? words[1].Replace("\\n", "\n") : File.ReadAllText(words[1]);
            var time = System.Diagnostics.Stopwatch.StartNew();
            await screen.TypeAsync(text);
            return $"typed {text.Length} characters in {time.Elapsed.TotalSeconds:0.0} s";
        case "key":
            var codes = words[1].Split('+').Select(int.Parse).ToArray();
            foreach (var code in codes) screen.Key(code, true);
            await Task.Delay(50);
            foreach (var code in codes.Reverse()) screen.Key(code, false);
            return "ok";
        case "move": screen.Pointer(int.Parse(words[1]), int.Parse(words[2]), PointerButtons.None); return "ok";
        case "click":
            var (x, y, button) = (int.Parse(words[1]), int.Parse(words[2]), words.Length > 3 ? PointerButtons.Right : PointerButtons.Left);
            screen.Pointer(x, y, PointerButtons.None); await Task.Delay(40);
            screen.Pointer(x, y, button); await Task.Delay(40);
            screen.Pointer(x, y, PointerButtons.None);
            return "ok";
        case "scroll": screen.Scroll(int.Parse(words[1]), int.Parse(words[2])); return "ok";
        case "clip-set": clipboard.Copy(new ClipboardContent(words[1], null)); return "ok";
        case "clip-set-file": clipboard.Copy(new ClipboardContent(File.ReadAllText(words[1]), null)); return "ok";
        case "clip-set-png": clipboard.Copy(new ClipboardContent(null, File.ReadAllBytes(words[1]))); return "ok";
        case "clip-get": return clipboard.Content switch { null => "(empty)", { Text: { } copied } => "text: " + copied, { Png: var png } => $"png: {png!.Length} bytes" } + $" [written by the machine {clipboard.Writes} times]";
        case "clip-save": File.WriteAllBytes(words[1], clipboard.Content?.Png ?? Encoding.UTF8.GetBytes(clipboard.Content?.Text ?? "")); return "ok";
        case "clip-clear": clipboard.Content = null; return "ok";
        case "switch":
            switches.Values[words[1]] = words[2] == "on";
            return $"applied now: {await machine.ApplySwitchAsync(words[1], words[2] == "on")}";
        case "ask":
            var answer = await machine.AskAsync(words[1], words[2..].Select(w => w.Split('=', 2)).ToDictionary(w => w[0], w => w[1]));
            return string.Join("\n", answer.Select(pair => $"{pair.Key}={pair.Value}"));
        case "state": return $"{machine.State}, {screen.Width} x {screen.Height}";
        case "stop": case "off":
            time = System.Diagnostics.Stopwatch.StartNew();
            await (words[0] == "stop" ? machine.RequestStopAsync() : machine.TurnOffAsync());
            var ended = await Task.WhenAny(machine.Stopped, Task.Delay(90_000)) == machine.Stopped;
            return ended ? $"stopped after {time.Elapsed.TotalSeconds:0.0} s" : "still on after 90 s";
        default: throw new Failure("do what?");
    }
}

sealed class TestSwitches : IMachineSwitches
{
    public readonly Dictionary<string, bool> Values = new() { [Switches.Sound] = true, [Switches.Microphone] = true };
    public bool IsOn(Machine machine, string name) => Values.GetValueOrDefault(name);
    public void Set(Machine machine, string name, bool on) => Values[name] = on;
}

sealed class TestClipboard : IHostClipboard
{
    public ClipboardContent? Content;
    public int Writes;
    public event Action? Copied;
    public void Copy(ClipboardContent content) { Content = content; Copied?.Invoke(); }
    public Task<ClipboardContent?> ReadAsync(CancellationToken cancel = default) => Task.FromResult(Content);
    public Task WriteAsync(ClipboardContent content, CancellationToken cancel = default) { Content = content; Writes++; return Task.CompletedTask; }
}

/// <summary>A plain PNG writer (blue, green, red, unused in).</summary>
static class Png
{
    public static byte[] Make(byte[] pixels, int width, int height)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            var row = new byte[1 + width * 3];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var at = (y * width + x) * 4;
                    (row[1 + x * 3], row[2 + x * 3], row[3 + x * 3]) = (pixels[at + 2], pixels[at + 1], pixels[at]);
                }
                zlib.Write(row);
            }
        }
        using var file = new MemoryStream();
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]);
        Part(file, "IHDR", [.. Big(width), .. Big(height), 8, 2, 0, 0, 0]);
        Part(file, "IDAT", packed.ToArray());
        Part(file, "IEND", []);
        return file.ToArray();
    }
    static byte[] Big(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
    static void Part(MemoryStream file, string kind, byte[] data)
    {
        byte[] body = [.. Encoding.ASCII.GetBytes(kind), .. data];
        file.Write(Big(data.Length)); file.Write(body); file.Write(Big((int)Crc(body)));
    }
    static uint Crc(byte[] data)
    {
        var crc = 0xFFFF_FFFFu;
        foreach (var b in data) { crc ^= b; for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? 0xEDB8_8320 ^ crc >> 1 : crc >> 1; }
        return ~crc;
    }
}
