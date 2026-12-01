using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Options;
using NUnit.Framework;

namespace ElectronWebsiteWrapper.SystemTests;

[SetUpFixture]
public sealed class ApplicationBootstrap
{
    private object? _previousTestAssembly;

    [OneTimeSetUp]
    public void SetUpElectronTestAssembly()
    {
        _previousTestAssembly = AppDomain.CurrentDomain.GetData("ElectronTestAssembly");
        AppDomain.CurrentDomain.SetData("ElectronTestAssembly", Assembly.Load("ElectronWebsiteWrapper"));
    }

    [OneTimeTearDown]
    public void RestoreElectronTestAssembly() => AppDomain.CurrentDomain.SetData("ElectronTestAssembly", _previousTestAssembly);

    internal static Task RunAsync(string url, CancellationToken cancellationToken)
    {
        var entryPoint = Assembly.Load("ElectronWebsiteWrapper").EntryPoint ?? throw new InvalidOperationException("The production entry point is missing.");
        return Task.Run(async () =>
        {
            try
            {
                var result = entryPoint.Invoke(null, new object[] { new[] { "--Url=" + url, "--environment=Production", "--applicationName=ElectronWebsiteWrapper" } });
                if (result is Task execution)
                {
                    await execution;
                }
            }
            catch (TargetInvocationException exception) when (exception.InnerException is OptionsValidationException validationException)
            {
                ExceptionDispatchInfo.Capture(validationException).Throw();
            }
        }, cancellationToken).WaitAsync(cancellationToken);
    }
}
