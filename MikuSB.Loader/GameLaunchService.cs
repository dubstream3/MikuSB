using System.Collections;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using MikuSB.Util;

namespace MikuSB.Loader;

public static class GameLaunchService
{
    internal static readonly Logger Logger = new("GameLaunch");

    public static int Launch(params string[] extraGameArguments)
    {
        ConfigManager.LoadConfig();
        EnsureInGameConsoleOptional();
        PatchDownloadService.EnsureAllPresent();
        var (arguments, useHiddenDesktop) = SplitHiddenDesktopFlag(extraGameArguments);
        var options = LaunchOptions.FromConfig(arguments, useHiddenDesktop: useHiddenDesktop);
        return Launch(options, true);
    }

    /// <summary>
    ///     Starts the client without loading the patch DLLs. Channels that are redirected through
    ///     hosts records do not need an injected patch, and this path must not download one either.
    /// </summary>
    public static int LaunchWithoutPatch(params string[] extraGameArguments)
    {
        ConfigManager.LoadConfig();
        EnsureInGameConsoleOptional();

        var (arguments, useHiddenDesktop) = SplitHiddenDesktopFlag(extraGameArguments);
        var options = LaunchOptions.FromConfig(arguments, useHiddenDesktop: useHiddenDesktop);
        return Launch(options, false);
    }

    /// <summary>
    ///     The in-game console is an optional extra. GitHub answers 403 to every caller that already used
    ///     up the 60/h unauthenticated quota, and 8 of the 10 mirrors refuse the release API, so when none
    ///     of them answers the game still has to start - the downloader's exception used to abort the whole
    ///     launch and read as "the client is broken".
    /// </summary>
    private static void EnsureInGameConsoleOptional()
    {
        if (!ConfigManager.Config.Loader.EnableInGameConsole
            || !ConfigManager.Config.Loader.AutoUpdateInGameConsole)
        {
            return;
        }

        try
        {
            InGameConsoleDownloadService.EnsurePresent();
        }
        catch (Exception exception)
        {
            Logger.Warn($"In-game console unavailable this launch: {exception.Message}");
        }
    }

    public static int Launch(LaunchOptions options)
    {
        return Launch(options, true);
    }

    /// <summary>
    ///     Starts the client with the specific-channel (CN) build of the patch DLL injected, instead of pointing
    ///     the SDK domains at this machine through hosts. Only that DLL is injected: the configured patch list is
    ///     replaced, because the global and the CN build hook the same functions with different domain tables and
    ///     loading both would leave whichever ran last deciding where the client connects.
    /// </summary>
    public static int LaunchCnWithPatch(params string[] extraGameArguments)
    {
        ConfigManager.LoadConfig();
        var config = ConfigManager.Config;
        if (config.Loader.EnableInGameConsole && config.Loader.AutoUpdateInGameConsole)
        {
            InGameConsoleDownloadService.EnsurePresent();
        }

        // The CN build is a release asset like the global one, so a fresh install fetches it here instead of
        // asking the operator to copy a file the server could download itself.
        PatchDownloadService.EnsureCnPatchPresent();

        var cnPatchPaths = ResolvePatchPaths([config.Loader.CnPatchPath]);
        var expected = Path.Combine(AppContext.BaseDirectory, config.Loader.CnPatchPath);
        if (cnPatchPaths.Count == 0 || !File.Exists(cnPatchPaths[0]))
        {
            throw new FileNotFoundException(
                $"CN patch DLL is missing and could not be downloaded: {expected}. / " +
                $"国服补丁 DLL 缺失且自动下载失败：{expected}。请检查网络后重试。",
                expected);
        }

        var patchPaths = new List<string>(cnPatchPaths);
        if (config.Loader.EnableInGameConsole)
        {
            patchPaths.AddRange(ResolvePatchPaths([config.Loader.InGameConsoleLoaderPath])
                .Where(File.Exists));
        }

        var (arguments, useHiddenDesktop) = SplitHiddenDesktopFlag(extraGameArguments);
        var options = LaunchOptions.FromConfig(arguments, patchPaths, useHiddenDesktop);
        return Launch(options, true);
    }

