using ElectronNET;
using FluentAssertions;
using Microsoft.Extensions.Options;
using NUnit.Framework;

namespace ElectronWebsiteWrapper.SystemTests;

[Category("System")]
[Platform("Win")]
public sealed class InvalidStartupTests
{
    private const string InvalidUrlMessage = "The 'Url' configuration value must be a non-empty, valid absolute URI (e.g. https://www.example.com).";

    [TestCase("", TestName = "Program_RejectsEmptyUrl_OnStartup")]
    [TestCase("   ", TestName = "Program_RejectsWhitespaceUrl_OnStartup")]
    [TestCase("relative-path", TestName = "Program_RejectsRelativeUrl_OnStartup")]
    public async Task Program_RejectsInvalidUrl_OnStartup(string url)
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancellationToken = timeout.Token;
        var runtimeBefore = ElectronNetRuntime.RuntimeController;
        var stoppedBefore = runtimeBefore?.WaitStoppedTask.IsCompleted;
        Func<Task> start = async () => await ApplicationBootstrap.RunAsync(url, cancellationToken);

        // Act
        var failure = await start.Should().ThrowExactlyAsync<OptionsValidationException>();

        // Assert
        failure.Which.OptionsType.FullName.Should().Be("ElectronWebsiteWrapper.AppSettings");
        failure.Which.Failures.Should().ContainSingle().Which.Should().Be(InvalidUrlMessage);
        ElectronNetRuntime.RuntimeController.Should().BeSameAs(runtimeBefore, "startup validation must not create or start another Electron runtime");
        (ElectronNetRuntime.RuntimeController?.WaitStoppedTask.IsCompleted).Should().Be(stoppedBefore, "startup validation must leave the runtime state unchanged");
    }
}
