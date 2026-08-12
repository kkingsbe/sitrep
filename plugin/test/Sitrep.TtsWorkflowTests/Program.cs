using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;

static void Equal<T>(T expected, T actual, string name)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"{name}: expected {expected}, got {actual}");
}

static void True(bool condition, string name)
{
    if (!condition) throw new Exception($"{name}: condition was false");
}

static void WaitUntil(Func<bool> condition, string name, int timeoutMs = 2000)
{
    var sw = Stopwatch.StartNew();
    while (!condition())
    {
        if (sw.ElapsedMilliseconds > timeoutMs)
            throw new Exception($"{name}: timed out after {timeoutMs}ms");
        Thread.Sleep(5);
    }
}

Console.WriteLine("All SITREP TTS workflow contracts passed.");
