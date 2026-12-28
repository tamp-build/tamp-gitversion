using System.Text.Json;
using Xunit;

namespace Tamp.GitVersion.V6.Tests;

/// <summary>
/// Tests for the <see cref="GitVersionAttribute"/> + <see cref="GitVersionInfo"/>
/// value-injection surface (HoldFast canary friction #17, TAM-118). Verifies
/// the JSON-to-typed-record parsing path + executable-resolution heuristic.
/// Actual subprocess invocation is covered by the integration test project
/// (only runs when GitVersion.Tool is installed).
/// </summary>
public sealed class GitVersionAttributeTests
{
    private const string CanonicalGitVersionOutput = """
    {
      "Major": 1,
      "Minor": 2,
      "Patch": 3,
      "PreReleaseTag": "alpha.7",
      "PreReleaseTagWithDash": "-alpha.7",
      "PreReleaseLabel": "alpha",
      "PreReleaseNumber": 7,
      "WeightedPreReleaseNumber": 1007,
      "BuildMetaData": 12,
      "FullBuildMetaData": "12.Branch.feature/foo.Sha.deadbeef",
      "MajorMinorPatch": "1.2.3",
      "SemVer": "1.2.3-alpha.7",
      "AssemblySemVer": "1.2.3.0",
      "AssemblySemFileVer": "1.2.3.0",
      "InformationalVersion": "1.2.3-alpha.7+12.Branch.feature-foo.Sha.deadbeef",
      "FullSemVer": "1.2.3-alpha.7+12",
      "BranchName": "feature/foo",
      "EscapedBranchName": "feature-foo",
      "Sha": "deadbeefdeadbeefdeadbeefdeadbeefdeadbeef",
      "ShortSha": "deadbeef",
      "CommitsSinceVersionSource": 12,
      "UncommittedChanges": 0,
      "VersionSourceSha": "cafebabecafebabecafebabecafebabecafebabe",
      "CommitDate": "2026-04-12"
    }
    """;

    // ─── ParseGitVersionJson — happy path ─────────────────────────────────

    [Fact]
    public void ParseGitVersionJson_Populates_Core_Version_Fields()
    {
        var info = GitVersionAttribute.ParseGitVersionJson(CanonicalGitVersionOutput, "gitversion");
        Assert.Equal(1, info.Major);
        Assert.Equal(2, info.Minor);
        Assert.Equal(3, info.Patch);
        Assert.Equal("1.2.3", info.MajorMinorPatch);
        Assert.Equal("1.2.3-alpha.7", info.SemVer);
        Assert.Equal("1.2.3-alpha.7+12", info.FullSemVer);
    }

    [Fact]
    public void ParseGitVersionJson_Populates_Branch_And_Sha_Fields()
    {
        var info = GitVersionAttribute.ParseGitVersionJson(CanonicalGitVersionOutput, "gitversion");
        Assert.Equal("feature/foo", info.BranchName);
        Assert.Equal("feature-foo", info.EscapedBranchName);
        Assert.Equal("deadbeefdeadbeefdeadbeefdeadbeefdeadbeef", info.Sha);
        Assert.Equal("deadbeef", info.ShortSha);
    }

    [Fact]
    public void ParseGitVersionJson_Populates_PreRelease_Fields()
    {
        var info = GitVersionAttribute.ParseGitVersionJson(CanonicalGitVersionOutput, "gitversion");
        Assert.Equal("alpha.7", info.PreReleaseTag);
        Assert.Equal("-alpha.7", info.PreReleaseTagWithDash);
        Assert.Equal("alpha", info.PreReleaseLabel);
        Assert.Equal(7, info.PreReleaseNumber);
    }

    [Fact]
    public void ParseGitVersionJson_Populates_Commit_Metadata()
    {
        var info = GitVersionAttribute.ParseGitVersionJson(CanonicalGitVersionOutput, "gitversion");
        Assert.Equal(12, info.CommitsSinceVersionSource);
        Assert.Equal(0, info.UncommittedChanges);
        Assert.Equal("2026-04-12", info.CommitDate);
    }

