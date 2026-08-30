// Copyright 2025 HFDownloader.CSharp
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;

namespace HFDownloader.CSharp;

/// <summary>
/// CLI interface for hfdownloader.
/// </summary>
public static class Cli
{
    private static readonly string Version = "1.0.0";

    public static async Task<int> Run(string[] args)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            PrintHelp();
            return 0;
        }

        var command = args[0].ToLowerInvariant();

        try
        {
            if (command == "download" || command == "dl")
                return await DownloadCommand(args.Skip(1).ToArray());
            if (command == "list")
                return await ListCommand(args.Skip(1).ToArray());
            if (command == "info")
                return await InfoCommand(args.Skip(1).ToArray());
            if (command == "plan")
                return await PlanCommand(args.Skip(1).ToArray());
            if (command == "analyze")
                return await AnalyzeCommand(args.Skip(1).ToArray());
            if (command == "rebuild")
                return await RebuildCommand(args.Skip(1).ToArray());
            if (command == "mirror")
                return await MirrorCommand(args.Skip(1).ToArray());
            if (command == "config")
                return await ConfigCommand(args.Skip(1).ToArray());
            if (command == "proxy")
                return await ProxyCommand(args.Skip(1).ToArray());
            if (command == "completion")
                return await CompletionCommand(args.Skip(1).ToArray());
            if (command == "serve")
                return await ServeCommand(args.Skip(1).ToArray());
            if (command == "version" || command == "--version" || command == "-v")
                return VersionCommand();
            if (command == "help")
                return await HelpCommand(args.Skip(1).ToArray());
            return UnknownCommand(command);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[error] {ex.Message}");
            return 1;
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine(@"HuggingFace Model Downloader for .NET 10

Usage: hfdownloader <command> [options]

Commands:
  download, dl   Download models/datasets from HuggingFace Hub
  list           List downloaded models/datasets
  info           Show information about a downloaded model/dataset
  plan           Preview download plan without downloading
  analyze        Analyze a downloaded repository
  rebuild        Rebuild cache symlinks (friendly view) from hub blobs
  mirror         Manage mirror targets (list/add/remove/resolve)
  config         Manage configuration (init/path/show/set)
  completion     Generate shell completion (bash/zsh/powershell/fish)
  proxy          Show and test proxy (info/test)
  serve          Start the web server (API + WebSocket + Dashboard)
  version        Show version information
  help           Show this help message

Download Options:
  --repo, -r     Repository ID (e.g., TheBloke/Mistral-7B-Instruct-v0.2-GGUF)
  --revision     Branch/tag/commit (default: main)
  --dataset      Download a dataset instead of a model
  --filter       Filter files by pattern (can be specified multiple times)
  --exclude      Exclude files matching pattern (can be specified multiple times)
  --exact        Use exact matching instead of substring matching
  --output, -o   Output directory (default: ~/.cache/huggingface)
  --token        HuggingFace access token
  --endpoint     Custom HuggingFace endpoint
  --concurrency  Number of parallel connections per file (default: 8)
  --max-downloads Max simultaneous downloads (default: CPU count)
  --retries      Number of retry attempts (default: 4)
  --proxy        Proxy URL (e.g., http://proxy:8080 or socks5://proxy:1080)

Server Options:
  --port, -p     Server port (default: 8080)
  --addr         Server address (default: 0.0.0.0)
  --token        HuggingFace token for downloads
  --models-dir   Models output directory (default: ./Models)
  --datasets-dir Datasets output directory (default: ./Datasets)
  --cache-dir    HF cache directory
  --local-dir    Flat file mode (instead of HF cache layout)
  --auth-user    Basic auth username
  --auth-pass    Basic auth password
  --proxy        Proxy URL for server downloads

Examples:
  hfdownloader download --repo TheBloke/Mistral-7B-Instruct-v0.2-GGUF --filter q4_k_m
  hfdownloader download --repo meta-llama/Llama-2-7b --token YOUR_TOKEN
  hfdownloader list
  hfdownloader info TheBloke/Mistral-7B-Instruct-v0.2-GGUF
  hfdownloader plan --repo TheBloke/Mistral-7B-Instruct-v0.2-GGUF --filter q4_k_m
  hfdownloader serve --port 8080
  hfdownloader serve --port 8080 --auth-user admin --auth-pass secret
");
    }

    private static async Task<int> DownloadCommand(string[] args)
    {
        var opts = ParseDownloadOptions(args);
        var logger = new ConsoleLogger("CLI", LogLevel.Info);

        if (args.Contains("--help") || args.Contains("-h"))
        {
            Console.WriteLine("Usage: hfdownloader download [options]");
            Console.WriteLine("Download a model (or dataset) from the HuggingFace Hub.");
            Console.WriteLine();
            Console.WriteLine("Options:");
            Console.WriteLine("  --repo <owner/repo>     Repository to download (required)");
            Console.WriteLine("  --revision <rev>        Branch, tag or commit SHA (default: main)");
            Console.WriteLine("  --filter <pattern>      Only download files matching substring (repeatable)");
            Console.WriteLine("  --exclude <pattern>     Skip files matching substring (repeatable)");
            Console.WriteLine("  --exact-match           Match whole segments instead of substrings");
            Console.WriteLine("  --append-filter-subdir  Put filtered files into a subdirectory");
            Console.WriteLine("  --dataset               Download a dataset instead of a model");
            Console.WriteLine("  --output <dir>          HF cache dir (default: ~/.cache/huggingface or HF_HOME)");
            Console.WriteLine("  --token <token>         HF access token for private repos");
            Console.WriteLine("  --endpoint <url>        Custom HF endpoint (default: https://huggingface.co)");
            Console.WriteLine("  --proxy <url>           HTTP/SOCKS5 proxy for downloads");
            Console.WriteLine("  --concurrency <n>       Parallel connections per file (default: 8)");
            Console.WriteLine("  --retries <n>           HTTP retry count (default: 4)");
            Console.WriteLine("  --max-downloads <n>     Max simultaneous file downloads");
            Console.WriteLine();
            Console.WriteLine("Examples:");
            Console.WriteLine("  hfdownloader download --repo TheBloke/Mistral-7B-Instruct-v0.2-GGUF");
            Console.WriteLine("  hfdownloader download --repo o/r --filter q4_k_m --exclude onnx");
            return 0;
        }

        if (string.IsNullOrEmpty(opts.Repo))
        {
            Console.Error.WriteLine("Error: --repo is required");
            Console.Error.WriteLine("Example: hfdownloader download --repo TheBloke/Mistral-7B-Instruct-v0.2-GGUF");
            return 1;
        }

        var job = new Job(
            Repo: opts.Repo,
            IsDataset: opts.Dataset,
            Revision: opts.Revision ?? "main",
            Filters: opts.Filters,
            Excludes: opts.Excludes,
            ExactMatch: opts.Exact,
            AppendFilterSubdir: opts.AppendFilterSubdir
        );

        var settings = new Settings
        {
            CacheDir = opts.Output,
            Concurrency = opts.Concurrency,
            MaxActiveDownloads = opts.MaxDownloads,
            Retries = opts.Retries,
            Token = opts.Token,
            Endpoint = opts.Endpoint
        };

        logger.Info("CLI", $"Downloading: {job.Repo}");
        logger.Info("CLI", $"Revision: {job.Revision}");
        if (opts.Filters?.Length > 0)
            logger.Info("CLI", $"Filters: {string.Join(", ", opts.Filters)}");
        Console.WriteLine();

        var downloader = new Downloader(settings, ProgressCallback, logger: logger);

        try
        {
            await downloader.DownloadAsync(job);
            Console.WriteLine();
            logger.Info("CLI", "Download complete!");
            return 0;
        }
        catch (ApiException apiEx)
        {
            logger.Error("CLI", apiEx, $"API Error: {apiEx.Message}");
            Console.Error.WriteLine($"API Error: {apiEx.Message}");
            Console.Error.WriteLine($"Status: {apiEx.StatusCode}");
            return (int)apiEx.StatusCode;
        }
        catch (Exception ex)
        {
            logger.Error("CLI", ex, $"Error: {ex.Message}");
            Console.Error.WriteLine($"Error: {ex.Message}");
            if (ex.InnerException != null)
                Console.Error.WriteLine($"Inner: {ex.InnerException.Message}");
            return 1;
        }
        finally
        {
            downloader.Dispose();
        }
    }

    private static async Task<int> ListCommand(string[] args)
    {
        var cacheDir = args.Length > 0 ? args[0] : HFCache.GetDefaultCacheDir();

        if (!Directory.Exists(cacheDir))
        {
            Console.WriteLine($"No downloads found in {cacheDir}");
            return 0;
        }

        var modelsDir = Path.Combine(cacheDir, "models");
        var datasetsDir = Path.Combine(cacheDir, "datasets");

        Console.WriteLine($"Downloaded models and datasets in {cacheDir}");
        Console.WriteLine(new string('-', 80));

        if (Directory.Exists(modelsDir))
            await ListRepos(modelsDir, "Model");

        if (Directory.Exists(datasetsDir))
            await ListRepos(datasetsDir, "Dataset");

        return 0;
    }

    private static async Task ListRepos(string dir, string type)
    {
        foreach (var ownerDir in Directory.GetDirectories(dir))
        {
            var owner = Path.GetFileName(ownerDir);
            foreach (var repoDir in Directory.GetDirectories(ownerDir))
            {
                var repo = Path.GetFileName(repoDir);
                var manifestPath = Path.Combine(repoDir, "hfd.yaml");

                if (File.Exists(manifestPath))
                {
                    try
                    {
                        var data = await File.ReadAllTextAsync(manifestPath);
                        var yaml = new YamlDotNet.Serialization.DeserializerBuilder().Build();
                        var manifest = yaml.Deserialize(data);
                        Console.WriteLine($"{type,-10} {owner}/{repo}");
                        if (manifest?.GetType().GetProperty("CompletedAt") != null)
                        {
                            Console.WriteLine($"  Completed: {manifest.GetType().GetProperty("CompletedAt")?.GetValue(manifest)}");
                            Console.WriteLine($"  Files: {manifest.GetType().GetProperty("TotalFiles")?.GetValue(manifest)}");
                            Console.WriteLine($"  Size: {FormatSize((long)(manifest.GetType().GetProperty("TotalSize")?.GetValue(manifest) ?? 0))}");
                        }
                    }
                    catch
                    {
                        Console.WriteLine($"{type,-10} {owner}/{repo} (manifest parse error)");
                    }
                }
                else
                {
                    Console.WriteLine($"{type,-10} {owner}/{repo} (no manifest)");
                }
            }
        }
    }

    private static async Task<int> InfoCommand(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Error: repository ID is required");
            Console.Error.WriteLine("Example: hfdownloader info TheBloke/Mistral-7B-Instruct-v0.2-GGUF");
            return 1;
        }

        var repoId = args[0];
        var parts = repoId.Split('/');
        if (parts.Length != 2)
        {
            Console.Error.WriteLine("Error: repository ID must be in 'owner/name' format");
            return 1;
        }

        var cacheDir = HFCache.GetDefaultCacheDir();
        var manifestPath = Path.Combine(cacheDir, "models", parts[0], parts[1], "hfd.yaml");

        if (!File.Exists(manifestPath))
        {
            Console.Error.WriteLine($"Manifest not found for {repoId}");
            Console.Error.WriteLine($"Searched: {manifestPath}");
            return 1;
        }

        var data = await File.ReadAllTextAsync(manifestPath);
        Console.WriteLine($"Repository: {repoId}");
        Console.WriteLine($"Manifest: {manifestPath}");
        Console.WriteLine(new string('=', 60));
        Console.WriteLine(data);
        return 0;
    }

    private static async Task<int> PlanCommand(string[] args)
    {
        var opts = ParseDownloadOptions(args);

        if (string.IsNullOrEmpty(opts.Repo))
        {
            Console.Error.WriteLine("Error: --repo is required");
            return 1;
        }

        var job = new Job(
            Repo: opts.Repo,
            IsDataset: opts.Dataset,
            Revision: opts.Revision ?? "main",
            Filters: opts.Filters,
            Excludes: opts.Excludes,
            ExactMatch: opts.Exact
        );

        var settings = new Settings
        {
            CacheDir = opts.Output,
            Token = opts.Token,
            Endpoint = opts.Endpoint
        };

        Console.WriteLine($"Planning download for: {job.Repo}");
        Console.WriteLine($"Revision: {job.Revision}");
        Console.WriteLine();

        var downloader = new Downloader(settings, ProgressCallback);

        try
        {
            var plan = await downloader.GetPlanAsync(job);
            Console.WriteLine($"Total files: {plan.Items.Count}");
            Console.WriteLine($"Total size: {FormatSize(plan.Items.Sum(i => i.Size))}");
            Console.WriteLine($"Commit: {plan.Commit}");
            Console.WriteLine();

            foreach (var item in plan.Items)
            {
                var lfsMarker = item.LFS ? " [LFS]" : "";
                var sizeStr = item.Size > 0 ? $" {FormatSize(item.Size)}" : "";
                Console.WriteLine($"  {item.RelativePath}{lfsMarker}{sizeStr}");
            }

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
        finally
        {
            downloader.Dispose();
        }
    }

    private static async Task<int> AnalyzeCommand(string[] args)
    {
        var repo = args.FirstOrDefault(a => !a.StartsWith("--")) ?? "";
        if (string.IsNullOrEmpty(repo))
        {
            Console.WriteLine("Usage: hfdownloader analyze <owner/repo>");
            Console.WriteLine("Analyzes a repository: detects type (GGUF/Transformers/Diffusers/LoRA)");
            Console.WriteLine("and, for GGUF models, reads the header to report architecture,");
            Console.WriteLine("parameters, quantization and estimated RAM.");
            return 1;
        }

        var cfg = new Settings();
        var api = new HuggingFaceApi(new HttpClient(), cfg.Endpoint);
        var job = new Job(repo);

        var files = new List<(string Path, long Size, bool Lfs)>();
        try
        {
            await foreach (var node in api.WalkTree(job, cfg.Token))
            {
                if (node.Type is "file" or "blob")
                    files.Add((node.Path, node.Size, node.Lfs != null));
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error: {ex.Message}");
            return 1;
        }

        var type = GgufAnalyzer.DetectType(files.Select(f => f.Path));
        var totalSize = files.Sum(f => f.Size);

        Console.WriteLine($"Repository: {repo}");
        Console.WriteLine($"Type:       {GgufAnalyzer.TypeName(type)} ({GgufAnalyzer.TypeDescription(type)})");
        Console.WriteLine($"Files:      {files.Count}");
        Console.WriteLine($"Total Size: {FormatSize(totalSize)}");
        Console.WriteLine();

        if (type == GgufAnalyzer.RepoType.Gguf)
        {
            foreach (var f in files.Where(f => f.Path.ToLower().EndsWith(".gguf") || f.Path.ToLower().EndsWith(".ggml")))
            {
                Console.WriteLine($"GGUF file: {f.Path}");
                var info = await FetchGgufHeader(api, job, f.Path, f.Lfs);
                if (info == null)
                {
                    Console.WriteLine("  (could not read GGUF header)");
                    continue;
                }
                var quant = info.FileType >= 0 ? GgufAnalyzer.FileTypeName(info.FileType) : "?";
                var ram = GgufAnalyzer.EstimateRam(info);
                Console.WriteLine($"  Version: {info.Version} | Tensors: {info.TensorCount}");
                Console.WriteLine($"  Architecture: {info.Architecture}");
                if (!string.IsNullOrEmpty(info.Name))
                    Console.WriteLine($"  Name: {info.Name}");
                Console.WriteLine($"  Parameters: {info.ParameterCount:N0}");
                Console.WriteLine($"  Quantization: {quant}");
                if (info.ContextLength > 0)
                    Console.WriteLine($"  Context length: {info.ContextLength:N0}");
                if (ram > 0)
                    Console.WriteLine($"  RAM estimate: {FormatSize((long)ram)}");
            }
        }
        else
        {
            Console.WriteLine("Files:");
            foreach (var f in files.Take(20))
                Console.WriteLine($"  {f.Path} ({FormatSize(f.Size)})");
            if (files.Count > 20)
                Console.WriteLine($"  ... and {files.Count - 20} more files");
        }
                if (type == GgufAnalyzer.RepoType.Gguf)
        {
            var table = GgufAnalyzer.BuildQuantizationTable(
                files.Where(f => f.Path.ToLowerInvariant().EndsWith(".gguf")).Select(f => (f.Path, f.Size)));
            if (table.Count > 0)
            {
                Console.WriteLine();
                Console.WriteLine("Available Quantizations:");
                Console.WriteLine($"  {"OPTION",-14} {"SIZE",12} {"RAM",12} {"QUALITY",-7} FILTER");
                Console.WriteLine($"  {"------------",-14} {"------------",12} {"------------",12} {"-------",-7} ------");
                foreach (var q in table)
                    Console.WriteLine($"  {q.Category,-14} {FormatSize(q.SizeBytes),12} {FormatSize(q.RamBytes),12} {q.Stars,-7} -F {q.Filter}");
            }
        }

return 0;
    }

    /// <summary>
    /// Reads the first 64 KiB of a GGUF file over HTTP Range and parses the header.
    /// </summary>
    private static async Task<GgufAnalyzer.GgufInfo?> FetchGgufHeader(HuggingFaceApi api, Job job, string relPath, bool isLfs)
    {
        try
        {
            var url = isLfs ? api.LfsUrl(job, relPath) : api.RawUrl(job, relPath);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 16 * 1024 * 1024 - 1);
            using var http = new HttpClient();
            using var resp = await http.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
                return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            return GgufAnalyzer.ParseHeader(bytes);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Rebuilds the friendly view (symlinks/hardlinks) from the hub cache.
    /// </summary>
    private static Task<int> RebuildCommand(string[] args)
    {
        var clean = args.Contains("--clean");
        var cacheDir = HFCache.GetDefaultCacheDir();
        for (var i = 0; i < args.Length - 1; i++)
            if (args[i] == "--cache-dir" && i + 1 < args.Length)
                cacheDir = args[i + 1];

        Console.WriteLine($"Rebuilding cache at: {cacheDir}");
        var result = ServerCache.RebuildCacheStatic(cacheDir, clean);
        Console.WriteLine($"Repos scanned:     {result.GetValueOrDefault("reposScanned")}");
        Console.WriteLine($"Symlinks created:  {result.GetValueOrDefault("symlinksCreated")}");
        Console.WriteLine($"Symlinks updated:  {result.GetValueOrDefault("symlinksUpdated")}");
        Console.WriteLine($"Orphans removed:   {result.GetValueOrDefault("orphansRemoved")}");
        if (result.TryGetValue("errors", out var errors) && errors is List<string> errs && errs.Count > 0)
        {
            Console.WriteLine($"Errors: {errs.Count}");
            foreach (var e in errs.Take(10))
                Console.WriteLine($"  {e}");
        }
        return Task.FromResult(0);
    }

    /// <summary>
    /// Manage mirror targets (list/add/remove/resolve).
    /// </summary>
    private static Task<int> MirrorCommand(string[] args) => Task.FromResult(RunMirror(args));

    private static int RunMirror(string[] args)
    {
        var sub = args.FirstOrDefault()?.ToLowerInvariant() ?? "list";
        var mirror = new ServerMirror(new ServerConfig());
        switch (sub)
        {
            case "list":
                var result = mirror.ListTargets();
                var list = result.TryGetValue("targets", out var tObj) && tObj is List<Dictionary<string, object?>> tl ? tl : new List<Dictionary<string, object?>>();
                if (list.Count == 0) { Console.WriteLine("No mirror targets configured."); return 0; }
                foreach (var t in list)
                {
                    var name = t.GetValueOrDefault("name")?.ToString() ?? "?";
                    var path = t.GetValueOrDefault("path")?.ToString() ?? "";
                    var descText = t.GetValueOrDefault("description")?.ToString() ?? "";
                    var exists = t.GetValueOrDefault("exists") is true ? "" : " [MISSING]";
                    Console.WriteLine($"  {name}  {path}  {(string.IsNullOrEmpty(descText) ? "" : $"({descText})")}{exists}");
                }
                return 0;
            case "add":
                if (args.Length < 3) { Console.WriteLine("Usage: hfdownloader mirror add <name> <path> [description]"); return 1; }
                var desc = args.Length > 3 ? string.Join(" ", args.Skip(3)) : "";
                var addRes = mirror.AddTarget(args[1], args[2], desc);
                if (addRes.ContainsKey("error")) { Console.WriteLine($"Error: {addRes["error"]}"); return 1; }
                Console.WriteLine($"Added mirror target '{args[1]}' -> {args[2]}");
                return 0;
            case "remove":
                if (args.Length < 2) { Console.WriteLine("Usage: hfdownloader mirror remove <name>"); return 1; }
                var rmRes = mirror.RemoveTarget(args[1]);
                if (rmRes.ContainsKey("error")) { Console.WriteLine($"Error: {rmRes["error"]}"); return 1; }
                Console.WriteLine($"Removed mirror target '{args[1]}'");
                return 0;
            case "diff" or "push" or "pull":
                if (args.Length < 2) { Console.WriteLine($"Usage: hfdownloader mirror {sub} <target> [revision]"); return 1; }
                var rev = args.Length > 2 ? args[2] : null;
                var opRes = sub switch
                {
                    "diff" => mirror.MirrorDiff(args[1], rev),
                    "push" => mirror.MirrorPush(args[1], rev),
                    _ => mirror.MirrorPull(args[1], rev),
                };
                Console.WriteLine(JsonSerializer.Serialize(opRes, new JsonSerializerOptions { WriteIndented = true }));
                return 0;
            default:
                Console.WriteLine($"Unknown mirror subcommand '{sub}'. Use: list, add, remove, diff, push, pull");
                return 1;
        }
    }

    /// <summary>
    /// Manage configuration file (init/path/show).
    /// </summary>
    private static Task<int> ConfigCommand(string[] args)
    {
        var sub = args.FirstOrDefault()?.ToLowerInvariant() ?? "show";
        switch (sub)
        {
            case "init":
                ConfigManager.Init();
                Console.WriteLine($"Created config: {ConfigManager.GetPath()}");
                return Task.FromResult(0);
            case "path":
                Console.WriteLine(ConfigManager.GetPath());
                return Task.FromResult(0);
            case "set":
                if (args.Length < 3) { Console.WriteLine("Usage: hfdownloader config set <key> <value>"); return Task.FromResult(1); }
                ConfigManager.Set(args[1], string.Join(" ", args.Skip(2)));
                Console.WriteLine($"Set {args[1]} = {string.Join(" ", args.Skip(2))}");
                return Task.FromResult(0);
            case "show":
                var cfg = ConfigManager.Load();
                Console.WriteLine($"Config file: {ConfigManager.GetPath()}");
                if (cfg.Count == 0) { Console.WriteLine("  (not initialized — run 'hfdownloader config init')"); return Task.FromResult(0); }
                foreach (var (k, v) in cfg)
                    Console.WriteLine($"  {k}: {(string.IsNullOrEmpty(v) ? "(unset)" : v)}");
                return Task.FromResult(0);
            default:
                Console.WriteLine($"Unknown config subcommand '{sub}'. Use: init, path, show, set");
                return Task.FromResult(1);
        }
    }

    /// <summary>
    /// Show and test proxy configuration (info/test).
    /// </summary>
    private static async Task<int> ProxyCommand(string[] args)
    {
        var sub = args.FirstOrDefault()?.ToLowerInvariant() ?? "info";
        var cfg = ConfigManager.Load();
        var proxyUrl = cfg.TryGetValue("proxy", out var p) && !string.IsNullOrEmpty(p)
            ? p
            : Environment.GetEnvironmentVariable("HTTPS_PROXY") ?? Environment.GetEnvironmentVariable("HTTP_PROXY");

        switch (sub)
        {
            case "info":
                Console.WriteLine(proxyUrl == null ? "Proxy: (not configured)" : $"Proxy: {proxyUrl}");
                return 0;
            case "test":
                if (string.IsNullOrEmpty(proxyUrl))
                {
                    Console.WriteLine("No proxy configured. Set it with 'hfdownloader config set proxy <url>' or HTTPS_PROXY env.");
                    return 1;
                }
                try
                {
                    using var handler = new HttpClientHandler { Proxy = new System.Net.WebProxy(proxyUrl), UseProxy = true };
                    using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
                    using var resp = await http.GetAsync("https://huggingface.co/api/health");
                    Console.WriteLine($"Proxy OK: {proxyUrl} -> {resp.StatusCode}");
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Proxy FAILED: {proxyUrl} -> {ex.Message}");
                    return 1;
                }
            default:
                Console.WriteLine($"Unknown proxy subcommand '{sub}'. Use: info, test");
                return 1;
        }
    }

        private static Task<int> CompletionCommand(string[] args)
    {
        var shell = args.FirstOrDefault()?.ToLowerInvariant() ?? "bash";
        const string cmds = "download list info plan analyze rebuild mirror config proxy serve version help";
        switch (shell)
        {
            case "bash":
                Console.WriteLine((
                    "#!/usr/bin/env bash\n" +
                    "# bash completion for hfdownloader\n" +
                    "_hfdownloader() {\n" +
                    "    local cur\n" +
                    "    cur=\"${COMP_WORDS[COMP_CWORD]}\"\n" +
                    "    if [ \"$COMP_CWORD\" -eq 1 ]; then\n" +
                    "        COMPREPLY=( $(compgen -W \"__CMDS__\" -- \"$cur\") )\n" +
                    "    fi\n" +
                    "    return 0\n" +
                    "}\n" +
                    "complete -F _hfdownloader hfdownloader hf.exe\n").Replace("__CMDS__", cmds));
                break;
            case "zsh":
                Console.WriteLine((
                    "#compdef hfdownloader\n" +
                    "_hfdownloader() { _arguments '1:command:(__CMDS__)' }\n" +
                    "compdef _hfdownloader hfdownloader hf.exe\n").Replace("__CMDS__", cmds));
                break;
            case "powershell":
                Console.WriteLine((
                    "Register-ArgumentCompleter -Native -CommandName hfdownloader,hf.exe -ScriptBlock {\n" +
                    "    param($wordToComplete, $commandAst, $cursorPosition)\n" +
                    "    \"__CMDS__\" -split ' ' | Where-Object { $_ -like \"$wordToComplete*\" } |\n" +
                    "        ForEach-Object { [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_) }\n" +
                    "}\n").Replace("__CMDS__", cmds));
                break;
            case "fish":
                Console.WriteLine((
                    "complete -c hfdownloader -f -n '__fish_use_subcommand' -a '__CMDS__'\n" +
                    "complete -c hf.exe -f -n '__fish_use_subcommand' -a '__CMDS__'\n").Replace("__CMDS__", cmds));
                break;
            default:
                Console.Error.WriteLine($"Unknown shell '{shell}'. Use: bash, zsh, powershell, fish");
                return Task.FromResult(1);
        }
        return Task.FromResult(0);
    }

private static async Task<int> ServeCommand(string[] args)
    {
        var opts = ParseServeOptions(args);
        var logger = new ConsoleLogger("CLI", LogLevel.Info);

        var config = new ServerConfig
        {
            Addr = opts.Addr,
            Port = opts.Port,
            Token = opts.Token,
            ModelsDir = opts.ModelsDir,
            DatasetsDir = opts.DatasetsDir,
            CacheDir = opts.CacheDir,
            LocalDir = opts.LocalDir,
            Concurrency = opts.Concurrency,
            MaxActive = opts.MaxActive > 0 ? opts.MaxActive : 3,
            MultipartThreshold = opts.MultipartThreshold,
            Verify = opts.Verify,
            Retries = opts.Retries,
            Endpoint = opts.Endpoint,
            AuthUser = opts.AuthUser,
            AuthPass = opts.AuthPass,
            Version = Version,
        };

        if (opts.Proxy != null)
        {
            config.Proxy = new ProxyConfig
            {
                Url = opts.Proxy,
            };
        }

        logger.Info("CLI", $"Starting server on http://{config.Addr}:{config.Port}");
        var server = new Server(config, logger: logger);

        // Handle graceful shutdown
        var shutdownCts = new CancellationTokenSource();
        Console.CancelKeyPress += (s, e) =>
        {
            logger.Info("CLI", "Shutting down...");
            shutdownCts.Cancel();
            e.Cancel = true; // Prevent default handler
        };

        try
        {
            await server.StartAsync(shutdownCts.Token);

            // Wait for shutdown signal
            await Task.Delay(Timeout.Infinite, shutdownCts.Token);
        }
        catch (OperationCanceledException)
        {
            // Expected during shutdown
        }
        finally
        {
            await server.StopAsync();
            logger.Info("CLI", "Server stopped.");
        }

        return 0;
    }

    private static ServeOptions ParseServeOptions(string[] args)
    {
        var opts = new ServeOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.StartsWith("--") || arg.StartsWith("-"))
            {
                var key = arg.TrimStart('-').ToLowerInvariant();
                var value = i + 1 < args.Length && !args[i + 1].StartsWith("-") ? args[++i] : null;

                switch (key)
                {
                    case "port" or "p": opts.Port = int.Parse(value ?? "8080"); break;
                    case "addr": opts.Addr = value ?? ""; break;
                    case "token": opts.Token = value; break;
                    case "models-dir": opts.ModelsDir = value ?? ""; break;
                    case "datasets-dir": opts.DatasetsDir = value ?? ""; break;
                    case "cache-dir": opts.CacheDir = value ?? ""; break;
                    case "local-dir": opts.LocalDir = value; break;
                    case "auth-user": opts.AuthUser = value; break;
                    case "auth-pass": opts.AuthPass = value; break;
                    case "proxy": opts.Proxy = value; break;
                    case "concurrency": opts.Concurrency = int.Parse(value ?? "8"); break;
                    case "max-active": opts.MaxActive = int.Parse(value ?? "3"); break;
                    case "multipart-threshold": opts.MultipartThreshold = value ?? "32MiB"; break;
                    case "verify": opts.Verify = value ?? "size"; break;
                    case "retries": opts.Retries = int.Parse(value ?? "4"); break;
                    case "endpoint": opts.Endpoint = value; break;
                }
            }
        }
        return opts;
    }

    private class ServeOptions
    {
        public string Addr { get; set; } = "0.0.0.0";
        public int Port { get; set; } = 8080;
        public string? Token { get; set; }
        public string ModelsDir { get; set; } = "./Models";
        public string DatasetsDir { get; set; } = "./Datasets";
        public string? CacheDir { get; set; }
        public string? LocalDir { get; set; }
        public string? AuthUser { get; set; }
        public string? AuthPass { get; set; }
        public string? Proxy { get; set; }
        public string? Endpoint { get; set; }
        public int Concurrency { get; set; } = 8;
        public int MaxActive { get; set; } = 3;
        public string MultipartThreshold { get; set; } = "32MiB";
        public string Verify { get; set; } = "size";
        public int Retries { get; set; } = 4;
    }

    private static int VersionCommand()
    {
        Console.WriteLine($"hfdownloader-csharp v{Version}");
        Console.WriteLine($"Target: .NET 10.0");
        return 0;
    }

    private static Task<int> HelpCommand(string[] args)
    {
        PrintHelp();
        return Task.FromResult(0);
    }

    private static int UnknownCommand(string command)
    {
        Console.Error.WriteLine($"Unknown command: {command}");
        Console.Error.WriteLine("Run 'hfdownloader help' for usage information");
        return 1;
    }

    private static void ProgressCallback(ProgressEvent e)
    {
        switch (e.Event)
        {
            case "scan_start":
                Console.WriteLine($"Scanning repository...");
                break;
            case "plan":
                Console.WriteLine(e.Message);
                break;
            case "plan_item":
                // Silently accumulate plan items
                break;
            case "file_start":
                Console.WriteLine($"  Downloading: {e.Path}");
                break;
            case "file_progress":
                var pct = e.Total > 0 ? (e.Downloaded * 100.0 / e.Total).ToString("F1") : "?";
                Console.Write($"\r  {e.Path,-50} {e.Downloaded,12}/{e.Total,12} ({pct}%)   ");
                break;
            case "file_done":
                Console.WriteLine($"\r  ✓ {e.Path} - {e.Message}");
                break;
            case "retry":
                Console.WriteLine($"\r  Retry {e.Attempt} for {e.Path}");
                break;
            case "done":
                Console.WriteLine();
                Console.WriteLine(e.Message);
                break;
            case "error":
                Console.Error.WriteLine($"[error] {e.Message}");
                break;
        }
    }

    private static DownloadOptions ParseDownloadOptions(string[] args)
    {
        var opts = new DownloadOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.StartsWith("--") || arg.StartsWith("-"))
            {
                var key = arg.TrimStart('-').ToLowerInvariant();
                var value = i + 1 < args.Length && !args[i + 1].StartsWith("-") ? args[++i] : null;

                switch (key)
                {
                    case "repo" or "r": opts.Repo = value; break;
                    case "revision": opts.Revision = value; break;
                    case "dataset": opts.Dataset = true; break;
                    case "filter": opts.Filters ??= []; AddFilter(opts, value); break;
                    case "exclude": opts.Excludes ??= []; opts.Excludes = opts.Excludes.Append(value ?? "").ToArray(); break;
                    case "exact": opts.Exact = true; break;
                    case "output" or "o": opts.Output = value; break;
                    case "token": opts.Token = value; break;
                    case "endpoint": opts.Endpoint = value; break;
                    case "concurrency": opts.Concurrency = int.Parse(value ?? "8"); break;
                    case "max-downloads": opts.MaxDownloads = int.Parse(value ?? "0"); break;
                    case "retries": opts.Retries = int.Parse(value ?? "4"); break;
                    case "proxy": opts.Proxy = value; break;
                    case "append-filter-subdir": opts.AppendFilterSubdir = true; break;
                }
            }
        }
        return opts;
    }

    private static void AddFilter(DownloadOptions opts, string? value)
    {
        if (opts.Filters == null)
            opts.Filters = [value ?? ""];
        else
            opts.Filters = opts.Filters.Append(value ?? "").ToArray();
    }

    private static string FormatSize(long bytes)
    {
        string[] sizes = { "B", "KB", "MB", "GB", "TB" };
        double val = bytes;
        int i = 0;
        while (val >= 1024 && i < sizes.Length - 1)
        {
            val /= 1024;
            i++;
        }
        return $"{val:F1} {sizes[i]}";
    }

    private class DownloadOptions
    {
        public string? Repo { get; set; }
        public string? Revision { get; set; }
        public bool Dataset { get; set; }
        public string[]? Filters { get; set; }
        public string[]? Excludes { get; set; }
        public bool Exact { get; set; }
        public bool AppendFilterSubdir { get; set; }
        public string? Output { get; set; }
        public string? Token { get; set; }
        public string? Endpoint { get; set; }
        public int Concurrency { get; set; } = 8;
        public int MaxDownloads { get; set; } = 0;
        public int Retries { get; set; } = 4;
        public string? Proxy { get; set; }
    }
}
