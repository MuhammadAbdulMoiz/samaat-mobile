namespace Samaat.Mobile.Tests;

/// <summary>
/// xunit 2 cleans up after <see cref="IAsyncLifetime"/> and <see cref="IDisposable"/> only, and says nothing about a test
/// class that is <see cref="IAsyncDisposable"/>. Eight were: their simulated earbuds kept ticking for the rest of the run,
/// and now and then one touched the dispatcher while it was being set up for another test, which then failed.
/// </summary>
public sealed class TestCleanupTests
{
    [Fact]
    public void EveryTestClassThatCleansUp_IsCleanedUp()
    {
        var forgotten = typeof(TestCleanupTests).Assembly.GetTypes()
            .Where(t => t.GetMethods().Any(m => m.IsDefined(typeof(FactAttribute), inherit: true)))
            .Where(t => typeof(IAsyncDisposable).IsAssignableFrom(t) && !typeof(IAsyncLifetime).IsAssignableFrom(t))
            .Select(t => t.Name)
            .ToList();

        Assert.True(forgotten.Count == 0, "Use IAsyncLifetime, or DisposeAsync never runs: " + string.Join(", ", forgotten));
    }
}