    [Fact]
    public void ParseGitVersionJson_ToString_Returns_SemVer()
    {
        var info = GitVersionAttribute.ParseGitVersionJson(CanonicalGitVersionOutput, "gitversion");
        Assert.Equal("1.2.3-alpha.7", info.ToString());
    }

    // ─── BuildMetaData: a number, or null (#18) ──────────────────────────

    // Printed by GitVersion.Tool 6.8.2 on a feature/x branch, 3 commits after tag 1.0.0.
    private const string FeatureBranchOutput = """
    {
      "AssemblySemFileVer": "1.0.1.0",
      "AssemblySemVer": "1.0.1.0",
      "BranchName": "feature/x",
      "BuildMetaData": 3,
      "CommitDate": "2026-12-28",
      "CommitsSinceVersionSource": 3,
      "EscapedBranchName": "feature-x",
      "FullBuildMetaData": "3.Branch.feature-x.Sha.37282ca05f5621864277558db320f2af79146e3c",
      "FullSemVer": "1.0.1-x.1+3",
      "InformationalVersion": "1.0.1-x.1+3.Branch.feature-x.Sha.37282ca05f5621864277558db320f2af79146e3c",
      "Major": 1,
      "MajorMinorPatch": "1.0.1",
      "Minor": 0,
      "Patch": 1,
      "PreReleaseLabel": "x",
      "PreReleaseLabelWithDash": "-x",
      "PreReleaseNumber": 1,
      "PreReleaseTag": "x.1",
      "PreReleaseTagWithDash": "-x.1",
      "SemVer": "1.0.1-x.1",
      "Sha": "37282ca05f5621864277558db320f2af79146e3c",
      "ShortSha": "37282ca",
      "UncommittedChanges": 0,
      "VersionSourceDistance": 3,
      "VersionSourceIncrement": "None",
      "VersionSourceSemVer": "1.0.0",
      "VersionSourceSha": "31fe2c1f11f39199fbf54b6c50f640ed3447b46f",
      "WeightedPreReleaseNumber": 30001
    }
    """;

    [Fact]
    public void ParseGitVersionJson_Reads_Real_Feature_Branch_Output()
    {
        var info = GitVersionAttribute.ParseGitVersionJson(FeatureBranchOutput, "gitversion");
        Assert.Equal("3", info.BuildMetaData);
        Assert.Equal("1.0.1-x.1", info.SemVer);
        Assert.Equal("x", info.PreReleaseLabel);
        Assert.Equal("x.1", info.PreReleaseTag);
        Assert.Equal(3, info.CommitsSinceVersionSource);
        GitVersionAttribute.ThrowIfUnsupportedMajor(info, "gitversion"); // 6.x output is not refused
    }

    [Theory]
    [InlineData("{ \"BuildMetaData\": 5 }", "5")]
    [InlineData("{ \"BuildMetaData\": \"5\" }", "5")]
    [InlineData("{ \"BuildMetaData\": null }", null)]
    [InlineData("{ }", null)]
    public void ParseGitVersionJson_Reads_BuildMetaData_In_Every_Shape(string json, string? expected)
    {
        Assert.Equal(expected, GitVersionAttribute.ParseGitVersionJson(json, "gitversion").BuildMetaData);
    }

    [Fact]
    public void GitVersionInfo_Survives_A_Serialize_Deserialize_Round_Trip()
    {
        var info = GitVersionAttribute.ParseGitVersionJson(FeatureBranchOutput, "gitversion");
        var copy = JsonSerializer.Deserialize<GitVersionInfo>(JsonSerializer.Serialize(info))!;
        Assert.Equal("3", copy.BuildMetaData);
    }

    // ─── GitVersion 7 is refused by name (#19) ───────────────────────────

