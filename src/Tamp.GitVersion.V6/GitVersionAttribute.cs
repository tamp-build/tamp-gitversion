using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Tamp.GitVersion.V6;

/// <summary>
/// Value-injection attribute that populates a <see cref="GitVersionInfo"/>-typed
/// build-class member by invoking the GitVersion 6.x CLI at bind time.
/// </summary>
/// <remarks>
/// <para>
/// Adopter idiom (canonical):
/// </para>
/// <code>
/// class Build : TampBuild
/// {
///     [GitVersion] readonly GitVersionInfo Version = null!;
///
///     Target Image => _ => _.Executes(() =>
///         Docker.Build(s => s.SetTag($"myapp:{Version.SemVer}-{Version.ShortSha}")));
/// }
/// </code>
/// <para>
/// Resolution order for the GitVersion executable:
/// </para>
/// <list type="number">
///   <item>Explicit <see cref="Executable"/> property if set on the attribute.</item>
///   <item><c>dotnet-gitversion</c> on PATH (the canonical <c>dotnet tool install -g GitVersion.Tool --version "6.*"</c> install).</item>
///   <item><c>gitversion</c> on PATH (the legacy / Chocolatey install).</item>
/// </list>
/// <para>
/// The tool must be GitVersion 6.x. GitVersion 7 takes different arguments and
/// gives some output variables a different meaning, so it is refused with an error
/// that says so. An install without <c>--version</c> gets GitVersion 7 or later.
/// </para>
/// <para>
/// Runs <c>gitversion /output json /nofetch</c> against <see cref="WorkingDirectory"/>
/// (or the build's <c>RootDirectory</c> if unset). Captures stdout, parses as JSON,
/// populates the typed <see cref="GitVersionInfo"/>. Failures throw
/// <see cref="InvalidOperationException"/> — caught by <c>ParameterBinder</c>'s
/// list-mode tolerance (HoldFast friction #20) so <c>tamp --list</c> still works
/// when GitVersion isn't yet installed.
/// </para>
/// <para>
/// HoldFast canary friction #17 (2026-05-13). Adopters expected this attribute
/// parallel to <see cref="SolutionAttribute"/> / <see cref="GitRepositoryAttribute"/>;
/// it didn't exist. This adds the missing surface so the most common adoption
/// case (image tag = SemVer from git history) becomes a single declaration.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class GitVersionAttribute : ValueInjectionAttribute
{
    /// <summary>The install command for the GitVersion major this package supports.</summary>
    internal const string InstallCommand = "dotnet tool install -g GitVersion.Tool --version \"6.*\"";

    private const string UnsupportedMajorAdvice =
        "Tamp.GitVersion.V6 supports GitVersion 6.x only. Install it with " +
        "`" + InstallCommand + "` (run `dotnet tool uninstall -g GitVersion.Tool` first if a newer one is installed), " +
        "or set the [GitVersion(Executable = \"...\")] property to point at a 6.x tool.";

    /// <summary>
    /// Override the GitVersion executable name. Default is autoprobe:
    /// <c>dotnet-gitversion</c> then <c>gitversion</c>.
    /// </summary>
    public string? Executable { get; init; }

    /// <summary>
    /// Working directory to run <c>gitversion</c> in. Default is the current
    /// working directory at bind time.
    /// </summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// When <c>true</c> (default), passes <c>/nofetch</c> to avoid hitting the
    /// network. Set <c>false</c> if your build genuinely needs GitVersion to
    /// fetch tags from the remote (rare; usually a CI checkout already has them).
    /// </summary>
    public bool NoFetch { get; init; } = true;

    /// <summary>
    /// Timeout for the GitVersion invocation. Default 30 seconds — enough for
    /// even a large repo on a slow CI runner.
    /// </summary>
    public int TimeoutSeconds { get; init; } = 30;

    public override object? GetValue(System.Reflection.MemberInfo member, Type targetType)
    {
        if (targetType != typeof(GitVersionInfo))
            throw new InvalidOperationException(
                $"[GitVersion] member '{member.Name}' must be typed as {nameof(GitVersionInfo)}; got {targetType.Name}.");

        var executable = ResolveExecutable();
        var workingDir = WorkingDirectory ?? Environment.CurrentDirectory;

        var args = new List<string> { "/output", "json" };
        if (NoFetch) args.Add("/nofetch");

        var psi = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);

        using var proc = Start(psi);

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        proc.OutputDataReceived += (_, e) => { if (e.Data is not null) stdout.AppendLine(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderr.AppendLine(e.Data); };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        if (!proc.WaitForExit(TimeoutSeconds * 1000))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw new InvalidOperationException(
                $"[GitVersion] '{executable}' did not complete within {TimeoutSeconds}s. " +
                "Set TimeoutSeconds higher on the attribute if your repo is unusually large.");
        }
        proc.WaitForExit();   // drain output buffers

        if (proc.ExitCode != 0)
            throw new InvalidOperationException(
                DescribeFailure(executable, proc.ExitCode, stdout.ToString(), stderr.ToString()));

        var info = ParseGitVersionJson(stdout.ToString(), executable);
        ThrowIfUnsupportedMajor(info, executable);
        return info;
    }

    private static Process Start(ProcessStartInfo psi)
    {
        var message = $"[GitVersion] failed to start '{psi.FileName}'. Install GitVersion 6.x: `{InstallCommand}`.";
        try
        {
            return Process.Start(psi) ?? throw new InvalidOperationException(message);
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"{message} {ex.Message}", ex);
        }
    }

    /// <summary>
    /// The error text for a run that exited non-zero. Every GitVersion 6.x accepts the
    /// arguments this attribute passes, so a tool that cannot parse them is another major.
    /// </summary>
    internal static string DescribeFailure(string executable, int exitCode, string stdout, string stderr)
    {
        const string argumentsRejected = "Could not parse command line parameter";
        var advice =
            stdout.Contains(argumentsRejected, StringComparison.Ordinal) ||
            stderr.Contains(argumentsRejected, StringComparison.Ordinal)
                ? $"It rejected GitVersion 6 arguments, which is what GitVersion 7 and later do. {UnsupportedMajorAdvice}\n"
                : "";
        return $"[GitVersion] '{executable}' exited with code {exitCode}. {advice}" +
               $"stderr:\n{stderr}\n\nstdout:\n{stdout}";
    }

    /// <summary>
    /// GitVersion 7.0 accepts the 6.x arguments when <c>GITVERSION_ARGUMENT_PARSER_VERSION=v6</c>
    /// is set, but its output has no <c>PreReleaseTag</c>, and its <c>PreReleaseLabel</c> holds
    /// what 6.x calls <c>PreReleaseTag</c>. Refuse it rather than return wrong values.
    /// <c>PreReleaseLabelName</c> is in every 7.0 output and in no 6.x output.
    /// </summary>
    internal static void ThrowIfUnsupportedMajor(GitVersionInfo info, string executable)
    {
        if (info.Raw.ContainsKey("PreReleaseLabelName"))
            throw new InvalidOperationException(
                $"[GitVersion] '{executable}' printed the output of GitVersion 7 or later, whose pre-release " +
                $"variables have other names and meanings than in 6.x. {UnsupportedMajorAdvice}");
    }

    /// <summary>
    /// Parse <paramref name="rawStdout"/> from a <c>gitversion /output json</c>
    /// invocation into a <see cref="GitVersionInfo"/>. Tolerant of informational
    /// lines preceding the JSON object (which the CLI sometimes emits).
    /// Exposed <c>internal</c> for testability — bench-tested directly without
    /// needing to spin a real process.
    /// </summary>
    internal static GitVersionInfo ParseGitVersionJson(string rawStdout, string executableLabel)
    {
        var output = rawStdout?.Trim() ?? "";
        var jsonStart = output.IndexOf('{');
        if (jsonStart < 0)
            throw new InvalidOperationException(
                $"[GitVersion] '{executableLabel}' produced no JSON output. Raw stdout:\n{output}");

        try
        {
            return JsonSerializer.Deserialize<GitVersionInfo>(output[jsonStart..])
                ?? throw new InvalidOperationException(
                    $"[GitVersion] JSON parse returned null. Raw stdout:\n{output}");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"[GitVersion] failed to parse JSON output. Raw stdout:\n{output}\n\nParse error: {ex.Message}",
                ex);
        }
    }

    private string ResolveExecutable()
    {
        if (!string.IsNullOrEmpty(Executable)) return FindStartable(Executable) ?? Executable;

        // Autoprobe: `dotnet-gitversion` is the canonical install (InstallCommand).
        // Fall back to `gitversion` for Chocolatey / older installs.
        return FindStartable("dotnet-gitversion")
            ?? FindStartable("gitversion")
            ?? throw new InvalidOperationException(
            "[GitVersion] could not locate the GitVersion executable on PATH. " +
            $"Install GitVersion 6.x via `{InstallCommand}`, " +
            "or set the [GitVersion(Executable = \"...\")] property to point at it explicitly.");
    }

    /// <summary>
    /// True when <paramref name="command"/> is locatable on the current PATH.
    /// On Windows, probes against every <c>PATHEXT</c> suffix. Exposed
    /// <c>internal</c> for testability.
    /// </summary>
    internal static bool IsOnPath(string command) => FindStartable(command) is not null;

    private static string? FindStartable(string command) => FindStartable(
        command,
        Environment.GetEnvironmentVariable("PATH") ?? "",
        OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").Split(';')
            : [""]);

    /// <summary>
    /// What to give <see cref="Process.Start(ProcessStartInfo)"/> to run <paramref name="command"/>,
    /// or <c>null</c> when it is not on <paramref name="path"/>. Windows completes a bare name with
    /// <c>.exe</c> only, so a tool installed as a <c>.cmd</c> file (GitVersion 7 is) needs its full
    /// path. An <c>.exe</c> anywhere on the path goes first, because that is what the bare name starts.
    /// </summary>
    internal static string? FindStartable(string command, string path, IEnumerable<string> extensions)
    {
        var dirs = path.Split(Path.PathSeparator).Where(d => !string.IsNullOrWhiteSpace(d)).ToArray();
        static bool StartsByName(string ext) => ext.Length == 0 || ext.Equals(".exe", StringComparison.OrdinalIgnoreCase);

        foreach (var ext in extensions.OrderByDescending(StartsByName))
        {
            var found = dirs.Select(d => Path.Combine(d, command + ext)).FirstOrDefault(File.Exists);
            if (found is not null) return StartsByName(ext) ? command : found;
        }
        return null;
    }
}
