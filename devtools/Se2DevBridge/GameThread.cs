using System.Runtime.ExceptionServices;
using Keen.VRage.Core;
using Keen.VRage.Library.Utils;

namespace Se2DevBridge;

/// <summary>Runs work on the engine update queue and waits for it with a timeout, without ever blocking the game.</summary>
internal static class GameThread
{
    // VERIFIED-SIGNATURE (game 4.1.1.97): ContinuationQueue VRageCore.UpdateQueue,
    //   void ContinuationQueue.Enqueue(Action). Same call as plugin/Se2AutoFabrication.Plugin.
    public static void Post(Action action) => Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(action);

    /// <summary>
    /// Queues <paramref name="work"/> and waits up to <paramref name="timeoutMs"/>. On timeout the caller gets a
    /// TimeoutException; work that has not started yet is skipped when the game reaches it, and work already
    /// running finishes with its result dropped. Exceptions from the work never reach the game thread.
    /// </summary>
    public static object? Run(Func<object?> work, int timeoutMs)
    {
        var job = new Job(work);
        Post(job.Execute);
        if (!job.Done.Wait(timeoutMs))
        {
            var started = !job.TryAbandon();
            throw new TimeoutException(started
                ? $"the request was still running on the game thread after {timeoutMs} ms (its result is dropped)"
                : $"the game thread did not pick up the request within {timeoutMs} ms (it is skipped)");
        }
        if (job.Error is not null) ExceptionDispatchInfo.Throw(job.Error);
        return job.Result;
    }

    private sealed class Job(Func<object?> work)
    {
        private const int Pending = 0, Running = 1, Abandoned = 2;
        private int _state;

        public ManualResetEventSlim Done { get; } = new();
        public object? Result { get; private set; }
        public Exception? Error { get; private set; }

        public bool TryAbandon() => Interlocked.CompareExchange(ref _state, Abandoned, Pending) == Pending;

        public void Execute()
        {
            if (Interlocked.CompareExchange(ref _state, Running, Pending) != Pending) return;
            try
            {
                Result = work();
            }
            catch (Exception e)
            {
                Error = e;
            }
            finally
            {
                Done.Set();
            }
        }
    }
}
