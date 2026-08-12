using System;
using System.Threading;

namespace Sitrep.Core
{
    public sealed class TtsLoadResult
    {
        public TtsLoadResult(ITtsEngine engine, string error, bool cancelled)
        {
            Engine = engine; Error = error; IsCancelled = cancelled;
        }
        public ITtsEngine Engine { get; }
        public string Error { get; }
        public bool IsCancelled { get; }
        public bool IsReady => Engine != null;
        public static TtsLoadResult Ready(ITtsEngine engine) => new TtsLoadResult(engine, null, false);
        public static TtsLoadResult Cancelled() => new TtsLoadResult(null, null, true);
        public static TtsLoadResult ErrorResult(string message) => new TtsLoadResult(null, message, false);
    }

    public static class TtsLoadCoordinator
    {
        /// Applies a load result on the Unity thread: only Ready replaces the queue engine;
        /// Cancelled is a no-op (no UI error during destruction); Error invokes onError.
        public static void ApplyToQueue(MessageQueue queue, TtsLoadResult result, Action<string> onError)
        {
            if (result == null) return;
            if (result.IsReady)
                queue?.SetTtsEngine(result.Engine);
            else if (!result.IsCancelled)
                onError?.Invoke(result.Error);
        }

        /// Creates and loads an engine, disposing it on every failure path (plan Step 3 pattern).
        public static TtsLoadResult CreateAndLoad(Func<ITtsEngine> create, Action<ITtsEngine> load, CancellationToken cancellationToken)
        {
            ITtsEngine engine = null;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                engine = create();
                cancellationToken.ThrowIfCancellationRequested();
                load(engine);
                cancellationToken.ThrowIfCancellationRequested();
                return TtsLoadResult.Ready(engine);
            }
            catch (OperationCanceledException)
            {
                engine?.Dispose();
                throw;
            }
            catch (Exception ex)
            {
                engine?.Dispose();
                return TtsLoadResult.ErrorResult(ex.Message);
            }
        }
    }
}
