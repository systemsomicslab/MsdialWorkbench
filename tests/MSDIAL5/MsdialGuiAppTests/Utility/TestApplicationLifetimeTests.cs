using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CompMs.App.Msdial.Utility.Tests;

[TestClass]
public sealed class TestApplicationLifetimeTests
{
    [AssemblyCleanup]
    public static void ShutdownTestApplication() {
        Assert.IsTrue(TestApplication.Shutdown(), "The owned WPF dispatcher must stop before the test AppDomain is unloaded.");
    }
}
