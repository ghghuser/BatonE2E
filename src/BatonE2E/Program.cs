using System.Text;
using BatonE2E.Core;
using BatonE2E.Core.Engine;
using BatonE2E.Core.Logging;
using BatonE2E.Core.Security;

namespace BatonE2E;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            Loc.Load(Path.Combine(AppContext.BaseDirectory, "Lang"), "ja");
            AppLog.FilePath = Path.Combine(AppContext.BaseDirectory, "BatonE2E.log");
            return await RunAsync(args);
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, "BatonE2E-crash.log"), ex.ToString());
            Console.WriteLine(Loc.Get("console.fatal", ex.Message));
            if (!Console.IsInputRedirected)
            {
                Console.WriteLine(Loc.Get("console.press.enter"));
                Console.ReadLine();
            }
            return 1;
        }
    }

    private static string? Opt(string[] args, string name, string env)
    {
        var i = Array.IndexOf(args, name);
        if (i >= 0 && i + 1 < args.Length) return args[i + 1];
        var e = Environment.GetEnvironmentVariable(env);
        return string.IsNullOrEmpty(e) ? null : e;
    }

    private static async Task<int> RunAsync(string[] args)
    {
        var o = new EngineOptions
        {
            SourcePort = int.Parse(Opt(args, "--source-port", "BATONE2E_SOURCE_PORT") ?? "8000"),
            SourceBind = Opt(args, "--source-bind", "BATONE2E_SOURCE_BIND") ?? "127.0.0.1",
            ViewPort = int.Parse(Opt(args, "--view-port", "BATONE2E_VIEW_PORT") ?? "8080"),
            Access = new AccessOptions
            {
                MaxConnPerClient = int.Parse(Opt(args, "--max-conn-per-client", "BATONE2E_MAX_CONN_PER_CLIENT") ?? "3"),
                RateWindowSec = int.Parse(Opt(args, "--rate-window", "BATONE2E_RATE_WINDOW") ?? "10"),
                RateMaxRequests = int.Parse(Opt(args, "--rate-max", "BATONE2E_RATE_MAX") ?? "30"),
                RateBanSec = int.Parse(Opt(args, "--rate-ban", "BATONE2E_RATE_BAN") ?? "60"),
                DenyRules = (Opt(args, "--deny", "BATONE2E_DENY") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList(),
            },
            ViewPath = Opt(args, "--view-path", "BATONE2E_VIEW_PATH") ?? "/",
            Mount = Opt(args, "--mount", "BATONE2E_MOUNT") ?? "/stream",
            MaxViewers = int.Parse(Opt(args, "--max-viewers", "BATONE2E_MAX_VIEWERS") ?? "20"),
            SourcePassword = Opt(args, "--source-password", "BATONE2E_SOURCE_PASSWORD") ?? PassphraseGenerator.Generate(4, 4),
            ViewPassword = Opt(args, "--password", "BATONE2E_PASSWORD") ?? PassphraseGenerator.Generate(),
            PageTitle = Opt(args, "--title", "BATONE2E_TITLE") ?? "ライブ配信",
            CertDir = Opt(args, "--cert-dir", "BATONE2E_CERT_DIR"),
            RegenCert = args.Contains("--regen-cert"),
            AcceptAnySourceUser = args.Contains("--accept-any-source-user"),
            SourceTls = Enum.Parse<SourceTlsMode>(Opt(args, "--source-tls", "BATONE2E_SOURCE_TLS") ?? "auto", true),
            // ミラー（CIの結合試験用）。--upstream を指定するとミラーとして起動する。
            UpstreamUrl = Opt(args, "--upstream", "BATONE2E_UPSTREAM") ?? "",
            MirrorNumber = int.Parse(Opt(args, "--mirror-number", "BATONE2E_MIRROR_NUMBER") ?? "1"),
            MirrorServePage = args.Contains("--mirror-serve-page"),
            AllowedMirrors = (Opt(args, "--allowed-mirrors", "BATONE2E_ALLOWED_MIRRORS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList(),
            MirrorPolicy = Enum.Parse<MirrorPolicy>(Opt(args, "--mirror-policy", "BATONE2E_MIRROR_POLICY") ?? "listed", true),
            MirrorFirst = args.Contains("--mirror-first"),
        };

        Console.WriteLine(AppInfo.Title);
        Console.WriteLine(Loc.Get("app.license"));
        await using var engine = new RelayEngine(o);
        await engine.StartAsync();

        Console.WriteLine();
        Console.WriteLine(Loc.Get("console.source.title"));
        Console.WriteLine("  " + Loc.Get("console.source.server"));
        Console.WriteLine("  " + Loc.Get("console.source.port", o.SourcePort));
        Console.WriteLine("  " + Loc.Get("console.source.mount", o.Mount));
        Console.WriteLine("  " + Loc.Get("console.source.user"));
        Console.WriteLine("  " + Loc.Get("console.source.password", o.SourcePassword));
        Console.WriteLine("  " + Loc.Get(o.SourceTls switch
        {
            SourceTlsMode.Off => "console.source.tls.off",
            SourceTlsMode.On => "console.source.tls.on",
            _ => "console.source.tls.auto",
        }));
        if (engine.SourceCertFingerprintColon != null)
        {
            Console.WriteLine("    " + Loc.Get("console.source.tls.fp", engine.SourceCertFingerprintColon));
            Console.WriteLine("    " + Loc.Get("console.source.tls.cer", Path.Combine(engine.SourceCertDir ?? "", "source.cer")));
            if (engine.SourceCertRegenerated) Console.WriteLine("    " + Loc.Get("log.tls.regen"));
        }
        if (o.AcceptAnySourceUser) Console.WriteLine(Loc.Get("console.warn.anyuser"));
        Console.WriteLine(Loc.Get("console.view.title"));
        Console.WriteLine("  " + Loc.Get("console.view.url", $"http://127.0.0.1:{o.ViewPort}{(EngineOptions.NormalizeViewPath(o.ViewPath) == "/" ? "/" : EngineOptions.NormalizeViewPath(o.ViewPath))}"));
        Console.WriteLine("  " + Loc.Get("console.view.tunnel"));
        Console.WriteLine("  " + Loc.Get("console.view.passphrase", o.ViewPassword));
        Console.WriteLine(Loc.Get("console.warn.random"));
        Console.WriteLine(Loc.Get("console.stop"));
        Console.WriteLine();

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        long last = 0;
        try
        {
            while (!cts.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(10), cts.Token);
                var st = engine.Stats;
                var kb = st.BytesIn / 1024;
                var src = st.SourceActive ? Loc.Get("console.stats.source", st.SourceMime) : Loc.Get("console.stats.none");
                AppLog.Info(Loc.Get("console.stats", kb, (kb - last) / 10, st.Frames, engine.Hub?.ViewerCount ?? 0, st.CheckOk, st.CheckNg, src));
                last = kb;
            }
        }
        catch (OperationCanceledException) { }
        return 0;
    }
}
