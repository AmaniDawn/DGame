using System.IO;

namespace Unity.Pipeline
{
    /// <summary>
    /// Swaps a log file for its backup: the previous backup is replaced, and the active file is
    /// moved aside so the next write starts it fresh.
    /// </summary>
    static class RotatingFileBackup
    {
        /// <summary>
        /// Move <paramref name="activePath"/> to <paramref name="backupPath"/>, replacing any prior
        /// backup, so the active path is free for a fresh file. No-op when there is no active file.
        /// Callers are responsible for their own locking around this — it performs no synchronization
        /// itself.
        /// </summary>
        public static void RotateToBackup(string activePath, string backupPath)
        {
            if (!File.Exists(activePath))
                return;

            if (File.Exists(backupPath))
                File.Delete(backupPath);
            File.Move(activePath, backupPath);
        }
    }
}
