namespace Unity.Pipeline
{
    /// <summary>
    /// Writes a Pipeline event to the Editor or Player log file without showing it in the Console:
    /// the process's standard output goes to the log file only.
    /// </summary>
    internal static class PipelineLogFile
    {
        public static void Write(string message) => System.Console.WriteLine("[Pipeline] " + message);
    }
}
