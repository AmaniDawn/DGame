using System;
using System.Threading;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Unity.Pipeline
{
    /// <summary>
    /// Cooperative cancellation for commands. A running command stops only if its code polls this.
    /// </summary>
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    public static class PipelineCancellation
    {
        static readonly AsyncLocal<CancellationToken> s_AmbientToken = new AsyncLocal<CancellationToken>();

        /// <summary>
        /// The cancellation of the command whose async code runs here, for code that resumes after an
        /// await, where <see cref="Commands.CommandExecutionContext.Current"/> is no longer set. Flows with the
        /// async code that sets it.
        /// </summary>
        internal static CancellationToken AmbientToken
        {
            get => s_AmbientToken.Value;
            set => s_AmbientToken.Value = value;
        }

        /// <summary>True when the currently executing command has been asked to cancel.</summary>
        public static bool IsCancellationRequested
        {
            get
            {
                return (Commands.CommandExecutionContext.Current?.IsCancellationRequested ?? false)
                    || AmbientToken.IsCancellationRequested;
            }
        }

        /// <summary>Throw <see cref="OperationCanceledException"/> when cancellation was requested.</summary>
        public static void ThrowIfCancellationRequested()
        {
            if (IsCancellationRequested)
            {
                throw new OperationCanceledException("Pipeline job cancellation was requested");
            }
        }
    }
}
