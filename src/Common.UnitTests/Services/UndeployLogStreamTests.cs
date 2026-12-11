using System.Text.Json;
using Cmf.CustomerPortal.Sdk.Common;
using Cmf.CustomerPortal.Sdk.Common.Services;
using Cmf.MessageBus.Messages;
using Moq;

namespace Common.UnitTests.Services;

public class UndeployLogStreamTests
{
    [Theory]
    [InlineData(false, "--token=fake-secret", "--token=[REDACTED]")]
    [InlineData(true, """--token='{"value":"fake-secret"}'""", "--token='[REDACTED]'")]
    [InlineData(false, "--token=\"{\\\"value\\\":\\\"fake-secret\\\"}\"", "--token=\"[REDACTED]\"")]
    public void Write_MasksTheTokenInEnvManagerEntrypointOutput(bool wrapped, string option, string expectedOption)
    {
        var session = new Mock<ISession>();
        var stream = new UndeployLogStream(session.Object);
        string payload = JsonSerializer.Serialize(new
        {
            Data = $"Executing entrypoint: dotnet CmfDeploy.dll {option} --force\nCleanup completed."
        });

        stream.Write(new MbMessage { Data = wrapped ? JsonSerializer.Serialize(payload) : payload });

        session.Verify(s => s.LogInformation(
            $"Executing entrypoint: dotnet CmfDeploy.dll {expectedOption} --force\nCleanup completed."), Times.Once);
    }

    [Fact]
    public void Write_KeepsMixedAndRepeatedLogEntriesInOrder()
    {
        var session = new Mock<ISession>();
        var logs = new List<string>();
        session.Setup(s => s.LogInformation(It.IsAny<string>())).Callback<string>(logs.Add);
        var stream = new UndeployLogStream(session.Object);
        var message = new MbMessage
        {
            Data = """
                {
                  "Data":{"Details":"First","access_token":"fake-secret"},
                  "Data":"[INFO][envmanager] response {\"access_token\":\"fake-secret\"} done",
                  "Data":"{\"access_token\":\"fake-secret\"} cleanup complete",
                  "Data":"[0/3]: a limpar recursos",
                  "Data":"[{\"access_token\":\"truncated-secret\"",
                  "Data":"\uD800 --token=fake-secret",
                  "Data":"[2026-12-10 16:16:00,123] Last"
                }
                """
        };

        stream.Write(message);

        Assert.Equal(
            [
                """{"Details":"First","access_token":"[REDACTED]"}""",
                """[INFO][envmanager] response {"access_token":"[REDACTED]"} done""",
                """{"access_token":"[REDACTED]"} cleanup complete""",
                "[0/3]: a limpar recursos",
                "Diagnostic omitted because it could not be formatted safely.",
                "Diagnostic omitted because it could not be formatted safely.",
                "[2026-12-10 16:16:00,123] Last"
            ],
            logs);
    }

    [Fact]
    public void Write_OmitsInvalidMessageAndProcessesTheNextOne()
    {
        var session = new Mock<ISession>();
        var stream = new UndeployLogStream(session.Object);

        stream.Write(new MbMessage { Data = """{"Data":"run --token\tfake-secret""" });
        stream.Write(new MbMessage { Data = """{"Data":"Cleanup finished."}""" });

        session.Verify(s => s.LogDebug("Could not read a live undeploy log message."), Times.Once);
        session.Verify(s => s.LogInformation("Cleanup finished."), Times.Once);
        session.Verify(s => s.LogInformation(It.Is<string>(log => log.Contains("fake-secret"))), Times.Never);
    }
}