    public static int Launch(LaunchOptions options, bool injectPatch)
    {
        var startupInfo = new STARTUPINFOW
        {
            cb = Marshal.SizeOf<STARTUPINFOW>()
        };
        if (options.UseHiddenDesktop)
        {
            // Opt-in only: --hidden-desktop (or LaunchOptions.UseHiddenDesktop) runs the child
            // on a private WinSta0 desktop so the operator's desktop never sees the window.
            // The desktop stays alive for the whole process lifetime; closing the parent
            // handle early can invalidate it. Default launches stay on the input desktop.
            startupInfo.lpDesktop = HiddenDesktop.Name;
            HiddenDesktop.Ensure();
        }

        var commandLine = BuildCommandLine(options.GamePath, options.GameArguments);
        var workingDirectory = options.WorkingDirectory ?? Path.GetDirectoryName(options.GamePath)
            ?? throw new InvalidOperationException("Unable to determine working directory.");

        var environment = BuildEnvironmentBlock(ResolveChildEnvironment(options.EnvironmentVariables, injectPatch));
        try
        {
            if (!CreateProcessW(
                    lpApplicationName: options.GamePath,
                    lpCommandLine: commandLine,
                    lpProcessAttributes: IntPtr.Zero,
                    lpThreadAttributes: IntPtr.Zero,
                    bInheritHandles: false,
                    dwCreationFlags: (injectPatch ? CreationFlags.CREATE_SUSPENDED : 0) |
                                     CreationFlags.CREATE_UNICODE_ENVIRONMENT,
                    lpEnvironment: environment,
                    lpCurrentDirectory: workingDirectory,
                    lpStartupInfo: ref startupInfo,
                    lpProcessInformation: out var processInfo))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to create game process.");
            }

            try
            {
                if (injectPatch)
                {
                    foreach (var patchPath in options.PatchPaths)
                        InjectDll(processInfo.hProcess, patchPath);

                    if (ResumeThread(processInfo.hThread) == uint.MaxValue)
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to resume game process.");
                }

                return processInfo.dwProcessId;
            }
            finally
            {
                CloseHandle(processInfo.hThread);
                CloseHandle(processInfo.hProcess);
            }
        }
        finally
        {
            if (environment != IntPtr.Zero)
                Marshal.FreeHGlobal(environment);
        }
    }

    /// <summary>
    /// Resolves patch paths written the way the config writes them (relative to the server folder). Lives here
    /// as well as on <see cref="LaunchOptions" /> because <see cref="LaunchCnWithPatch" /> has to check the CN
    /// DLL exists before it hands the list over.
    /// </summary>
    private static List<string> ResolvePatchPaths(IEnumerable<string>? values)
    {
        var baseDirectory = AppContext.BaseDirectory;
        return (values ?? [])
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => Path.IsPathRooted(value)
                ? value
                : Path.GetFullPath(Path.Combine(baseDirectory, value)))
            .ToList();
    }

    private static void InjectDll(IntPtr processHandle, string dllPath)    {
        var dllBytes = Encoding.Unicode.GetBytes(dllPath + '\0');
        var remoteBuffer = VirtualAllocEx(
            processHandle,
            IntPtr.Zero,
            (nuint)dllBytes.Length,
            AllocationType.Commit | AllocationType.Reserve,
            MemoryProtection.ReadWrite);

        if (remoteBuffer == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "VirtualAllocEx failed.");

        try
        {
            if (!WriteProcessMemory(processHandle, remoteBuffer, dllBytes, dllBytes.Length, out var written) ||
                written.ToInt64() != dllBytes.Length)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WriteProcessMemory failed.");
            }

            var kernel32 = GetModuleHandleW("kernel32.dll");
            if (kernel32 == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GetModuleHandleW(kernel32.dll) failed.");

            var loadLibrary = GetProcAddress(kernel32, "LoadLibraryW");
            if (loadLibrary == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GetProcAddress(LoadLibraryW) failed.");

            var remoteThread = CreateRemoteThread(
                processHandle,
                IntPtr.Zero,
                0,
                loadLibrary,
                remoteBuffer,
                0,
                out _);

            if (remoteThread == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateRemoteThread failed.");

            try
            {
                var waitResult = WaitForSingleObject(remoteThread, 10_000);
                if (waitResult != 0)
                    throw new Win32Exception($"Remote LoadLibraryW timed out or failed: {waitResult}");
            }
            finally
            {
                CloseHandle(remoteThread);
            }
        }
        finally
        {
            VirtualFreeEx(processHandle, remoteBuffer, 0, FreeType.Release);
        }
    }

    private static string BuildCommandLine(string exePath, IReadOnlyList<string> gameArgs)
    {
        var parts = new List<string> { Quote(exePath) };
        parts.AddRange(gameArgs.Select(Quote));
        return string.Join(' ', parts);
    }

    /// <summary>
    ///     Every proxy variable a child process may read, in both spellings: libcurl and the Windows CRT
    ///     accept either case, and the SDK ships libcurl.
    /// </summary>
    private static readonly string[] ProxyEnvironmentVariables =
    [
        "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY",
        "http_proxy", "https_proxy", "all_proxy", "no_proxy"
    ];

    /// <summary>
    ///     Owns the proxy environment of the game process instead of letting it inherit whatever the launcher
    ///     was started with. The patch redirects the SDK domains by hooking getaddrinfo/connect, and any proxy
    ///     defeats that hook: the proxy resolves the hostname on its own side (socks5h) or at least connects on
    ///     behalf of the client, so the request never reaches this machine, and when the proxy is not running
    ///     the client simply reports "Request [/getGameConfig] fail: code = -2" and shows "Get login config
    ///     fail". That happens whenever a host shell exports HTTP_PROXY/HTTPS_PROXY=http://127.0.0.1:<port>:
    ///     the launcher passes it on, and every SDK call leaves through the proxy before the patch can
    ///     redirect it. A patch-less launch is the one case that still wants a proxy, because then nothing
    ///     redirects the domains and the official SDK is the only answer.
    /// </summary>
    private static Dictionary<string, string> ResolveChildEnvironment(
        IReadOnlyDictionary<string, string> configured, bool injectPatch)
    {
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in configured)
            variables[pair.Key] = pair.Value;

        foreach (var name in ProxyEnvironmentVariables)
            variables[name] = string.Empty;

        var config = ConfigManager.Config;
        var cnRegion = string.Equals(config.Loader.Region, "cn", StringComparison.OrdinalIgnoreCase);
        if (!cnRegion && config.Loader.SetAllProxy && config.Proxy.Enabled)
        {
            // The global line is served through this machine's own SOCKS listener (Proxy/ProxyServer.cs): it
            // rewrites the SDK hosts to 127.0.0.1 and keeps one port map (893 -> 31443, everything else as
            // is), which is what makes the international client's config and login requests land on the local
            // SDK server. socks5h resolves the name on the proxy side, and here that is exactly right - the
            // proxy is ours. An operator's own HTTP proxy is a different story and is why everything is
            // cleared above: it would forward the real name to the official service instead.
            variables.Remove("NO_PROXY");
            variables["ALL_PROXY"] = $"socks5h://127.0.0.1:{config.Proxy.Port}";
            Logger.Info($"Child ALL_PROXY set to socks5h://127.0.0.1:{config.Proxy.Port}" +
                        (injectPatch ? " (patch injected for the game server redirect)." : "."));
        }
        else
        {
            // CN, or ALL_PROXY turned off: hosts entries / the injected DLL do the redirect, and a proxy
            // would undo them (see the comment on ProxyEnvironmentVariables).
            Logger.Info("Child proxy environment cleared: the redirect is done by hosts or the injected patch.");
        }

        return variables;
    }

    private static IntPtr BuildEnvironmentBlock(IReadOnlyDictionary<string, string> variables)
    {
        if (variables.Count == 0)
            return IntPtr.Zero;

        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            merged[(string)entry.Key] = entry.Value?.ToString() ?? string.Empty;

        foreach (var pair in variables)
            merged[pair.Key] = pair.Value;

        var payload = string.Join('\0', merged.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Select(x => $"{x.Key}={x.Value}")) + "\0\0";

        return Marshal.StringToHGlobalUni(payload);
    }

    private static string Quote(string value)
    {
        if (value.Length == 0)
            return "\"\"";

        if (!value.Any(char.IsWhiteSpace) && !value.Contains('"'))
            return value;

        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    [Flags]
    private enum CreationFlags : uint
    {
        CREATE_SUSPENDED = 0x00000004,
        CREATE_UNICODE_ENVIRONMENT = 0x00000400
    }

    [Flags]
    private enum AllocationType : uint
    {
        Commit = 0x1000,
        Reserve = 0x2000
    }

    [Flags]
    private enum MemoryProtection : uint
    {
        ReadWrite = 0x04
    }

    [Flags]
    private enum FreeType : uint
    {
        Release = 0x8000
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFOW
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    /// <summary>
    ///     A private desktop under the current window station (WinSta0). The game is created
    ///     with <c>STARTUPINFO.lpDesktop</c> pointing here, so its top-level windows are never
    ///     part of the visible desktop: no taskbar button, no focus theft, no flashing.
    /// </summary>
    private static class HiddenDesktop
    {
        private static readonly object Sync = new();
        private static IntPtr _handle;
        private static string? _name;

        public static string Name
        {
            get
            {
                if (_name is null)
                {
                    // A per-launcher name avoids colliding with a desktop left behind by an
                    // earlier loader process whose child is still alive.
                    _name = $"WinSta0\\MikuSB_QA_{Environment.ProcessId}";
                }

                return _name;
            }
        }

        public static void Ensure()
        {
            if (_handle != IntPtr.Zero)
                return;

            lock (Sync)
            {
                if (_handle != IntPtr.Zero)
                    return;

                _handle = CreateDesktopW(
                    $"MikuSB_QA_{Environment.ProcessId}",
                    IntPtr.Zero,
                    IntPtr.Zero,
                    0,
                    DesktopAccess.GenericAll,
                    IntPtr.Zero);

                if (_handle == IntPtr.Zero)
                {
                    var error = Marshal.GetLastWin32Error();
                    throw new Win32Exception(error,
                        $"CreateDesktopW failed (error {error}); refusing to launch the game on the visible desktop.");
                }

                Logger.Info($"Created hidden desktop {Name} (handle=0x{_handle.ToInt64():X}).");
            }
        }
    }

    [Flags]
    private enum DesktopAccess : uint
    {
        GenericAll = 0x10000000
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(
        string? lpApplicationName,
        string lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        bool bInheritHandles,
        CreationFlags dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFOW lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktopW(
        string lpszDesktop,
        IntPtr lpszDevice,
        IntPtr pDevmode,
        int dwFlags,
        DesktopAccess dwDesiredAccess,
        IntPtr lpsa);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(
        IntPtr hProcess,
        IntPtr lpAddress,
        nuint dwSize,
        AllocationType flAllocationType,
        MemoryProtection flProtect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(
        IntPtr hProcess,
        IntPtr lpAddress,
        nuint dwSize,
        FreeType dwFreeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(
        IntPtr hProcess,
        IntPtr lpBaseAddress,
        byte[] lpBuffer,
        int nSize,
        out IntPtr lpNumberOfBytesWritten);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandleW(string lpModuleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string lpProcName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateRemoteThread(
        IntPtr hProcess,
        IntPtr lpThreadAttributes,
        nuint dwStackSize,
        IntPtr lpStartAddress,
        IntPtr lpParameter,
        uint dwCreationFlags,
        out int lpThreadId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr hThread);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private static (string[] Arguments, bool UseHiddenDesktop) SplitHiddenDesktopFlag(
        IEnumerable<string>? extraGameArguments)
    {
        var arguments = new List<string>();
        var useHiddenDesktop = false;
        foreach (var argument in extraGameArguments ?? [])
        {
            if (string.Equals(argument, "--hidden-desktop", StringComparison.OrdinalIgnoreCase)
                || string.Equals(argument, "-hidden-desktop", StringComparison.OrdinalIgnoreCase))
            {
                useHiddenDesktop = true;
                continue;
            }
            arguments.Add(argument);
        }
        return (arguments.ToArray(), useHiddenDesktop);
    }
}

public sealed class LaunchOptions
{
    public required string GamePath { get; init; }
    public required IReadOnlyList<string> PatchPaths { get; init; }
    public string? WorkingDirectory { get; init; }
    public required IReadOnlyList<string> GameArguments { get; init; }
    public required IReadOnlyDictionary<string, string> EnvironmentVariables { get; init; }
    /// <summary>Run the client on a private WinSta0 desktop (opt-in, e.g. --hidden-desktop).</summary>
    public bool UseHiddenDesktop { get; init; }

    /// <param name="extraGameArguments">Arguments appended to the configured ones (command line, panel button).</param>
    /// <param name="patchPathsOverride">
    ///     When set, these paths are injected instead of <c>Loader.PatchPaths</c>. The CN DLL mode uses it so the
    ///     global patch list (and the in-game console loader that normally rides along with it) is not also loaded.
    /// </param>
    public static LaunchOptions FromConfig(IEnumerable<string>? extraGameArguments = null,
        IReadOnlyList<string>? patchPathsOverride = null, bool useHiddenDesktop = false)
    {
        var config = ConfigManager.Config;
        var serverBaseDirectory = AppContext.BaseDirectory;
        var gamePath = ResolvePath(config.Loader.GamePath, AppContext.BaseDirectory);
        List<string> patchPaths;
        if (patchPathsOverride is { Count: > 0 })
        {
            patchPaths = ResolvePatchPaths(patchPathsOverride, serverBaseDirectory);
        }
        else
        {
            var configuredPatchPaths = (config.Loader.PatchPaths ?? []).ToList();
            if (config.Loader.EnableInGameConsole
                && !configuredPatchPaths.Contains(config.Loader.InGameConsoleLoaderPath, StringComparer.OrdinalIgnoreCase))
            {
                // Only join the injection list when the download actually produced the loader: adding a
                // missing file here turned "the optional console could not be fetched" into
                // "Patch DLL not found.", which reads like the patch itself is broken.
                var consoleLoaderPath = ResolvePath(config.Loader.InGameConsoleLoaderPath, serverBaseDirectory);
                if (File.Exists(consoleLoaderPath))
                {
                    configuredPatchPaths.Add(config.Loader.InGameConsoleLoaderPath);
                }
                else
                {
                    GameLaunchService.Logger.Warn(
                        $"In-game console loader is not installed ({consoleLoaderPath}); launching without it.");
                }
            }

            patchPaths = ResolvePatchPaths(configuredPatchPaths, serverBaseDirectory);
        }

        var gameArgs = new List<string>(config.Loader.Arguments ?? []);
        if (extraGameArguments is not null)
            gameArgs.AddRange(extraGameArguments.Where(x => !string.IsNullOrWhiteSpace(x)));

        // The setup wizard stores the region and the matching launch arguments together, so a config that went
        // through it is already consistent. Ones that did not - a config copied between a CN and a global
        // install, a hand-edited argument list, an old default - are corrected here: the region is the
        // operator's answer to "which client is this", so it wins over whatever channel flag is lying around.
        gameArgs = NormalizeChannelArguments(gameArgs, config.Loader.Region);

        // The client has to be told which channel it is logging into, and that is exactly the answer the setup
        // wizard collects. A config that never went through the wizard therefore has no honest way to launch:
        // starting the client with a guessed channel only moves the failure into the login screen.
        if (!gameArgs.Any(arg => arg.Contains("channelid", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                "Loader.Arguments 里没有渠道参数（-channelid / -ChannelID）：请先在管理面板完成初始化，或启动时显式传入。 / " +
                "Loader.Arguments has no channel argument: finish the setup wizard first, or pass one explicitly.");
        }

        gameArgs = EnsureUserDirArgument(gameArgs, serverBaseDirectory);
        PersistResolvedArgumentsIfChanged(config, gameArgs);

        // Proxy variables are owned by Launch, not by this method: with the patch injected they must all be
        // cleared (see ResolveChildEnvironment), and only a patch-less launch is allowed to hand the client
        // ALL_PROXY. Deciding here would mean deciding before it is known whether a patch loads.
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(gamePath))
            throw new InvalidOperationException("Loader.GamePath is not configured.");
        if (!File.Exists(gamePath))
            throw new FileNotFoundException("Game executable not found.", gamePath);
        if (patchPaths.Count == 0)
            throw new InvalidOperationException("At least one patch path is required.");

        foreach (var patchPath in patchPaths)
        {
            if (!File.Exists(patchPath))
                throw new FileNotFoundException("Patch DLL not found.", patchPath);
        }

        var workingDirectory = Path.GetDirectoryName(gamePath);
        if (string.IsNullOrWhiteSpace(workingDirectory) || !Directory.Exists(workingDirectory))
            throw new DirectoryNotFoundException($"Working directory not found: {workingDirectory}");

        return new LaunchOptions
        {
            GamePath = Path.GetFullPath(gamePath),
            PatchPaths = patchPaths,
            WorkingDirectory = Path.GetFullPath(workingDirectory),
            GameArguments = gameArgs,
            EnvironmentVariables = env,
            UseHiddenDesktop = useHiddenDesktop
        };
    }

    /// <summary>
    ///     Collapses the channel arguments into the single one <c>Loader.Region</c> implies, leaving every
    ///     other argument alone. Handing the client two contradicting flags (one from the config, one passed
    ///     on the command line) is worse than either answer, so they are merged rather than appended. With no
    ///     region chosen the operator's own flag stays - that state has to keep failing loudly further down
    ///     instead of quietly picking a channel for the player.
    /// </summary>
    private static List<string> NormalizeChannelArguments(List<string> gameArgs, string? region)
    {
        var target = region?.Trim().ToLowerInvariant() switch
        {
            "cn" => "-ChannelID=jinshan",
            "global" => "-channelid=seasun",
            _ => null
        };

        var channelIndices = new List<int>();
        for (var i = 0; i < gameArgs.Count; i++)
        {
            if (gameArgs[i].Contains("channelid", StringComparison.OrdinalIgnoreCase))
            {
                channelIndices.Add(i);
            }
        }

        if (target is null)
        {
            if (channelIndices.Count <= 1)
            {
                return gameArgs;
            }

            target = gameArgs[channelIndices[^1]];
            GameLaunchService.Logger.Warn(
                $"Loader.Arguments has {channelIndices.Count} channel arguments and no Loader.Region; keeping the last one ({target}).");
        }
        else if (channelIndices.Count == 1
                 && string.Equals(gameArgs[channelIndices[0]], target, StringComparison.OrdinalIgnoreCase))
        {
            return gameArgs;
        }
        else if (channelIndices.Count > 0)
        {
            GameLaunchService.Logger.Warn(
                $"Loader.Region is {region}; replacing {string.Join(", ", channelIndices.Select(i => gameArgs[i]))} with {target}.");
        }
        else
        {
            GameLaunchService.Logger.Info($"Loader.Region is {region}; adding the channel argument {target}.");
        }

        var corrected = new List<string>(gameArgs.Count);
        var placed = false;
        for (var i = 0; i < gameArgs.Count; i++)
        {
            if (!channelIndices.Contains(i))
            {
                corrected.Add(gameArgs[i]);
                continue;
            }

            if (!placed)
            {
                corrected.Add(target);
                placed = true;
            }
        }

        if (!placed)
        {
            corrected.Add(target);
        }

        return corrected;
    }

    private static List<string> EnsureUserDirArgument(List<string> gameArgs, string baseDirectory)
    {
        // Verified 2026-10-05: Game.exe hangs inside GameBase.dll early init (44 MB, 54 modules,
        // no UE4 modules, no window, no log, exits after ~2.5 min) whenever -userdir points at a
        // path other than the game's own root. The official launcher passes
        // -userdir="<GameDir>" (see the working Game.log "LogInit: Command Line:").
        // An explicitly configured -userdir therefore wins; only add a fallback when it is absent.
        var existingIndex = gameArgs.FindIndex(x => x.StartsWith("-userdir=", StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
            return gameArgs;

        var userDataDirectory = Path.GetFullPath(Path.Combine(baseDirectory, "Client_User_Data"));
        Directory.CreateDirectory(userDataDirectory);
        gameArgs.Add($"-userdir={userDataDirectory}");

        return gameArgs;
    }

    private static void PersistResolvedArgumentsIfChanged(Configuration.ConfigContainer config, List<string> gameArgs)
    {
        var currentArgs = config.Loader.Arguments ?? [];
        if (currentArgs.SequenceEqual(gameArgs, StringComparer.Ordinal))
            return;

        config.Loader.Arguments = gameArgs.ToArray();
        ConfigManager.SaveConfig();
    }

    private static string? ResolvePath(string? value, string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return Path.IsPathRooted(value)
            ? value
            : Path.GetFullPath(Path.Combine(baseDirectory, value));
    }

    private static List<string> ResolvePatchPaths(IEnumerable<string>? values, string baseDirectory)
    {
        var result = new List<string>();
        if (values is null)
            return result;

        foreach (var value in values)
        {
            var resolved = ResolvePath(value, baseDirectory);
            if (!string.IsNullOrWhiteSpace(resolved))
                result.Add(resolved);
        }

        return result;
    }
}
