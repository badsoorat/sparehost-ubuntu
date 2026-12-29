// Tries the Android part without a window. Everything goes to the folder SPAREHOST_HOME names, never to the person's own.
//   android-dev dev list [x64|arm64]      what Google offers now, the terms still to agree to, and the command line of a start
//   android-dev dev fetch x64|arm64       downloads Google's emulator package into SPAREHOST_ANDROID_SDK (nothing is run)
//   android-dev dev run NAME              starts a phone and does the lines it reads: shot FILE, tap X Y, hold X Y, scroll DX DY,
//                                         key CODE, type TEXT, switch NAME on|off, adb COMMAND, wait SECONDS, stop, off
//   android-dev ANYTHING ELSE             Sparehost's own command line
using System.Diagnostics;
using Sparehost.Engine;
using Sparehost.Engine.Android;

if (args is not ["dev", ..]) return await CommandLine.RunAsync(args);
if (Environment.GetEnvironmentVariable("SPAREHOST_HOME") is not { Length: > 0 } || Environment.GetEnvironmentVariable("SPAREHOST_ANDROID_SDK") is not { Length: > 0 })
{
    Console.Error.WriteLine("Set SPAREHOST_HOME and SPAREHOST_ANDROID_SDK to test folders first.");
    return 2;
}
var clock = Stopwatch.StartNew();
void Say(string line) => Console.WriteLine($"[{clock.Elapsed.TotalSeconds,6:0.0}] {line}");
try
{
    switch (args[1..])
    {
        case ["list", .. var rest]: await ListAsync(rest is [] ? HostInfo.Current.IsArm64 : rest[0] == "arm64"); return 0;
        case ["fetch", var processor]: await FetchAsync(processor == "arm64"); return 0;
        case ["run", var name]: await RunAsync(name); return 0;
        default: Console.Error.WriteLine("See the top of Program.cs."); return 2;
    }
}
// Everything else too: an error nobody catches ends the program as a crash, and Ubuntu opens a window about those.
catch (Exception e) { Say(e is Failure ? "Failure: " + e.Message : e.ToString()); return 1; }

async Task ListAsync(bool arm64)
{
    var offer = await AndroidOffer.LoadAsync(HostInfo.Current with { IsArm64 = arm64 });
    var (main, older) = AndroidEmulator.Split(offer.Versions);
    Say("Main: " + string.Join("; ", main.Select(AndroidOffer.Label)));
    Say("Older: " + string.Join("; ", older.Select(AndroidOffer.Label)));
    Say($"Kind says: {new AndroidKind().Unavailable(HostInfo.Current with { IsArm64 = arm64 }) ?? "it can run here"}");
    var version = offer.Recommended;
    Say($"{version.Title}: {version.Package.File.Address} {version.Package.File.Bytes} bytes sha1 {version.Package.File.Sha1}");
    foreach (var terms in offer.Terms(offer.Versions)) Say($"To agree: {terms.Id}, {terms.Heading}, {terms.Text.Length} letters, mark {AndroidEmulator.LicenseMark(terms.Text)}");
    Say($"Downloads {offer.DownloadBytes(version)} bytes, needs {offer.NeedBytes(version)} bytes free, storage choices {string.Join(", ", offer.StorageChoices(version, DiskSpace.Free(AndroidSdk.Root)))}");
    Say("Start: emulator " + string.Join(' ', AndroidEmulator.Arguments(5554, 41000, AndroidHost.Graphics()[0], AndroidEmulator.Media(true, false, false), null)));
}

async Task FetchAsync(bool arm64)
{
    var packages = await AndroidSdk.PackagesAsync(arm64);
    var emulator = packages.Find("emulator") ?? throw new Failure("Google's list has no emulator for this processor.");
    Say($"{emulator.File.Address} {emulator.Revision}, {emulator.File.Bytes} bytes, sha1 {emulator.File.Sha1}");
    await AndroidSdk.InstallAsync([emulator], Say, default);
    Say($"In {AndroidSdk.Folder(emulator)}: {(AndroidSdk.IsHere(emulator) ? "whole" : "not there")}");
}

async Task RunAsync(string name)
{
    var store = new Store();
    using var switches = new MachineSwitches(store);
    using var clipboard = new TestClipboard(store);
    await using var phone = new AndroidKind().Open(store.Load(name), new HostServices(store, switches, clipboard));
    phone.Changed += () => Say($"{phone.State}, {(phone.Screen is { } s ? $"screen {s.Width}x{s.Height}" : "no screen")}");
    await phone.StartAsync();
    Say("started: " + string.Join(", ", (await phone.AskAsync("status", new Dictionary<string, string>())).Select(pair => $"{pair.Key}={pair.Value}")));
    var status = await phone.AskAsync("status", new Dictionary<string, string>());
    while (Console.ReadLine() is { } line)
    {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) continue;
        int Number(int at) => int.Parse(words[at]);
        try
        {
            if (words[0] is "stop" or "off")
            {
                if (words[0] == "stop") await phone.RequestStopAsync(); else await phone.TurnOffAsync();
                await phone.Stopped.WaitAsync(TimeSpan.FromMinutes(3));
                Say("stopped");
                return;
            }
            if (words[0] == "wait") { await Task.Delay(Number(1) * 1000); continue; }
            if (words[0] == "switch") { switches.Set(phone.Machine, words[1], words[2] == "on"); Say($"{line}: live {await phone.ApplySwitchAsync(words[1], words[2] == "on")}"); continue; }
            if (words[0] == "adb")
            {
                using var adb = Process.Start(new ProcessStartInfo(status["adb"], ["-s", status["serial"], "shell", line[4..]]) { RedirectStandardOutput = true, RedirectStandardInput = true })!;
                adb.StandardInput.Close();   // else it reads the lines meant for this tool
                Say($"{line}: {(await adb.StandardOutput.ReadToEndAsync()).Trim()}");
                continue;
            }
            var screen = phone.Screen ?? throw new Failure("There is no screen now.");
            switch (words[0])
            {
                case "shot":
                    byte[] frame = [];
                    var (width, height) = screen.CopyFrame(ref frame);
                    File.WriteAllBytes(words[1], Png.Encode(frame, width, height));
                    break;
                case "tap": screen.Pointer(Number(1), Number(2), PointerButtons.Left); await Task.Delay(60); screen.Pointer(Number(1), Number(2), PointerButtons.None); break;
                case "hold": screen.Pointer(Number(1), Number(2), PointerButtons.Right); screen.Pointer(Number(1), Number(2), PointerButtons.None); break;
                case "scroll": screen.Scroll(Number(1), Number(2)); break;
                case "key": screen.Key(Number(1), true); await Task.Delay(60); screen.Key(Number(1), false); break;
                case "type": await screen.TypeAsync(line[5..]); break;
                default: throw new Failure("Unknown: " + words[0]);
            }
            Say(line);
        }
        catch (Exception e) when (e is Failure or IOException or FormatException or IndexOutOfRangeException) { Say($"{line}: {e.Message}"); }
    }
    await phone.TurnOffAsync();
}
