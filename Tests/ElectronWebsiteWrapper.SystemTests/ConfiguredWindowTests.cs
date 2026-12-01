using System.Runtime.Versioning;
using ElectronNET;
using ElectronNET.API;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

namespace ElectronWebsiteWrapper.SystemTests;

[Category("System")]
[Platform("Win")]
public sealed class ConfiguredWindowTests
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(20);

    private readonly TaskCompletionSource _releasePage = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private WebApplication? _page;
    private Task? _runningApplication;
    private string _pageUrl = string.Empty;
    private BrowserWindow _window = null!;

    [OneTimeSetUp]
    public async Task StartConfiguredWindow()
    {
        using var startupTimeout = new CancellationTokenSource(StartupTimeout);
        var cancellationToken = startupTimeout.Token;
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pageBuilder = WebApplication.CreateSlimBuilder();
        pageBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        _page = pageBuilder.Build();
        _page.MapGet("/smoke", async (HttpContext context) =>
        {
            requested.TrySetResult();
            await _releasePage.Task.WaitAsync(context.RequestAborted);
            return Results.Content("<!doctype html><html><head><title>Smoke page</title></head><body>Local smoke page</body></html>", "text/html");
        });
        await _page.StartAsync(cancellationToken);
        _pageUrl = _page.Urls.Single() + "/smoke";

        _runningApplication = ApplicationBootstrap.RunAsync(_pageUrl, cancellationToken);
        var firstCompleted = await Task.WhenAny(requested.Task, _runningApplication).WaitAsync(cancellationToken);
        firstCompleted.Should().Be(requested.Task, "the real application must reach the configured local page before exiting");
        await ElectronNetRuntime.RuntimeController.WaitReadyTask.WaitAsync(cancellationToken);
        Electron.WindowManager.BrowserWindows.Should().ContainSingle("only Program must create the application window");
        _window = Electron.WindowManager.BrowserWindows.Single();
        var maximized = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyToShow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _window.OnMaximize += () => maximized.TrySetResult();
        _window.OnReadyToShow += () => readyToShow.TrySetResult();

        if (!await _window.IsMaximizedAsync().WaitAsync(cancellationToken))
        {
            await maximized.Task.WaitAsync(cancellationToken);
        }

        _releasePage.TrySetResult();
        await readyToShow.Task.WaitAsync(cancellationToken);
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task Program_StartsWithConfiguredWindow()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(OperationTimeout);
        var cancellationToken = timeout.Token;

        // Act
        var loadedUrl = await _window.WebContents.ExecuteJavaScriptAsync<string>("location.origin + location.pathname").WaitAsync(cancellationToken);
        var isMaximized = await _window.IsMaximizedAsync().WaitAsync(cancellationToken);
        var isMenuVisible = await _window.IsMenuBarVisibleAsync().WaitAsync(cancellationToken);
        var isVisible = await _window.IsVisibleAsync().WaitAsync(cancellationToken);

        // Assert
        using var scope = new AssertionScope();
        loadedUrl.Should().Be(_pageUrl);
        isMaximized.Should().BeTrue("Program must maximize its own window");
        isMenuVisible.Should().BeFalse("Program must hide the menu on Windows");
        isVisible.Should().BeTrue("the real ready-to-show event must leave the application window visible");
    }

    [Test]
    public async Task Program_RestoresTitle_WhenPageTitleChanges()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(OperationTimeout);
        var cancellationToken = timeout.Token;
        var titleUpdated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<string> onPageTitleUpdated = title =>
        {
            if (string.Equals(title, "Changed by smoke test", StringComparison.Ordinal))
            {
                titleUpdated.TrySetResult();
            }
        };
        _window.OnPageTitleUpdated += onPageTitleUpdated;

        try
        {
            // Act
            await _window.WebContents.ExecuteJavaScriptAsync<string>("document.title = 'Changed by smoke test'").WaitAsync(cancellationToken);
            await titleUpdated.Task.WaitAsync(cancellationToken);
            var actualTitle = await _window.GetTitleAsync().WaitAsync(cancellationToken);

            // Assert
            actualTitle.Should().Be("ElectronWebsiteWrapper", "Program must restore its window title on the real page-title-updated event");
        }
        finally
        {
            _window.OnPageTitleUpdated -= onPageTitleUpdated;
        }
    }

    [OneTimeTearDown]
    public async Task StopConfiguredWindow()
    {
        _releasePage.TrySetResult();
        using var cleanupTimeout = new CancellationTokenSource(CleanupTimeout);
        var cleanupToken = cleanupTimeout.Token;
        var controller = ElectronNetRuntime.RuntimeController;

        try
        {
            if (controller is not null)
            {
                if (!controller.WaitStoppingTask.IsCompleted)
                {
                    await controller.Stop().WaitAsync(cleanupToken);
                }

                await controller.WaitStoppedTask.WaitAsync(cleanupToken);
            }

            if (_runningApplication is not null)
            {
                await _runningApplication.WaitAsync(cleanupToken);
                _runningApplication.IsCompletedSuccessfully.Should().BeTrue("the production host must shut down cleanly");
            }
        }
        finally
        {
            if (_page is not null)
            {
                try
                {
                    await _page.StopAsync(cleanupToken);
                }
                finally
                {
                    await _page.DisposeAsync();
                }
            }
        }
    }
}
