using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Unity.Jobs;
using UnityEngine.Rendering;

namespace Unity.Pipeline.Editor.Previews
{
    // Runs a main-thread async operation to completion without returning to the player loop, e.g. inside OnImportAsset.
    // glTFast's export awaits Task.Yield() while its jobs run; under UnitySynchronizationContext those continuations
    // only resume on a later Editor update, so blocking on the task would deadlock. This pumps them on the calling thread instead.
    static class SynchronousTaskRunner
    {
        internal static T Run<T>(Func<Task<T>> start, TimeSpan timeout)
        {
            var previous = SynchronizationContext.Current;
            var context = new PumpingSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                var task = start();
                var clock = Stopwatch.StartNew();
                while (!task.IsCompleted)
                {
                    // A continuation posted after this returns is never run; the operation is abandoned.
                    if (clock.Elapsed > timeout)
                        throw new TimeoutException($"The operation did not complete within {timeout.TotalSeconds:0} s.");

                    // Jobs the operation scheduled may otherwise sit in the batch until the next Editor update.
                    JobHandle.ScheduleBatchedJobs();
                    if (context.RunOne(TimeSpan.FromMilliseconds(1)))
                        continue;

                    // Nothing queued: the operation may be awaiting a GPU readback. This completes it and resumes the awaiter inline.
                    // The importer avoids glTFast's readbacks; this is a fallback.
                    AsyncGPUReadback.WaitAllRequests();
                }
                return task.GetAwaiter().GetResult();
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
            }
        }

        sealed class PumpingSynchronizationContext : SynchronizationContext
        {
            readonly BlockingCollection<(SendOrPostCallback callback, object state)> m_Queue = new BlockingCollection<(SendOrPostCallback, object)>();

            public override void Post(SendOrPostCallback d, object state) => m_Queue.Add((d, state));

            public override SynchronizationContext CreateCopy() => this;

            internal bool RunOne(TimeSpan wait)
            {
                if (!m_Queue.TryTake(out var item, wait))
                    return false;
                item.callback(item.state);
                return true;
            }
        }
    }
}
