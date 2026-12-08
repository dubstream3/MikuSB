using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using MikuSB.Util;

namespace MikuSB.Net;

/// <summary>
///     Manages discovery, on-demand deployment, and 3-thread segmented execution of <c>aria2c</c>
///     for <see cref="GitHubApi.DownloadAsync" />. Falls back cleanly to <see cref="HttpClient" />
///     if the binary cannot be provisioned or fails to launch.
/// </summary>
internal static class Aria2Downloader
{
    public const int DefaultThreads = 3;
    public const string Aria2Version = "1.37.0";

    private const string Aria2Win64ZipUrl =
        $"https://github.com/aria2/aria2/releases/download/release-{Aria2Version}/aria2-{Aria2Version}-win-64bit-build1.zip";

    private const string Aria2Win32ZipUrl =
        $"https://github.com/aria2/aria2/releases/download/release-{Aria2Version}/aria2-{Aria2Version}-win-32bit-build1.zip";

    private static readonly Logger Logger = new("Aria2");
    private static readonly SemaphoreSlim ProvisionGate = new(1, 1);
    private static readonly TimeSpan ProvisionFailureCooldown = TimeSpan.FromMinutes(5);

    private static readonly Regex ProgressLineRegex = new(
        @"\[#[0-9a-fA-F]+\s+([0-9]+(?:\.[0-9]+)?)(B|KiB|MiB|GiB|TiB|KB|MB|GB|TB)/([0-9]+(?:\.[0-9]+)?)(B|KiB|MiB|GiB|TiB|KB|MB|GB|TB)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ErrorCodeLineRegex = new(
        @"errorCode=\d+\s+(.+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static string? _verifiedExecutablePath;
    private static long _lastProvisionFailureTicks;

    public static bool IsEnabled
    {
        get
        {
            var raw = Environment.GetEnvironmentVariable("MIKUSB_ARIA2_ENABLED")?.Trim();
            if (string.IsNullOrEmpty(raw))
                return true;

            return !raw.Equals("0", StringComparison.OrdinalIgnoreCase)
                   && !raw.Equals("false", StringComparison.OrdinalIgnoreCase)
                   && !raw.Equals("no", StringComparison.OrdinalIgnoreCase)
                   && !raw.Equals("off", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static int ResolveThreadCount(int requestedThreads)
    {
        var env = Environment.GetEnvironmentVariable("MIKUSB_ARIA2_THREADS")?.Trim();
        if (int.TryParse(env, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
            return Math.Clamp(parsed, 1, 16);

        var effective = requestedThreads > 0 ? requestedThreads : DefaultThreads;
        return Math.Clamp(effective, 1, 16);
    }

    public static async Task<string?> EnsureExecutableAsync(CancellationToken cancellationToken)
    {
        var cached = Volatile.Read(ref _verifiedExecutablePath);
        if (!string.IsNullOrEmpty(cached) && File.Exists(cached))
            return cached;

        await ProvisionGate.WaitAsync(cancellationToken);
        try
        {
            cached = Volatile.Read(ref _verifiedExecutablePath);
            if (!string.IsNullOrEmpty(cached) && File.Exists(cached))
                return cached;

            foreach (var candidate in EnumerateCandidatePaths())
            {
                var verified = await TryVerifyOrStageExecutableAsync(candidate, cancellationToken);
                if (verified != null)
                {
                    Volatile.Write(ref _verifiedExecutablePath, verified);
                    Logger.Info($"Aria2 ready ({verified}, {ResolveThreadCount(DefaultThreads)} thread(s)).");
                    return verified;
                }
            }

            var lastFailure = Interlocked.Read(ref _lastProvisionFailureTicks);
            if (lastFailure > 0 && Environment.TickCount64 - lastFailure < (long)ProvisionFailureCooldown.TotalMilliseconds)
                return null;

            var provisioned = await TryProvisionExecutableAsync(cancellationToken);
            if (provisioned != null)
            {
                Volatile.Write(ref _verifiedExecutablePath, provisioned);
                Logger.Info($"Aria2 deployed and ready ({provisioned}, {ResolveThreadCount(DefaultThreads)} thread(s)).");
                return provisioned;
            }

            Interlocked.Exchange(ref _lastProvisionFailureTicks, Environment.TickCount64);
            return null;
        }
        finally
        {
            ProvisionGate.Release();
        }
    }

    public static async Task<bool> TryDownloadAsync(
        string executablePath,
        string downloadUrl,
        string destinationPath,
        GitHubDownloadOptions options,
        GitHubApi.ProgressState progress,
        SourceProbe probe,
        string userAgent,
        CancellationToken cancellationToken)
    {
        var host = probe.Host;
        var timeoutSeconds = Math.Max(1, options.TimeoutSeconds);
        var threads = ResolveThreadCount(options.Aria2Threads);

        var fullDestinationPath = Path.GetFullPath(destinationPath);
        var destDir = Path.GetDirectoryName(fullDestinationPath)
                      ?? throw new IOException($"Cannot resolve target directory for '{destinationPath}'.");
        Directory.CreateDirectory(destDir);

        var stagedName = $"{Path.GetFileName(fullDestinationPath)}.{Guid.NewGuid():N}.part";
        var stagedPath = Path.Combine(destDir, stagedName);
        var controlPath = stagedPath + ".aria2";

        var stopwatch = Stopwatch.StartNew();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token);
        using var watchdogStop = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token);

        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = destDir
        };

        startInfo.ArgumentList.Add("--no-conf=true");
        startInfo.ArgumentList.Add("--allow-overwrite=true");
        startInfo.ArgumentList.Add("--auto-file-renaming=false");
        startInfo.ArgumentList.Add("--file-allocation=none");
        startInfo.ArgumentList.Add("--show-console-readout=false");
        startInfo.ArgumentList.Add("--summary-interval=1");
        startInfo.ArgumentList.Add("--console-log-level=notice");
        startInfo.ArgumentList.Add($"--max-connection-per-server={threads}");
        startInfo.ArgumentList.Add($"--split={threads}");
        startInfo.ArgumentList.Add("--min-split-size=1M");
        startInfo.ArgumentList.Add("--max-tries=1");
        startInfo.ArgumentList.Add("--retry-wait=0");
        startInfo.ArgumentList.Add($"--connect-timeout={Math.Max(1, options.HeaderTimeoutSeconds)}");
        startInfo.ArgumentList.Add($"--timeout={Math.Max(5, options.WindowSeconds)}");
        startInfo.ArgumentList.Add($"--user-agent={userAgent}");
        startInfo.ArgumentList.Add($"--stop-with-process={Environment.ProcessId}");
        startInfo.ArgumentList.Add($"--dir={destDir}");
        startInfo.ArgumentList.Add($"--out={stagedName}");
        startInfo.ArgumentList.Add(downloadUrl);

        Process process;
        try
        {
            process = Process.Start(startInfo)
                      ?? throw new IOException("Process.Start returned null for aria2c.");
        }
        catch (Exception ex)
        {
            Logger.Warn($"Could not start aria2c ({executablePath}): {ex.Message}; falling back to HttpClient.");
            InvalidateCacheIfMatches(executablePath);
            return false;
        }

        Task? watchdog = null;
        Task? stdoutTask = null;
        Task? stderrTask = null;
        string? lastErrorLine = null;
        long lastReportedBytes = -1;
        long lastReportedTotal = -1;
        var reportGate = new object();

        void ReportProgressIfChanged(long bytes, long total)
        {
            if (options.OnProgress == null)
                return;
            if (bytes <= 0 && total <= 0)
                return;

            lock (reportGate)
            {
                if (bytes == lastReportedBytes && total == lastReportedTotal)
                    return;
                lastReportedBytes = bytes;
                lastReportedTotal = total;
            }

            options.OnProgress(host, bytes, total);
        }

        void HandleOutputLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return;

            var match = ProgressLineRegex.Match(line);
            if (match.Success
                && TryParseSize(match.Groups[1].Value, match.Groups[2].Value, out var doneBytes)
                && TryParseSize(match.Groups[3].Value, match.Groups[4].Value, out var totalBytes))
            {
                progress.Set(doneBytes, totalBytes);
                ReportProgressIfChanged(progress.Bytes, progress.TotalBytes);
                return;
            }

            var errCodeMatch = ErrorCodeLineRegex.Match(line);
            if (errCodeMatch.Success)
            {
                Volatile.Write(ref lastErrorLine, errCodeMatch.Groups[1].Value.Trim());
                return;
            }

            if (line.Contains("[ERROR]", StringComparison.Ordinal))
                Volatile.Write(ref lastErrorLine, line.Trim());
        }

        using var killRegistration = attemptCts.Token.Register(() => TryKillProcess(process));

        try
        {
            progress.Restart();
            watchdog = GitHubApi.WatchAsync(progress, options, attemptCts, watchdogStop.Token);

            stdoutTask = ReadLinesAsync(process.StandardOutput, HandleOutputLine, CancellationToken.None);
            stderrTask = ReadLinesAsync(process.StandardError, HandleOutputLine, CancellationToken.None);

            await process.WaitForExitAsync(attemptCts.Token);
            await Task.WhenAll(stdoutTask, stderrTask);

            if (process.ExitCode == 0)
            {
                if (!File.Exists(stagedPath))
                    throw new GitHubDownloadException(GitHubDownloadFailure.Empty, host, $"{host} produced no file.");

                var finalLength = new FileInfo(stagedPath).Length;
                if (finalLength == 0)
                    throw new GitHubDownloadException(GitHubDownloadFailure.Empty, host, $"{host} returned an empty body.");

                var finalTotal = Math.Max(progress.TotalBytes, finalLength);
                progress.Set(finalLength, finalTotal);
                ReportProgressIfChanged(finalLength, finalTotal);

                File.Move(stagedPath, fullDestinationPath, overwrite: true);
                probe.Bytes = finalLength;
                probe.TotalBytes = finalTotal;
                probe.Elapsed = stopwatch.Elapsed;
                probe.Succeeded = true;
                return true;
            }

            if (IsBinaryInitFailure(process.ExitCode))
            {
                Logger.Warn($"aria2c exited with binary/OS init error {process.ExitCode}; falling back to HttpClient.");
                InvalidateCacheIfMatches(executablePath);
                return false;
            }

            var detail = Volatile.Read(ref lastErrorLine);
            var failure = MapExitCode(process.ExitCode);
            var message = string.IsNullOrWhiteSpace(detail)
                ? $"{host} aria2c exited with code {process.ExitCode}."
                : $"{host} {detail} (aria2c exit {process.ExitCode})";
            throw new GitHubDownloadException(failure, host, message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryKillProcess(process);
            throw;
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            TryKillProcess(process);
            throw new GitHubDownloadException(GitHubDownloadFailure.TimedOut, host,
                $"{host} did not finish within {timeoutSeconds}s.");
        }
        catch (OperationCanceledException)
        {
            TryKillProcess(process);
            throw new GitHubDownloadException(progress.StallKind, host,
                progress.Stall ?? $"{host} stopped sending data.");
        }
        finally
        {
            watchdogStop.Cancel();
            if (!process.HasExited)
            {
                TryKillProcess(process);
                try
                {
                    process.WaitForExit(2000);
                }
                catch
                {
                    // Best-effort process teardown before removing staged scratch files.
                }
            }

            probe.Bytes = Math.Max(probe.Bytes, progress.Bytes);
            probe.TotalBytes = Math.Max(probe.TotalBytes, progress.TotalBytes);
            probe.Elapsed = stopwatch.Elapsed;

            if (stdoutTask != null)
            {
                try { await stdoutTask; } catch { }
            }

            if (stderrTask != null)
            {
                try { await stderrTask; } catch { }
            }

            if (watchdog != null)
            {
                try { await watchdog; } catch (OperationCanceledException) { }
            }

            process.Dispose();
            CleanupFile(stagedPath);
            CleanupFile(controlPath);
        }
    }

    private static IEnumerable<string> EnumerateCandidatePaths()
    {
        var seen = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var exeName = ExecutableFileName();

        IEnumerable<string?> rawCandidates()
        {
            yield return Environment.GetEnvironmentVariable("MIKUSB_ARIA2_PATH");
            yield return Path.Combine(AppContext.BaseDirectory, "tools", exeName);
            yield return Path.Combine(AppContext.BaseDirectory, "Tools", exeName);
            yield return Path.Combine(AppContext.BaseDirectory, "aria2", exeName);
            yield return Path.Combine(AppContext.BaseDirectory, exeName);
            yield return Path.Combine(GetUserDataToolsDir(), exeName);
            yield return Path.Combine(GetTempToolsDir(), exeName);

            var pathVar = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(pathVar))
            {
                foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    yield return Path.Combine(dir, exeName);
            }
        }

        foreach (var raw in rawCandidates())
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            string full;
            try
            {
                full = Path.GetFullPath(raw.Trim().Trim('"'));
            }
            catch
            {
                continue;
            }

            if (seen.Add(full) && File.Exists(full))
                yield return full;
        }
    }

    private static async Task<string?> TryVerifyOrStageExecutableAsync(string candidate, CancellationToken cancellationToken)
    {
        if (await TryVerifyVersionAsync(candidate, cancellationToken))
            return candidate;

        // Some restricted/sandboxed workspace folders deny process execution (0xC0000142) even when
        // the binary is readable. Staging a copy into user-local or temp tools unblocks execution.
        var exeName = Path.GetFileName(candidate);
        foreach (var dir in new[] { GetUserDataToolsDir(), GetTempToolsDir() })
        {
            var staged = Path.Combine(dir, exeName);
            if (string.Equals(Path.GetFullPath(staged), Path.GetFullPath(candidate),
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                continue;

            try
            {
                Directory.CreateDirectory(dir);
                File.Copy(candidate, staged, overwrite: true);
                if (await TryVerifyVersionAsync(staged, cancellationToken))
                    return staged;
            }
            catch
            {
                // Try the next writable staging directory.
            }
        }

        return null;
    }

    private static async Task<string?> TryProvisionExecutableAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        var url = RuntimeInformation.ProcessArchitecture == Architecture.X86
            ? Aria2Win32ZipUrl
            : Aria2Win64ZipUrl;

        var scratchDir = Path.Combine(Path.GetTempPath(), "MikuSB", "aria2-setup-" + Guid.NewGuid().ToString("N")[..12]);
        try
        {
            Directory.CreateDirectory(scratchDir);
            var zipPath = Path.Combine(scratchDir, "aria2.zip");

            Logger.Info($"Deploying aria2 ({Aria2Version}) for 3-thread downloads...");
            await GitHubApi.DownloadAsync(url, zipPath, new GitHubDownloadOptions
            {
                TimeoutSeconds = 90,
                UseAria2 = false,
                OnAttempt = (host, isMirror, index, total) => Logger.Debug(
                    isMirror
                        ? $"aria2 deploy: trying mirror {host} ({index}/{Math.Max(1, total - 1)})."
                        : $"aria2 deploy: trying {host} (direct)."),
                OnAttemptFailed = (host, reason) => Logger.Debug($"aria2 deploy from {host} failed: {reason}")
            }, cancellationToken: cancellationToken);

            var extractedExe = Path.Combine(scratchDir, "aria2c.exe");
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                var entry = archive.Entries.FirstOrDefault(e =>
                    string.Equals(e.Name, "aria2c.exe", StringComparison.OrdinalIgnoreCase));
                if (entry == null)
                {
                    Logger.Warn("Downloaded aria2 archive did not contain aria2c.exe.");
                    return null;
                }

                entry.ExtractToFile(extractedExe, overwrite: true);
            }

            foreach (var targetDir in new[]
                     {
                         Path.Combine(AppContext.BaseDirectory, "tools"),
                         GetUserDataToolsDir(),
                         GetTempToolsDir()
                     })
            {
                var destExe = Path.Combine(targetDir, "aria2c.exe");
                try
                {
                    Directory.CreateDirectory(targetDir);
                    File.Copy(extractedExe, destExe, overwrite: true);
                    if (await TryVerifyVersionAsync(destExe, cancellationToken))
                        return destExe;
                }
                catch
                {
                    // Fall through to next writable/executable target directory.
                }
            }

            Logger.Warn("aria2c.exe was extracted, but could not be executed in any candidate directory.");
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Warn($"Could not auto-deploy aria2 ({ex.Message}); continuing with built-in HttpClient.");
            return null;
        }
        finally
        {
            try
            {
                if (Directory.Exists(scratchDir))
                    Directory.Delete(scratchDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failure.
            }
        }
    }

    private static async Task<bool> TryVerifyVersionAsync(string executablePath, CancellationToken cancellationToken)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = "--version",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (process == null)
                return false;

            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            probeCts.CancelAfter(TimeSpan.FromSeconds(5));

            var outputTask = process.StandardOutput.ReadToEndAsync(probeCts.Token);
            var errorTask = process.StandardError.ReadToEndAsync(probeCts.Token);
            await process.WaitForExitAsync(probeCts.Token);
            var output = await outputTask;
            _ = await errorTask;

            return process.ExitCode == 0 && output.Contains("aria2", StringComparison.OrdinalIgnoreCase);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private static async Task ReadLinesAsync(StreamReader reader, Action<string?> onLine, CancellationToken cancellationToken)
    {
        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line == null)
                break;

            onLine(line);
        }
    }

