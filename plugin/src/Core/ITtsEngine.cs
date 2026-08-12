using System;
using System.Threading;

namespace Sitrep.Core
{
    public interface ITtsEngine : IDisposable
    {
        bool IsLoaded { get; }
        float[] Synthesize(string text, string voice, float speed, CancellationToken cancellationToken);
        void CancelActiveRun();
    }
}