    [Theory]
    [InlineData("An error occurred:\nCould not parse command line parameter 'json'.\n", "")]
    [InlineData("", "An error occurred:\nCould not parse command line parameter 'json'.\n")]
    public void DescribeFailure_Names_The_Major_When_The_Tool_Rejects_The_Arguments(string stdout, string stderr)
    {
        var message = GitVersionAttribute.DescribeFailure("dotnet-gitversion", 1, stdout, stderr);
        Assert.Contains("GitVersion 7", message);
        Assert.Contains("dotnet tool install -g GitVersion.Tool --version \"6.*\"", message);
        Assert.Contains("Could not parse command line parameter 'json'.", message);
    }

    [Fact]
    public void DescribeFailure_Does_Not_Blame_The_Major_For_Another_Error()
    {
        var message = GitVersionAttribute.DescribeFailure("dotnet-gitversion", 1, "Cannot find the .git directory", "");
        Assert.Contains("Cannot find the .git directory", message);
        Assert.DoesNotContain("GitVersion 7", message);
    }

    [Fact]
    public void ThrowIfUnsupportedMajor_Refuses_GitVersion_7_Output()
    {
        // The pre-release variables of GitVersion.Tool 7.0.2 on the same feature/x branch.
        var info = GitVersionAttribute.ParseGitVersionJson("""
            {
              "BuildMetaData": 3,
              "PreReleaseLabelName": "x",
              "PreReleaseLabelNameWithDash": "-x",
              "PreReleaseNumber": 1,
              "PreReleaseLabel": "x.1",
              "PreReleaseLabelWithDash": "-x.1",
              "SemVer": "1.0.1-x.1"
            }
            """, "gitversion");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            GitVersionAttribute.ThrowIfUnsupportedMajor(info, "gitversion"));
        Assert.Contains("GitVersion 7", ex.Message);
        Assert.Contains("--version \"6.*\"", ex.Message);
    }

    [Fact]
    public void GetValue_Gives_The_Pinned_Install_Command_When_The_Tool_Does_Not_Start()
    {
        var attr = new GitVersionAttribute { Executable = "tamp-impossible-fake-binary-name-zxcvbnm" };
        var ex = Assert.Throws<InvalidOperationException>(() =>
            attr.GetValue(typeof(GitVersionAttributeTests), typeof(GitVersionInfo)));
        Assert.Contains("tamp-impossible-fake-binary-name-zxcvbnm", ex.Message);
        Assert.Contains("dotnet tool install -g GitVersion.Tool --version \"6.*\"", ex.Message);
    }

    // ─── ParseGitVersionJson — tolerant of preamble text ─────────────────

    [Fact]
    public void ParseGitVersionJson_Tolerates_Informational_Lines_Before_JSON()
    {
        // The CLI sometimes emits info to stdout before the JSON object.
        // Real-world example: "Checking out the repository..." etc.
        var output = "Some informational line\nAnother line\n" + CanonicalGitVersionOutput;
        var info = GitVersionAttribute.ParseGitVersionJson(output, "gitversion");
        Assert.Equal("1.2.3-alpha.7", info.SemVer);
    }

    // ─── ParseGitVersionJson — error paths ───────────────────────────────

    [Fact]
    public void ParseGitVersionJson_Throws_On_Output_With_No_JSON()
    {
        var output = "no curly brace here, just a CLI error message";
        var ex = Assert.Throws<InvalidOperationException>(() =>
            GitVersionAttribute.ParseGitVersionJson(output, "gitversion"));
        Assert.Contains("no JSON output", ex.Message);
        Assert.Contains("gitversion", ex.Message);
    }

    [Fact]
    public void ParseGitVersionJson_Throws_On_Malformed_JSON()
    {
        // First '{' is found but the object isn't valid JSON.
        var output = "{ \"Major\": 1, this isn't valid json }";
        var ex = Assert.Throws<InvalidOperationException>(() =>
            GitVersionAttribute.ParseGitVersionJson(output, "gitversion"));
        Assert.Contains("failed to parse JSON", ex.Message);
    }

    // ─── Raw extension data — newer fields survive without typed properties ─

    [Fact]
    public void ParseGitVersionJson_Captures_Unknown_Fields_In_Raw()
    {
        // GitVersion 6.x might add new fields in patch versions. Those land
        // in the Raw extension dictionary rather than getting dropped.
        var output = """
        {
          "Major": 1, "Minor": 0, "Patch": 0,
          "MajorMinorPatch": "1.0.0",
          "SemVer": "1.0.0", "FullSemVer": "1.0.0",
          "AssemblySemVer": "1.0.0.0", "AssemblySemFileVer": "1.0.0.0",
          "InformationalVersion": "1.0.0",
          "BranchName": "main", "Sha": "abc", "ShortSha": "abc",
          "FutureGitVersionField": "value-from-the-future"
        }
        """;
        var info = GitVersionAttribute.ParseGitVersionJson(output, "gitversion");
        Assert.True(info.Raw.ContainsKey("FutureGitVersionField"));
        Assert.Equal("value-from-the-future", info.Raw["FutureGitVersionField"].GetString());
    }

    // ─── Attribute defaults ─────────────────────────────────────────────

    [Fact]
    public void Attribute_Default_TimeoutSeconds_Is_30()
    {
        var attr = new GitVersionAttribute();
        Assert.Equal(30, attr.TimeoutSeconds);
    }

    [Fact]
    public void Attribute_NoFetch_Defaults_True_To_Avoid_Network_Hits()
    {
        var attr = new GitVersionAttribute();
        Assert.True(attr.NoFetch);
    }

    [Fact]
    public void Attribute_Executable_Defaults_Null_For_Autoprobe()
    {
        var attr = new GitVersionAttribute();
        Assert.Null(attr.Executable);
    }

    // ─── PATH lookup heuristic ───────────────────────────────────────────

    [Fact]
    public void IsOnPath_Returns_False_For_Definitely_Missing_Command()
    {
        // No sane developer has a binary named this on PATH.
        Assert.False(GitVersionAttribute.IsOnPath("tamp-impossible-fake-binary-name-zxcvbnm"));
    }

    [Fact]
    public void IsOnPath_Returns_True_For_Standard_Shell_Utility()
    {
        // Every supported platform has at least one of these on PATH.
        var found = GitVersionAttribute.IsOnPath("ls") || GitVersionAttribute.IsOnPath("cmd");
        Assert.True(found, "Expected `ls` (POSIX) or `cmd` (Windows) on PATH.");
    }

    [Fact]
    public void FindStartable_Gives_The_Full_Path_Of_A_Cmd_File_And_Prefers_An_Exe()
    {
        // GitVersion 7 installs a .cmd file on Windows, which Process.Start does not find by its bare name.
        var root = Directory.CreateTempSubdirectory("tamp-gitversion-");
        try
        {
            var first = root.CreateSubdirectory("first").FullName;
            var second = root.CreateSubdirectory("second").FullName;
            var path = string.Join(Path.PathSeparator, first, second);
            string[] extensions = [".CMD", ".EXE"];
            var cmd = Path.Combine(first, "tool.CMD");

            Assert.Null(GitVersionAttribute.FindStartable("tool", path, extensions));

            File.WriteAllText(cmd, "");
            Assert.Equal(cmd, GitVersionAttribute.FindStartable("tool", path, extensions));

            File.WriteAllText(Path.Combine(second, "tool.EXE"), "");
            Assert.Equal("tool", GitVersionAttribute.FindStartable("tool", path, extensions));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    // ─── GetValue type-check ────────────────────────────────────────────

    [Fact]
    public void GetValue_Throws_When_Target_Type_Is_Not_GitVersionInfo()
    {
        var attr = new GitVersionAttribute();
        // Fake a member reference; we just need to confirm the type guard fires
        // before any subprocess work happens.
        var member = typeof(GitVersionAttributeTests).GetField(nameof(SomeStringField),
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var ex = Assert.Throws<InvalidOperationException>(() =>
            attr.GetValue(member, typeof(string)));
        Assert.Contains("GitVersionInfo", ex.Message);
    }

#pragma warning disable CS0414 // never assigned — used only for reflection in test above
    private string SomeStringField = "";
#pragma warning restore CS0414
}
