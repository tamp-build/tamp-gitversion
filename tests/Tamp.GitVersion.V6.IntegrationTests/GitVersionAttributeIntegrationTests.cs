using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace Tamp.GitVersion.V6.IntegrationTests;

/// <summary>
/// Runs <c>[GitVersion]</c> against the real tool, on a repository made for the test.
/// In the same collection as <see cref="GitVersionIntegrationTests"/>, because both
/// depend on the environment variables of this process.
/// </summary>
[Collection(nameof(GitVersionIntegrationTests))]
public sealed class GitVersionAttributeIntegrationTests : IDisposable
{
    private const string UnsupportedToolVersion = "7.0.2";

    private readonly ITestOutputHelper _output;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("tamp-gitversion-");
    private readonly string _repo;
    private readonly Dictionary<string, string?> _savedEnvironment = [];

    public GitVersionAttributeIntegrationTests(ITestOutputHelper output)
    {
        _output = output;
        _repo = _root.CreateSubdirectory("repo").FullName;

        // On a GitHub runner GitVersion takes the branch from GITHUB_REF, which names a
        // branch of the checkout under test and not of this repository.
        SetEnvironment("GITHUB_ACTIONS", null);
        SetEnvironment("DO_NOT_TRACK", "1"); // GitVersion 7 has telemetry

        Git("init", "-q", "-b", "main");
        Commit();
        Git("tag", "1.0.0");
    }

    public void Dispose()
    {
        foreach (var (name, value) in _savedEnvironment) Environment.SetEnvironmentVariable(name, value);
        try
        {
            // git marks its object files read-only, and Windows does not delete those.
            foreach (var file in _root.EnumerateFiles("*", SearchOption.AllDirectories)) file.Attributes = FileAttributes.Normal;
            _root.Delete(recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _output.WriteLine($"Left {_root.FullName}: {ex.Message}");
        }
    }

    [Theory]
    [InlineData("feature/x", "1.0.1-x.1")]
    [InlineData("release/1.2.0", "1.2.0-beta.1")]
    [InlineData("hotfix/1.0.1", "1.0.1-beta.1")]
    public void Attribute_Reads_A_Branch_With_Numeric_BuildMetaData(string branch, string semVer)
    {
        Git("switch", "-q", "-c", branch);
        Commit();
        Commit();

        var info = GetValue(GitVersionIntegrationTests.ResolveTool().Executable.Value);

        Assert.Equal(branch, info.BranchName);
        Assert.Equal(semVer, info.SemVer);
        Assert.Equal("2", info.BuildMetaData);
        Assert.Equal(2, info.CommitsSinceVersionSource);
    }

    [Fact]
    public void Attribute_Reads_A_Tagged_Commit_On_Main()
    {
        var info = GetValue(GitVersionIntegrationTests.ResolveTool().Executable.Value);

        Assert.Equal("main", info.BranchName);
        Assert.Equal("1.0.0", info.SemVer);
        Assert.Null(info.BuildMetaData);
    }

    [Fact]
    public void Attribute_Refuses_GitVersion_7()
    {
        var toolPath = Path.Combine(_root.FullName, "tool7");
        RunProcess("dotnet", "tool", "install", "GitVersion.Tool", "--version", UnsupportedToolVersion, "--tool-path", toolPath);
        // No extension: the tool is a .cmd file on Windows, and the attribute has to find that out.
        var executable = Path.Combine(toolPath, "dotnet-gitversion");

        var rejectsArguments = Assert.Throws<InvalidOperationException>(() => GetValue(executable));
        _output.WriteLine(rejectsArguments.Message);
        Assert.Contains("rejected GitVersion 6 arguments", rejectsArguments.Message);
        Assert.Contains("--version \"6.*\"", rejectsArguments.Message);

        SetEnvironment("GITVERSION_ARGUMENT_PARSER_VERSION", "v6");
        var otherOutput = Assert.Throws<InvalidOperationException>(() => GetValue(executable));
        _output.WriteLine(otherOutput.Message);
        Assert.Contains("printed the output of GitVersion 7", otherOutput.Message);
    }

    private GitVersionInfo GetValue(string executable)
    {
        var attribute = new GitVersionAttribute { Executable = executable, WorkingDirectory = _repo, TimeoutSeconds = 180 };
        return (GitVersionInfo)attribute.GetValue(GetType(), typeof(GitVersionInfo))!;
    }

    private void SetEnvironment(string name, string? value)
    {
        _savedEnvironment.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    private void Commit() => Git("commit", "-q", "--allow-empty", "-m", "change");

    private void Git(params string[] args) => RunProcess("git",
        ["-c", "user.name=test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false", "-c", "tag.gpgsign=false", .. args]);

    private void RunProcess(string file, params string[] args)
    {
        var start = new ProcessStartInfo(file, args)
        {
            WorkingDirectory = _repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        var clock = Stopwatch.StartNew();
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        var exited = process.WaitForExit(TimeSpan.FromSeconds(180)); // a hang guard only
        if (!exited) process.Kill(entireProcessTree: true);
        Assert.True(exited && process.ExitCode == 0,
            $"{file} {string.Join(' ', args)}: {(exited ? $"exit {process.ExitCode}" : "hung")} after {clock.Elapsed}\n" +
            $"{stdout.Result}\n{stderr.Result}");
    }
}
