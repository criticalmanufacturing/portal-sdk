using Cmf.CustomerPortal.BusinessObjects;
using Cmf.CustomerPortal.Sdk.Common;
using Cmf.CustomerPortal.Sdk.Common.Handlers;
using Cmf.CustomerPortal.Sdk.Common.Services;
using Moq;
using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Common.UnitTests.Handlers;

public class GetEnvironmentLogsHandlerTests
{
    private const long EnvironmentId = 7;
    private const string InstallationLogs = """[{"StepId":"Pre","Data":"Installing"}]""";
    private const string TerminationLogs = """[{"StepId":"Pre","Data":"Terminating"}]""";

    private readonly Mock<ISession> _sessionMock = new();
    private readonly Mock<ICustomerPortalClient> _customerPortalClientMock = new();
    private readonly Mock<ICustomerEnvironmentServices> _customerEnvironmentServicesMock = new();
    private readonly MockFileSystem _fileSystem = new();

    private readonly GetEnvironmentLogsHandler _handler;

    public GetEnvironmentLogsHandlerTests()
    {
        _handler = new GetEnvironmentLogsHandler(_sessionMock.Object, _customerPortalClientMock.Object, _customerEnvironmentServicesMock.Object, _fileSystem);

        _customerEnvironmentServicesMock.Setup(s => s.GetCustomerEnvironmentVersion("env", It.IsAny<int?>(), 0))
            .ReturnsAsync(new CustomerEnvironment { Id = EnvironmentId, Name = "env", Version = 3 });
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentDeploymentLogs(EnvironmentId)).ReturnsAsync(InstallationLogs);
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(EnvironmentId)).ReturnsAsync(TerminationLogs);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Run_WhenNameIsNullOrWhitespace_ThrowsArgumentException(string? name)
    {
        // Act & Assert
        await Assert.ThrowsAnyAsync<ArgumentException>(() => _handler.Run(name!, null, EnvironmentLogType.All));
        _customerPortalClientMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Run_WithAll_ReturnsInstallationAndTerminationLogsOfTheRequestedVersion()
    {
        // Act
        JsonObject logs = await _handler.Run("env", 3, EnvironmentLogType.All);

        // Assert
        Assert.Equal(["installation", "termination"], logs.Select(property => property.Key));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(InstallationLogs), logs["installation"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(TerminationLogs), logs["termination"]));
        _customerEnvironmentServicesMock.Verify(s => s.GetCustomerEnvironmentVersion("env", 3, 0), Times.Once);
        _sessionMock.Verify(s => s.LogDebug("Getting the installation logs of customer environment env version 3 (Id 7)"), Times.Once);
        _sessionMock.Verify(s => s.LogDebug("Getting the termination logs of customer environment env version 3 (Id 7)"), Times.Once);
    }

    [Fact]
    public async Task Run_WithInstallation_ReturnsOnlyTheInstallationLogs()
    {
        // Act
        JsonObject logs = await _handler.Run("env", null, EnvironmentLogType.Installation);

        // Assert
        Assert.Equal("installation", Assert.Single(logs).Key);
        _customerPortalClientMock.Verify(c => c.GetCustomerEnvironmentTerminationLogs(It.IsAny<long>()), Times.Never);
    }

    [Fact]
    public async Task Run_WithTermination_ReturnsOnlyTheTerminationLogs()
    {
        // Act
        JsonObject logs = await _handler.Run("env", null, EnvironmentLogType.Termination);

        // Assert
        Assert.Equal("termination", Assert.Single(logs).Key);
        _customerPortalClientMock.Verify(c => c.GetCustomerEnvironmentDeploymentLogs(It.IsAny<long>()), Times.Never);
    }

    [Theory]
    [InlineData("""Running --token=\"test secret\" --force\nToken: eyJtest.payload.signature""", "Running --token=\"[REDACTED]\" --force\nToken: [REDACTED]")]
    [InlineData("""Running --token\tfake-token --force""", "Running --token\t[REDACTED] --force")]
    [InlineData("""Running --token=fake\u002Btoken --force""", "Running --token=[REDACTED] --force")]
    public async Task Run_WithTermination_RedactsTokensAndPreservesStructuredLogs(string encodedLog, string expectedLog)
    {
        string logs = $$"""[{"StepId":"Post","Data":"{{encodedLog}}","Count":1,"Enabled":true,"Details":null}]""";
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(EnvironmentId)).ReturnsAsync(logs);

        JsonObject result = await _handler.Run("env", 3, EnvironmentLogType.Termination);

        JsonNode entry = Assert.Single(result["termination"]!.AsArray())!;
        Assert.Equal("Post", entry["StepId"]!.GetValue<string>());
        Assert.Equal(expectedLog, entry["Data"]!.GetValue<string>());
        Assert.Equal(1, entry["Count"]!.GetValue<int>());
        Assert.True(entry["Enabled"]!.GetValue<bool>());
        Assert.Null(entry["Details"]);
    }

    [Fact]
    public async Task Run_WithDuplicateFields_PreservesAndRedactsEveryValueInJsonOutput()
    {
        const string logs = """[{"Data":"run --token=\\\"fake-token\\\" --force","Data":"run --token\tother-token --force"}]""";
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(EnvironmentId)).ReturnsAsync(logs);

        JsonObject result = await _handler.Run("env", 3, EnvironmentLogType.Termination);

        using JsonDocument exported = JsonDocument.Parse(result.ToJsonString());
        var properties = exported.RootElement.GetProperty("termination")[0].EnumerateObject().ToArray();
        Assert.Equal(["Data", "Data"], properties.Select(property => property.Name));
        Assert.Equal(["""run --token=\"[REDACTED]\" --force""", "run --token\t[REDACTED] --force"],
            properties.Select(property => property.Value.GetString()));
    }

    [Theory]
    [InlineData("""{"Data":"run --token\tfake-token""")]
    [InlineData("""  [{"Data":"run --token\u0009fake-token""")]
    [InlineData("  \"run --token\\tfake-token")]
    public async Task Run_WithTruncatedJson_DoesNotReturnTheRawDiagnostic(string truncatedLog)
    {
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(EnvironmentId)).ReturnsAsync(truncatedLog);

        JsonObject result = await _handler.Run("env", 3, EnvironmentLogType.Termination);

        Assert.Equal("Diagnostic omitted because it could not be formatted safely.", result["termination"]!.GetValue<string>());
    }

    [Fact]
    public async Task Run_WithStructuredCredentials_MasksOpaqueValuesAndPreservesOtherFields()
    {
        const string log = """
            [{"Data":{"ACCESS_TOKEN":"opaque-first","access_token":"opaque-second",
            "nested":{"client-secret":{"value":"opaque-third"},"refresh_token":null},"token_type":"Bearer","count":1}}]
            """;
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(EnvironmentId)).ReturnsAsync(log);

        JsonObject result = await _handler.Run("env", 3, EnvironmentLogType.Termination);

        JsonNode data = result["termination"]![0]!["Data"]!;
        Assert.Equal("[REDACTED]", data["ACCESS_TOKEN"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", data["access_token"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", data["nested"]!["client-secret"]!.GetValue<string>());
        Assert.Null(data["nested"]!["refresh_token"]);
        Assert.Equal("Bearer", data["token_type"]!.GetValue<string>());
        Assert.Equal(1, data["count"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Run_WithJsonSerializedInsideData_RedactsCredentialsAndKeepsDataAsText(bool doubleEncoded)
    {
        const string embedded = """[{"access_token":"opaque-secret","status":"complete"}]""";
        string value = doubleEncoded ? JsonSerializer.Serialize(embedded) : embedded;
        string log = JsonSerializer.Serialize(new[] { new { Data = value } });
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(EnvironmentId)).ReturnsAsync(log);

        JsonObject result = await _handler.Run("env", 3, EnvironmentLogType.Termination);

        string data = result["termination"]![0]!["Data"]!.GetValue<string>();
        if (doubleEncoded)
        {
            data = JsonSerializer.Deserialize<string>(data)!;
        }

        JsonNode entry = Assert.Single(JsonNode.Parse(data)!.AsArray())!;
        Assert.Equal("[REDACTED]", entry["access_token"]!.GetValue<string>());
        Assert.Equal("complete", entry["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Run_WithDeeplyEncodedJson_OmitsInnerTextInsteadOfReturningCredentials()
    {
        string data = """{"access_token":"opaque-secret"}""";
        for (int level = 0; level < 10; level++)
        {
            data = JsonSerializer.Serialize(data);
        }
        string log = JsonSerializer.Serialize(new[] { new { Data = data } });
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(EnvironmentId)).ReturnsAsync(log);

        JsonObject result = await _handler.Run("env", 3, EnvironmentLogType.Termination);

        string output = result.ToJsonString();
        Assert.Contains("Diagnostic omitted because it could not be formatted safely.", output);
        Assert.DoesNotContain("opaque-secret", output);
    }

    [Theory]
    [InlineData("plain text log", "plain text log")]
    [InlineData("[INFO] plain text log --token=opaque-secret", "[INFO] plain text log --token=[REDACTED]")]
    [InlineData("[envmanager] plain text log --token=opaque-secret", "[envmanager] plain text log --token=[REDACTED]")]
    [InlineData("[2026-12-10T16:16:00Z] plain text log", "[2026-12-10T16:16:00Z] plain text log")]
    [InlineData("[INFO][envmanager] starting", "[INFO][envmanager] starting")]
    [InlineData("[2026-12-10 16:16:00,123] starting", "[2026-12-10 16:16:00,123] starting")]
    [InlineData("[0/3]: a limpar recursos", "[0/3]: a limpar recursos")]
    [InlineData("""{"access_token":"fake-token"} cleanup complete""", """{"access_token":"[REDACTED]"} cleanup complete""")]
    [InlineData("""prefix {"Data":"run --token\tfake-token""", "prefix Diagnostic omitted because it could not be formatted safely.")]
    [InlineData("""[envmanager] API response {"access_token":"fake-token"} done""", """[envmanager] API response {"access_token":"[REDACTED]"} done""")]
    [InlineData("""ação {"access_token":"first-secret"} até [{"client_secret":"second-secret"}] fim""", """ação {"access_token":"[REDACTED]"} até [{"client_secret":"[REDACTED]"}] fim""")]
    [InlineData("""logs {placeholder} [retry] done""", """logs {placeholder} [retry] done""")]
    [InlineData("""run --token='{"value":"fake-token"}' --force""", "run --token='[REDACTED]' --force")]
    [InlineData("""run --token="{\"value\":\"fake-token\"}" --force""", """run --token="[REDACTED]" --force""")]
    [InlineData("""run --token=\"{\\\"value\\\":\\\"fake-token\\\"}\" --force""", """run --token=\"[REDACTED]\" --force""")]
    [InlineData("""before {"stage":"setup"} run --token='{"value":"fake-token"}' after {"access_token":"other-secret"}""",
        """before {"stage":"setup"} run --token='[REDACTED]' after {"access_token":"[REDACTED]"}""")]
    public async Task Run_KeepsLogsThatAreNotJsonAsStringsAndMissingLogsAsNull(string log, string expectedLog)
    {
        // Arrange
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentDeploymentLogs(EnvironmentId)).ReturnsAsync(log);
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(EnvironmentId)).ReturnsAsync((string)null!);

        // Act
        JsonObject logs = await _handler.Run("env", null, EnvironmentLogType.All);

        // Assert
        Assert.Equal(expectedLog, logs["installation"]!.GetValue<string>());
        Assert.True(logs.ContainsKey("termination"));
        Assert.Null(logs["termination"]);
    }

    [Fact]
    public async Task Run_WithPrefixedJsonInsideAStoredDataField_PreservesThePrefixAndRedactsTheFragment()
    {
        const string data = """[INFO][envmanager] API response {"access_token":"fake-token"} continued""";
        string log = JsonSerializer.Serialize(new[] { new { Data = data } });
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(EnvironmentId)).ReturnsAsync(log);

        JsonObject result = await _handler.Run("env", 3, EnvironmentLogType.Termination);

        Assert.Equal("""[INFO][envmanager] API response {"access_token":"[REDACTED]"} continued""",
            result["termination"]![0]!["Data"]!.GetValue<string>());
    }

    [Fact]
    public async Task Run_WithPrefixedEncodedJson_RedactsTheFragmentAndPreservesTheSuffix()
    {
        const string prefix = "[envmanager] response ";
        const string suffix = " complete";
        string encoded = JsonSerializer.Serialize("""{"access_token":"fake-token"}""");
        _customerPortalClientMock.Setup(c => c.GetCustomerEnvironmentTerminationLogs(EnvironmentId))
            .ReturnsAsync(prefix + encoded + suffix);

        JsonObject result = await _handler.Run("env", 3, EnvironmentLogType.Termination);

        string log = result["termination"]!.GetValue<string>();
        Assert.StartsWith(prefix, log);
        Assert.EndsWith(suffix, log);
        string fragment = JsonSerializer.Deserialize<string>(log[prefix.Length..^suffix.Length])!;
        Assert.Equal("""{"access_token":"[REDACTED]"}""", fragment);
    }

    [Fact]
    public async Task Run_WhenVersionDoesNotExist_ThrowsNotFoundException()
    {
        // Arrange
        _customerEnvironmentServicesMock.Setup(s => s.GetCustomerEnvironmentVersion("env", 3, 0))
            .ThrowsAsync(new NotFoundException("not found"));

        // Act & Assert
        await Assert.ThrowsAsync<NotFoundException>(() => _handler.Run("env", 3, EnvironmentLogType.All));
        _customerPortalClientMock.VerifyNoOtherCalls();
    }

    [Fact]
    public void WriteLogs_ToAFilePath_WritesTheContentsCreatingMissingDirectories()
    {
        // Arrange
        string expectedPath = _fileSystem.Path.GetFullPath(_fileSystem.Path.Combine("out", "logs", "my-logs.json"));

        // Act
        string path = _handler.WriteLogs("the logs", _fileSystem.Path.Combine("out", "logs", "my-logs.json"), "env", null, ".json");

        // Assert
        Assert.Equal(expectedPath, path);
        Assert.Equal("the logs", _fileSystem.File.ReadAllText(path));
        _sessionMock.Verify(s => s.LogInformation($"Logs written to {expectedPath}"), Times.Once);
    }

    [Theory]
    [InlineData(null, ".json", "env-logs.json")]
    [InlineData(3, ".json", "env-v3-logs.json")]
    [InlineData(null, ".log", "env-logs.log")]
    [InlineData(3, ".log", "env-v3-logs.log")]
    public void WriteLogs_ToAnExistingDirectory_NamesTheFileAfterTheEnvironment(int? version, string extension, string expectedFileName)
    {
        // Arrange
        _fileSystem.Directory.CreateDirectory("out");

        // Act
        string path = _handler.WriteLogs("the logs", "out", "env", version, extension);

        // Assert
        Assert.Equal(_fileSystem.Path.GetFullPath(_fileSystem.Path.Combine("out", expectedFileName)), path);
        Assert.Equal("the logs", _fileSystem.File.ReadAllText(path));
    }

    [Fact]
    public void WriteLogs_ToAPathEndingInASeparator_CreatesTheDirectoryAndNamesTheFileAfterTheEnvironment()
    {
        // Act
        string path = _handler.WriteLogs("the logs", "new-dir" + _fileSystem.Path.DirectorySeparatorChar, "env", null, ".log");

        // Assert
        Assert.Equal(_fileSystem.Path.GetFullPath(_fileSystem.Path.Combine("new-dir", "env-logs.log")), path);
        Assert.True(_fileSystem.File.Exists(path));
    }

    [Fact]
    public void WriteLogs_ToAnExistingFile_OverwritesIt()
    {
        // Arrange
        _fileSystem.AddFile("logs.json", new MockFileData("old content"));

        // Act
        string path = _handler.WriteLogs("the logs", "logs.json", "env", null, ".json");

        // Assert
        Assert.Equal("the logs", _fileSystem.File.ReadAllText(path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void WriteLogs_WhenOutputIsNullOrWhitespace_ThrowsArgumentException(string? output)
    {
        // Act & Assert
        Assert.ThrowsAny<ArgumentException>(() => _handler.WriteLogs("the logs", output!, "env", null, ".json"));
        Assert.Empty(_fileSystem.AllFiles);
    }

    [Fact]
    public void WriteLogs_WhenContentsAreNull_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => _handler.WriteLogs(null!, "logs.json", "env", null, ".json"));
        Assert.Empty(_fileSystem.AllFiles);
    }
}