    private static bool TryParseSize(string numberText, string unitText, out long bytes)
    {
        bytes = 0;
        if (!double.TryParse(numberText, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < 0)
            return false;

        var multiplier = unitText switch
        {
            "B" => 1d,
            "KiB" or "KB" => 1024d,
            "MiB" or "MB" => 1024d * 1024d,
            "GiB" or "GB" => 1024d * 1024d * 1024d,
            "TiB" or "TB" => 1024d * 1024d * 1024d * 1024d,
            _ => 0d
        };
        if (multiplier <= 0d)
            return false;

        var scaled = value * multiplier;
        bytes = scaled >= long.MaxValue ? long.MaxValue : (long)Math.Round(scaled);
        return true;
    }

    private static GitHubDownloadFailure MapExitCode(int exitCode) => exitCode switch
    {
        2 => GitHubDownloadFailure.TimedOut,
        3 or 4 or 22 or 24 or 29 => GitHubDownloadFailure.Http,
        5 => GitHubDownloadFailure.Stalled,
        _ => GitHubDownloadFailure.Other
    };

    private static bool IsBinaryInitFailure(int exitCode) => exitCode is
        -1073741502 or // 0xC0000142 STATUS_DLL_INIT_FAILED
        -1073741515 or // 0xC0000135 STATUS_DLL_NOT_FOUND
        -1073741701 or // 0xC000007B STATUS_INVALID_IMAGE_FORMAT
        -1073741790;   // 0xC0000022 STATUS_ACCESS_DENIED

    private static void InvalidateCacheIfMatches(string executablePath)
    {
        var current = Volatile.Read(ref _verifiedExecutablePath);
        if (string.Equals(current, executablePath, StringComparison.Ordinal))
            Interlocked.CompareExchange(ref _verifiedExecutablePath, null, current);
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Process already exited or cannot be signaled.
        }
    }

    private static void CleanupFile(string path)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
                return;
            }
            catch
            {
                if (attempt == 0)
                    Thread.Sleep(40);
            }
        }
    }

    private static string ExecutableFileName() =>
        OperatingSystem.IsWindows() ? "aria2c.exe" : "aria2c";

    private static string GetUserDataToolsDir()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
            return Path.Combine(localAppData, "MikuSB", "Tools");

        return GetTempToolsDir();
    }

    private static string GetTempToolsDir() =>
        Path.Combine(Path.GetTempPath(), "MikuSB", "Tools");
}
