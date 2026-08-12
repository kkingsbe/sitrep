namespace Sitrep
{
    internal static class SitrepPlugin
    {
        internal static StubLogger Logger { get; } = new StubLogger();
    }

    internal sealed class StubLogger
    {
        internal void LogError(string message) { }
    }
}
